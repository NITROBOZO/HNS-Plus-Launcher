using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public sealed class HnsIncrementalBuildTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "HnsInc-" + Guid.NewGuid().ToString("N"));
    string Live => Path.Combine(root, "Build-old", "HNS-Plus");
    string Stage => Path.Combine(root, "Build-new");
    string Fresh => Path.Combine(Stage, "HNS-Plus");
    string Exe => Path.Combine(Live, "build-win", "HNS-Plus.exe");

    static void Write(string home, string file, string value = "original")
    {
        string path = Path.Combine(home, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, value);
    }

    public HnsIncrementalBuildTests()
    {
        foreach (var home in new[] { Live, Fresh })
        foreach (
            var file in new[]
            {
                "Launcher/artifacts/portable-tools/llvm-mingw/bin/clang-22.exe",
                "Launcher/artifacts/portable-tools/llvm-mingw/bin/x86_64-w64-mingw32-clang++.exe",
                "Launcher/NativeBuildFlags.ps1",
                "projects/mkwii/hns.yml",
                "runtime/test.h",
                "aurora-main/input.cpp",
            }
        )
            Write(home, file);
        Write(Live, HnsState.SetupMarker, "5:" + new string('A', 64));
        Write(Live, "build-win/CMakeCache.txt", "CMAKE_HOME_DIRECTORY:INTERNAL=" + Live.Replace('\\', '/') + "/runtime");
        foreach (
            var file in new[]
            {
                "build-win/.ninja_log",
                "build-win/.ninja_deps",
                "build-win/build.ninja",
                "build-win/HNS-Plus.exe",
                "build-win/UserData/save",
                "build-win/hns/My Stuff/custom",
                "build-win/hns/UI/outdated",
                "Assets/DATA/sys/main.dol",
                "Assets/DATA/files/rel/StaticR.rel",
                "generated/build_shards/shards.cmake",
            }
        )
            Write(Live, file);
    }

    [Fact]
    public void RequiresCompletedManagedBuildAndMatchingCache()
    {
        Assert.Equal(Live, HnsIncrementalBuild.Candidate(root, Exe, 5, 6));
        Assert.Null(HnsIncrementalBuild.Candidate(root, Exe, 5, 5));
        Assert.Null(HnsIncrementalBuild.Candidate(root, Exe, 6, 7));
        Assert.Null(HnsIncrementalBuild.Candidate(Stage, Exe, 5, 6));
        Write(Live, "build-win/CMakeCache.txt", "wrong directory");
        Assert.Null(HnsIncrementalBuild.Candidate(root, Exe, 5, 6));
    }

    [Fact]
    public void DifferentToolchainFallsBackBeforeCopy()
    {
        Write(Fresh, "Launcher/artifacts/portable-tools/llvm-mingw/bin/clang-22.exe", "modified");
        Assert.Null(HnsIncrementalBuild.Prepare(Live, Stage, default));
        Assert.False(Directory.Exists(Path.Combine(Fresh, "build-win")));
    }

    [Fact]
    public void RollbackRestoresOriginalAfterPartialLink()
    {
        using (var update = HnsIncrementalBuild.Prepare(Live, Stage, default)!)
        {
            update.Activate();
            Assert.False(File.Exists(Exe));
            Write(Live, "build-win/HNS-Plus.exe", "incomplete");
        }
        Assert.Equal("original", File.ReadAllText(Exe));
        Assert.False(Directory.Exists(Live + ".pending"));
    }

    [Fact]
    public void CommitPreservesUserFilesAndOnlyIdenticalTimestamps()
    {
        var old = DateTime.UtcNow.AddDays(-2);
        File.SetLastWriteTimeUtc(Path.Combine(Live, "runtime/test.h"), old);
        File.SetLastWriteTimeUtc(Path.Combine(Live, "aurora-main/input.cpp"), old);
        Write(Fresh, "runtime/test.h", "modified");
        using (var update = HnsIncrementalBuild.Prepare(Live, Stage, default)!)
        {
            update.Activate();
            Write(Live, "build-win/HNS-Plus.exe", "updated");
            update.Commit();
        }
        Assert.Equal("updated", File.ReadAllText(Exe));
        Assert.Equal(old, File.GetLastWriteTimeUtc(Path.Combine(Live, "aurora-main/input.cpp")));
        Assert.NotEqual(old, File.GetLastWriteTimeUtc(Path.Combine(Live, "runtime/test.h")));
        Assert.True(File.Exists(Path.Combine(Live, "build-win/UserData/save")));
        Assert.True(File.Exists(Path.Combine(Live, "build-win/hns/My Stuff/custom")));
        Assert.False(File.Exists(Path.Combine(Live, "build-win/hns/UI/outdated")));
    }

    [Fact]
    public void RestoreAfterInterruptedSwap()
    {
        Directory.Move(Live, Live + ".pending");
        Write(Live, "build-win/HNS-Plus.exe", "incomplete");
        HnsIncrementalBuild.Recover(Exe, root);
        Assert.Equal("original", File.ReadAllText(Exe));
    }

    [Fact]
    public void CancellationLeavesOriginalIntact()
    {
        Assert.Throws<OperationCanceledException>(() => HnsIncrementalBuild.Prepare(Live, Stage, new CancellationToken(true)));
        Assert.Equal("original", File.ReadAllText(Exe));
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("missing")]
    [InlineData("corrupt")]
    [InlineData("changedHooks")]
    [InlineData("changedScript")]
    [InlineData("badManifest")]
    [InlineData("unsupported")]
    public void OnlyExactTargetOutputsCanSkipTranslation(string scenario)
    {
        static string Hash(string text) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
        const string script = "& $cli translate-recursive a\n& $cli emit-base-manifest b\n& $cli translate-mod c";
        Write(Live, "build/hns/Code.pul", "old");
        Write(Fresh, "build/hns/Code.pul", "new");
        Write(Fresh, "Install.ps1", "& ./resume-hns.ps1");
        var supplied = scenario == "changedScript" ? script + " different" : script;
        Write(Fresh, "resume-hns.ps1", supplied);
        var hashes = new Dictionary<string, string> { ["build/hns/Code.pul"] = Hash("new"), ["resume-hns.ps1"] = Hash(script) };
        foreach (
            var name in new[]
            {
                "generated-online/base_translation_mod_awareness.json",
                "generated-online/base_translation_output.json",
                "generated-online/base_translation_sources.bin",
                "build/base-online/mkwii_base_function_ranges.json",
                "build/base-online/mkwii_base_main_text.bin",
                "build/base-online/mkwii_base_manifest.json",
                "build/base-online/mkwii_base_rel_text.bin",
            }
        )
        {
            bool metadata = name.StartsWith("generated-online/") && name.EndsWith(".json");
            hashes[name] = Hash(metadata ? Hash("new").ToLowerInvariant() : name);
            if (scenario == "missing" && name.EndsWith("sources.bin"))
                continue;
            Write(Live, name, metadata ? Hash("old").ToLowerInvariant() : name);
        }
        if (scenario == "corrupt")
            Write(Live, "build/base-online/mkwii_base_rel_text.bin", "damaged");
        if (scenario == "changedHooks")
            hashes["generated-online/base_translation_output.json"] = Hash("other");
        if (scenario != "unsupported")
            Write(Fresh, "base-translation.json", scenario == "badManifest" ? "{" : System.Text.Json.JsonSerializer.Serialize(hashes));

        using var update = HnsIncrementalBuild.Prepare(Live, Stage, default)!;
        Assert.Equal(scenario == "valid", update.ReusesTranslation);
        Assert.Equal(supplied, File.ReadAllText(Path.Combine(Fresh, "resume-hns.ps1")));
        Assert.Equal(scenario == "valid", File.Exists(Path.Combine(Fresh, "Install.cached.ps1")));
        Assert.Equal(scenario == "valid", File.Exists(Path.Combine(Fresh, "generated-online/base_translation_sources.bin")));
        if (!update.ReusesTranslation)
            return;
        string cached = File.ReadAllText(Path.Combine(Fresh, "resume-cached.ps1"));
        Assert.DoesNotContain("translate-recursive", cached);
        Assert.DoesNotContain("emit-base-manifest", cached);
        Assert.Contains("translate-mod", cached);
        Assert.Equal(
            Hash("new").ToLowerInvariant(),
            File.ReadAllText(Path.Combine(Fresh, "generated-online/base_translation_output.json"))
        );
    }

    public void Dispose() => Directory.Delete(root, true);
}
