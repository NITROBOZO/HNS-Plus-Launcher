using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WheelWizard.HnsPlus;

internal static partial class HnsToolCache
{
    internal const string Setup9 = "036F8F366B61CDC5B88C388A8653F63D923BC94C65176F71C48FC775E522AF55";
    internal const string Tree9 = "AE313A2DA3645B9C369B477BC54AE10DB346F0DD1E4EA7D9C6C5CD57FBE9A9E5";
    internal const string Tools = "HNS-Plus/Launcher/artifacts";

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int Link(string target, string source, IntPtr reserved);

    static bool Valid(string? hash) => hash != null && Regex.IsMatch(hash, @"\A[0-9a-fA-F]{64}\z");

    static bool Plain(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    static async Task<bool> Matches(string path, string expected, CancellationToken token)
    {
        if (!File.Exists(path) || !Plain(path))
            return false;
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    internal static IReadOnlyList<string> Archives(string root)
    {
        string folder = Path.Combine(root, ".hns-cache");
        return Directory.Exists(folder) && Plain(folder)
            ? [.. Directory.EnumerateFiles(folder, "*.zip").OrderByDescending(File.GetLastWriteTimeUtc).Take(3)]
            : [];
    }

    // Of the setup archives only the last ones help the next update. They were all kept before.
    internal static void Prune(string root)
    {
        string folder = Path.Combine(root, ".hns-cache");
        if (!Directory.Exists(folder) || !Plain(folder))
            return;
        foreach (string file in Directory.EnumerateFiles(folder, "*.zip").OrderByDescending(File.GetLastWriteTimeUtc).Skip(2).ToList())
            if (Valid(Path.GetFileNameWithoutExtension(file)))
                TryDelete(() => File.Delete(file));
    }

    internal static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // In use or not ours. The next update tries again.
        }
    }

    internal static async Task<bool> HasFullArchive(string root, Asset asset, CancellationToken token)
    {
        if (!Valid(asset.Sha256))
            return false;
        string folder = Path.Combine(root, ".hns-cache");
        if (
            Directory.Exists(folder)
            && Plain(folder)
            && await Matches(Path.Combine(folder, asset.Sha256.ToUpperInvariant() + ".zip"), asset.Sha256, token)
        )
            return true;
        foreach (string dir in Directory.EnumerateDirectories(root, "Build-*").OrderDescending().Take(5))
            if (Plain(dir) && await Matches(Path.Combine(dir, "setup.zip"), asset.Sha256, token))
                return true;
        return false;
    }

