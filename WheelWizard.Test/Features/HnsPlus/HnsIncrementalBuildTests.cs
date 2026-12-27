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

    public void Dispose() => Directory.Delete(root, true);
}
