using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WheelWizard.HnsPlus;

// CMake and Ninja embed absolute paths. Stage new inputs separately, then
// temporarily give them the cache's original path. Never compile in the backup.
internal sealed class HnsIncrementalBuild : IDisposable
{
    private readonly string live;
    private readonly string staged;
    private readonly string backup;
    private bool active;

    private HnsIncrementalBuild(string live, string staged)
    {
        this.live = live;
        this.staged = staged;
        backup = live + ".pending";
    }

    internal bool ReusesTranslation { get; private init; }
    internal string DirectoryPath => Path.GetDirectoryName(live)!;

    internal static string? Candidate(string root, string? exe, int installed, int target)
    {
        if (installed < 5 || installed >= target || string.IsNullOrEmpty(exe) || !File.Exists(exe))
            return null;
        var home = new FileInfo(exe).Directory?.Parent;
        if (
            home?.Parent?.Parent is not { } parent
            || !parent.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), StringComparison.OrdinalIgnoreCase)
            || !home.Parent.Name.StartsWith("Build-", StringComparison.OrdinalIgnoreCase)
            || !Path.Combine(home.Parent.FullName, "HNS-Plus", "build-win", "HNS-Plus.exe")
                .Equals(Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)
        )
            return null;

        var path = home.FullName;
        string marker = Path.Combine(path, HnsState.SetupMarker);
        if (!File.Exists(marker) || !Regex.IsMatch(File.ReadAllText(marker), $@"\A{installed}:[A-Fa-f0-9]{{64}}\z"))
            return null;
        foreach (
            string file in new[]
            {
                "build-win/.ninja_log",
                "build-win/.ninja_deps",
                "build-win/build.ninja",
                "build-win/CMakeCache.txt",
                "Assets/DATA/sys/main.dol",
                "Assets/DATA/files/rel/StaticR.rel",
                "generated/build_shards/shards.cmake",
            }
        )
            if (!File.Exists(Path.Combine(path, file)))
                return null;
        string source = "CMAKE_HOME_DIRECTORY:INTERNAL=" + path.Replace('\\', '/') + "/runtime";
        return File.ReadLines(Path.Combine(path, "build-win/CMakeCache.txt")).Contains(source, StringComparer.OrdinalIgnoreCase)
            ? path
            : null;
    }

    static bool Same(string a, string b)
    {
        if (!File.Exists(a) || !File.Exists(b) || new FileInfo(a).Length != new FileInfo(b).Length)
            return false;
        using var left = File.OpenRead(a);
        using var right = File.OpenRead(b);
        return SHA256.HashData(left).AsSpan().SequenceEqual(SHA256.HashData(right));
    }

    internal static HnsIncrementalBuild? Prepare(
        string live,
        string stageDirectory,
        CancellationToken token,
        string? setupHash = null,
        bool reusedTools = false
    )
    {
        string staged = Path.Combine(stageDirectory, "HNS-Plus");
        var disc = HnsDisc.Installed(staged);
        if (HnsDisc.Installed(live) != disc)
            return null;
        foreach (
            string file in new[]
            {
                "Launcher/artifacts/portable-tools/llvm-mingw/bin/clang-22.exe",
                "Launcher/artifacts/portable-tools/llvm-mingw/bin/x86_64-w64-mingw32-clang++.exe",
                "Launcher/NativeBuildFlags.ps1",
                disc.Profile,
            }
        )
        {
            token.ThrowIfCancellationRequested();
            if (!Same(Path.Combine(live, file), Path.Combine(staged, file)))
                return null;
        }

        // Keep timestamps only for byte-identical verified inputs. A touched
        // header otherwise invalidates every translated object in Ninja.
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 4 };
        foreach (
            var tree in new[] { "runtime", "aurora-main", "prebuilt", reusedTools ? "" : "Launcher/artifacts" }.Where(t =>
                t.Length > 0 && Directory.Exists(Path.Combine(staged, t))
            )
        )
        {
            Parallel.ForEach(
                Directory.EnumerateFiles(Path.Combine(staged, tree), "*", SearchOption.AllDirectories),
                options,
                file =>
                {
                    string prior = Path.Combine(live, Path.GetRelativePath(staged, file));
                    if (Same(prior, file))
                        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(prior));
                }
            );
        }

        // The disc never changes, and the compiler replaces its objects instead of writing into them. So both can share
        // their files with the backup, instead of copying four gigabytes.
        foreach (string tree in new[] { "Assets", "generated", "build-win" })
            CopyTree(
                Path.Combine(live, tree),
                Path.Combine(staged, tree),
                token,
                tree == "build-win",
                tree switch
                {
                    "Assets" => static path => Path.GetFileName(Path.GetDirectoryName(path)) != "Assets",
                    "build-win" => static path => Path.GetExtension(path).ToLowerInvariant() is ".obj" or ".a" or ".pch",
                    _ => null,
                }
            );
        foreach (string name in new[] { "hns/My Stuff", "HNSPulsar/hns/My Stuff", "HNSPulsar/hns/MyStuff", "HNSPulsar/hns/Patches" })
        {
            string custom = Path.Combine(live, "build-win", name);
            if (Directory.Exists(custom))
                CopyTree(custom, Path.Combine(staged, "build-win", name), token);
        }
        token.ThrowIfCancellationRequested();
        bool reuses = HnsIncrementalTranslation.Prepare(live, staged, setupHash, token);
        // Newer setups decide by themselves in build.ps1 whether the base game would be translated the same way.
        if (!reuses && File.Exists(Path.Combine(live, "generated-online/base.stamp")))
            foreach (string tree in new[] { "generated-online", "build/base-online" })
                if (Directory.Exists(Path.Combine(live, tree)) && !Directory.Exists(Path.Combine(staged, tree)))
                    CopyTree(Path.Combine(live, tree), Path.Combine(staged, tree), token);
        return new HnsIncrementalBuild(live, staged) { ReusesTranslation = reuses };
    }

    private static void CopyTree(string from, string to, CancellationToken token, bool output = false, Func<string, bool>? shared = null)
    {
        if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked cache directory. Use a fresh build.");
        Directory.CreateDirectory(to);
        foreach (var item in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            if (output && item.Name.ToLowerInvariant() is "hns" or "hnspulsar" or "hns-plus.exe" or "hns-plus.pdb")
                continue;
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked cache file. Use a fresh build.");
            string target = Path.Combine(to, item.Name);
            if (item is DirectoryInfo)
                CopyTree(item.FullName, target, token, shared: shared);
            else if (shared?.Invoke(item.FullName) != true || !HnsToolCache.TryLink(target, item.FullName))
                File.Copy(item.FullName, target);
        }
    }

    private static void Move(string from, string to)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception e) when (attempt < 30 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }

    private FileStream? lease;

    static FileStream Lock(string path) =>
        new(path + ".update-lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    // Interrupted between swaps, before Commit. A second launcher must never
    // restore files while the first one owns this directory.
    internal static void Recover(string? executable, string? root)
    {
        if (
            string.IsNullOrWhiteSpace(executable)
            || string.IsNullOrWhiteSpace(root)
            || !Path.IsPathFullyQualified(executable)
            || !Path.IsPathFullyQualified(root)
        )
            return;
        var home = new FileInfo(executable).Directory?.Parent;
        if (
            home?.Parent?.Parent is not { } parent
            || !parent.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), StringComparison.OrdinalIgnoreCase)
            || !home.Parent.Name.StartsWith("Build-", StringComparison.OrdinalIgnoreCase)
            || !Path.Combine(home.Parent.FullName, "HNS-Plus", "build-win", "HNS-Plus.exe")
                .Equals(Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase)
        )
            return;

        string path = home.FullName;
        string pending = path + ".pending";
        if (!Directory.Exists(pending))
            return;
        using var guard = Lock(path);
        if (!File.Exists(Path.Combine(pending, HnsState.SetupMarker)) || !File.Exists(Path.Combine(pending, "build-win/HNS-Plus.exe")))
            throw new IOException("Incomplete backup in " + pending);
        Quarantine(home.Parent.FullName);
        Move(pending, path);
    }

    internal static void Quarantine(string stage)
    {
        string path = Path.Combine(stage, "HNS-Plus");
        if (Directory.Exists(path))
            Move(path, path + ".failed-" + Guid.NewGuid().ToString("N")[..8]);
    }

    internal void Activate()
    {
        lease = Lock(live);
        try
        {
            Move(live, backup);
            active = true;
            Move(staged, live);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Commit()
    {
        string kept = live + ".previous-" + Guid.NewGuid().ToString("N")[..8];
        Move(backup, kept);
        active = false;
        DropOlder(kept);
    }

    // One step back is enough. Every update left a whole game behind.
    private void DropOlder(string kept)
    {
        string home = Path.GetFileName(live);
        foreach (string old in Directory.EnumerateDirectories(Path.GetDirectoryName(live)!, home + ".previous-*").ToList())
            if (
                !old.Equals(kept, StringComparison.OrdinalIgnoreCase)
                && Regex.IsMatch(Path.GetFileName(old), "^" + Regex.Escape(home) + @"\.previous-[0-9a-f]{8}$")
                && (File.GetAttributes(old) & FileAttributes.ReparsePoint) == 0
            )
                HnsToolCache.TryDelete(() => Directory.Delete(old, true));
    }

    public void Dispose()
    {
        try
        {
            if (!active)
                return;
            if (Directory.Exists(live))
                Move(live, staged);
            Move(backup, live);
            active = false;
        }
        finally
        {
            lease?.Dispose();
        }
    }
}