    internal static async Task<string> Archive(string root, Asset asset, Func<string, Task> download, CancellationToken token)
    {
        if (!Valid(asset.Sha256))
            throw new InvalidDataException("Invalid setup digest.");
        var cache = Directory.CreateDirectory(Path.Combine(root, ".hns-cache")).FullName;
        if (!Plain(cache))
            throw new IOException("Linked setup cache.");
        var path = Path.Combine(cache, asset.Sha256.ToUpperInvariant() + ".zip");
        if (await Matches(path, asset.Sha256, token))
            return path;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            // Previous launchers left setup.zip behind after a failed installation.
            foreach (string dir in Directory.EnumerateDirectories(root, "Build-*").OrderDescending().Take(5))
            {
                token.ThrowIfCancellationRequested();
                string old = Path.Combine(dir, "setup.zip");
                if (!Plain(dir) || !await Matches(old, asset.Sha256, token))
                    continue;
                File.Copy(old, temp);
                break;
            }
            if (!File.Exists(temp))
                await download(temp);
            if (!await Matches(temp, asset.Sha256, token))
                throw new InvalidDataException("Invalid cached setup.");
            File.Move(temp, path, true);
            return path;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    internal static bool TryExisting(string root, string? previous, string stage, string? expected, CancellationToken token)
    {
        if (!Valid(expected))
            return false;
        string? active = previous == null ? null : new FileInfo(previous).Directory?.Parent?.Parent?.FullName;
        var dirs = Directory.EnumerateDirectories(root, "Build-*").OrderDescending().ToList();
        if (active != null && dirs.Remove(active))
            dirs.Insert(0, active);
        foreach (var dir in dirs.Take(6))
        {
            token.ThrowIfCancellationRequested();
            if (!Plain(dir))
                continue;
            foreach (
                var home in Directory
                    .EnumerateDirectories(dir, "HNS-Plus*")
                    .Where(h =>
                        Path.GetFileName(h) == "HNS-Plus" || Path.GetFileName(h).StartsWith("HNS-Plus.failed-", StringComparison.Ordinal)
                    )
            )
            {
                string launcher = Path.Combine(home, "Launcher");
                if (!Plain(home) || !Directory.Exists(launcher) || !Plain(launcher))
                    continue;
                if (Reuse(Path.Combine(launcher, "artifacts"), stage, expected, token, Path.Combine(root, ".hns-cache", "tools-seen.txt")))
                    return true;
            }
        }
        return false;
    }

    static IEnumerable<string> Files(string dir, CancellationToken token)
    {
        foreach (var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked tool input.");
            if (item is DirectoryInfo)
            {
                foreach (string path in Files(item.FullName, token))
                    yield return path;
            }
            else
                yield return item.FullName;
        }
    }

    private static string Glance(string source, List<string> files, string expected, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(expected.ToUpperInvariant() + "\n"));
        foreach (string name in files)
        {
            token.ThrowIfCancellationRequested();
            var info = new FileInfo(Path.Combine(source, name));
            hash.AppendData(Encoding.UTF8.GetBytes($"{name}\0{info.Length}\0{info.LastWriteTimeUtc.Ticks}\n"));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static bool Seen(string? file, string glance)
    {
        try
        {
            return file != null && File.Exists(file) && File.ReadAllLines(file).Contains(glance, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Remember(string? file, string glance)
    {
        if (file == null)
            return;
        TryDelete(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file, File.Exists(file) ? [glance, .. File.ReadAllLines(file).Take(3)] : [glance]);
        });
    }

    internal static bool TryLink(string to, string from) => OperatingSystem.IsWindows() && Link(to, from, IntPtr.Zero) != 0;

    // Only immutable compiler/dependency inputs may be linked. Never link generated
    // code, installers, Ninja output or user files. Only publish a complete, verified tree.
    internal static bool Reuse(string source, string stage, string? expected, CancellationToken token, string? seen = null)
    {
        token.ThrowIfCancellationRequested();
        if (!Valid(expected) || !Directory.Exists(source))
            return false;
        string dest = Path.Combine(stage, Tools);
        if (Directory.Exists(dest))
            return false;
        string temp = Path.Combine(stage, ".tools-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            if (!Plain(source))
                return false;
            var files = Files(source, token)
                .Select(f => Path.GetRelativePath(source, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)
                .ToList();
            if (files.Count == 0)
                return false;
            // Reading 17,000 files takes minutes with a virus scanner. Once they were right, it is enough that
            // none of them has another size or time.
            string quick = Glance(source, files, expected!, token);
            if (!Seen(seen, quick))
            {
                using var tree = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                foreach (string name in files)
                {
                    token.ThrowIfCancellationRequested();
                    using var input = File.OpenRead(Path.Combine(source, name));
                    tree.AppendData(Encoding.UTF8.GetBytes(name + "\0" + Convert.ToHexString(SHA256.HashData(input)) + "\n"));
                }
                if (!Convert.ToHexString(tree.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
                    return false;
                Remember(seen, quick);
            }
            Directory.CreateDirectory(temp);
            var parents = new HashSet<string>();
            foreach (string name in files)
            {
                token.ThrowIfCancellationRequested();
                string from = Path.Combine(source, name),
                    to = Path.Combine(temp, name);
                string parent = Path.GetDirectoryName(to)!;
                if (parents.Add(parent))
                    Directory.CreateDirectory(parent);
                if (!OperatingSystem.IsWindows() || Link(to, from, IntPtr.Zero) == 0)
                    File.Copy(from, to);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Directory.Move(temp, dest);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            if (Directory.Exists(temp))
                Directory.Delete(temp, true);
        }
    }
}
