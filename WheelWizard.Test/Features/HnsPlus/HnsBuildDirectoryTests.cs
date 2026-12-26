using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

[Collection("HnsStateFeature")]
public class HnsBuildDirectoryTests
{
    [Fact]
    public void ValidateBuildDirectory_AcceptsShortDefaultPath()
    {
        Assert.Equal(@"C:\HNSP", HnsState.ValidateBuildDirectory(@"C:\HNSP"));
        Assert.Equal(@"C:\HNSP", HnsState.ValidateBuildDirectory(@"C:\HNSP\"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"C:\HNS Plus")]
    [InlineData(@"C:\HNSP\BuildFolderNameThatIsTooLongForTheSetupPath")]
    public void ValidateBuildDirectory_RejectsUnsupportedSetupPaths(string path)
    {
        Assert.Throws<IOException>(() => HnsState.ValidateBuildDirectory(path));
    }

    [Fact]
    public void FindWiiCompiledExecutable_UsesNewestLauncherBuildAndIgnoresLooseExecutables()
    {
        string root = Path.Combine(Path.GetTempPath(), "HnsPlusBuild-" + Guid.NewGuid().ToString("N"));
        string older = CreateExecutable(root, "Build-20261225000000");
        string latest = CreateExecutable(root, "Build-20261226000000");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "HNS-Plus.exe"), []);

        try
        {
            Assert.Equal(latest, HnsState.FindWiiCompiledExecutable(root));
            Assert.NotEqual(older, latest);
            Assert.Null(HnsState.FindIncompleteWiiCompiledBuild(root, "6:abc"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FindWiiCompiledExecutable_ReturnsNullWhenNoLauncherBuildExists()
    {
        string root = Path.Combine(Path.GetTempPath(), "HnsPlusBuild-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.Null(HnsState.FindWiiCompiledExecutable(root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FindIncompleteWiiCompiledBuild_ResumesNewestBuildCacheWithoutExecutable()
    {
        string root = Path.Combine(Path.GetTempPath(), "HnsPlusBuild-" + Guid.NewGuid().ToString("N"));
        string older = CreateIncompleteBuild(root, "Build-20261225000000");
        CreateExecutable(root, "Build-20261226000000");
        string latest = CreateIncompleteBuild(root, "Build-20261227000000");
        File.WriteAllText(Path.Combine(latest, "HNS-Plus", ".hns-verified-setup-v1"), "5:ABC");
        var wrong = CreateIncompleteBuild(root, "Build-20261228000000");
        File.WriteAllText(Path.Combine(wrong, "HNS-Plus", ".hns-verified-setup-v1"), "4:def");
        var legacy = CreateIncompleteBuild(root, "Build-20261229000000");
        File.WriteAllText(Path.Combine(legacy, "HNS-Plus", ".hns-launcher-build"), "5:abc");
        CreateIncompleteBuild(root, "Build-20261230000000");

        try
        {
            Assert.Equal(latest, HnsState.FindIncompleteWiiCompiledBuild(root, "5:abc"));
            Assert.NotEqual(older, latest);
            Assert.Null(HnsState.FindIncompleteWiiCompiledBuild(root, "6:abc"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FindIncompleteWiiCompiledBuild_ReturnsNullWithoutAnInterruptedBuildCache()
    {
        string root = Path.Combine(Path.GetTempPath(), "HnsPlusBuild-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Build-20261226000000"));
        try
        {
            Assert.Null(HnsState.FindIncompleteWiiCompiledBuild(root, "5:abc"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void PreviousWiiCompiledExecutableForDataPreservation_UsesConfiguredPathAfterBinaryRemoval()
    {
        var oldConfig = HnsState.Config;
        string root = Path.Combine(Path.GetTempPath(), "HnsPlusBuild-" + Guid.NewGuid().ToString("N"));
        string removedExecutable = Path.Combine(root, "Build-20261226000000", "HNS-Plus", "build-win", "HNS-Plus.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(removedExecutable)!);
        try
        {
            HnsState.Config = new() { BuildDirectory = root, ManagedExecutable = removedExecutable };

            Assert.Null(HnsState.WiiCompiledExecutable);
            Assert.Equal(removedExecutable, HnsState.PreviousWiiCompiledExecutableForDataPreservation());
        }
        finally
        {
            HnsState.Config = oldConfig;
            Directory.Delete(root, true);
        }
    }

    private static string CreateExecutable(string root, string buildName)
    {
        string path = Path.Combine(root, buildName, "HNS-Plus", "build-win", "HNS-Plus.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return path;
    }

    private static string CreateIncompleteBuild(string root, string buildName)
    {
        string build = Path.Combine(root, buildName);
        Directory.CreateDirectory(Path.Combine(build, "HNS-Plus", "build-win"));
        File.WriteAllText(Path.Combine(build, "HNS-Plus", "Install.ps1"), "");
        File.WriteAllText(Path.Combine(build, "HNS-Plus", "build-win", "build.ninja"), "");
        return build;
    }
}
