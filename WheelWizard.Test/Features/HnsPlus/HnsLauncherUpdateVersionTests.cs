using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsLauncherUpdateVersionTests
{
    [Theory]
    [InlineData("https://github.com/NITROBOZO/HNS-Plus-Launcher/releases/download/hns-1.2.14/HNS-Plus-Launcher-1.2.14.zip", true)]
    [InlineData("https://github.com/NITROBOZO/HNS-Plus/releases/download/hns-208.1/HNS-Plus-Riivolution.zip", true)]
    [InlineData("https://github.com/NITROBOZO/HNS-Plus/releases/download/hns-208.1/HNS-Plus-Windows.zip", true)]
    [InlineData("https://github.com/other/HNS-Plus/releases/download/hns-208.1/HNS-Plus-Windows.zip", false)]
    [InlineData("https://github.com.example.com/NITROBOZO/HNS-Plus/releases/download/hns-208.1/HNS-Plus-Windows.zip", false)]
    [InlineData("http://github.com/NITROBOZO/HNS-Plus/releases/download/hns-208.1/HNS-Plus-Windows.zip", false)]
    [InlineData("https://5c04a5cb.nip.io/HNS-Plus-Windows.zip", false)]
    public void AllowsOnlyProjectReleaseAssets(string url, bool allowed) => Assert.Equal(allowed, HnsState.IsReleaseAsset(new Uri(url)));

    [Theory]
    [InlineData("1.2.7", "1.2.8", true)]
    [InlineData("1.2.7", "1.2.7", false)]
    [InlineData("1.2.8", "1.2.7", false)]
    [InlineData("invalid", "1.2.8", false)]
    [InlineData("1.2.7", "invalid", false)]
    public void IsLauncherUpdateAvailable_ComparesValidVersions(string current, string latest, bool expected) =>
        Assert.Equal(expected, HnsState.IsLauncherUpdateAvailable(current, latest));

    [Theory]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    public void NativeCompatibilityFloorAllowsOptionalPatches(int installed, bool required)
    {
        var feed = new HnsRelease
        {
            ModVersion = "209.1",
            WiiCompiledVersion = 7,
            MinimumWiiCompiledVersion = 6,
        };
        Assert.Equal(required, HnsState.IsGameUpdateAvailable("209", installed, true, feed));
        Assert.True(HnsState.IsGameUpdateAvailable("209", installed, false, feed));
    }

    [Theory]
    [InlineData("208", 1, false, "208", 2, false)]
    [InlineData("207", 1, false, "208", 2, true)]
    [InlineData("208", 1, true, "208", 2, false)]
    [InlineData("208.1", 5, true, "208.2", 6, false)]
    [InlineData("208.1", 5, true, "209", 6, true)]
    [InlineData("209", 6, true, "208.1", 5, false)]
    [InlineData("208", 2, true, "208", 2, false)]
    [InlineData("208", 3, true, "208", 2, false)]
    [InlineData("207", 2, true, "208", 2, true)]
    public void IsGameUpdateAvailable_UsesModeAppropriateVersions(
        string installedMod,
        int installedBuild,
        bool isWiiCompiled,
        string latestMod,
        int latestBuild,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            HnsState.IsGameUpdateAvailable(
                installedMod,
                installedBuild,
                isWiiCompiled,
                new HnsRelease { ModVersion = latestMod, WiiCompiledVersion = latestBuild }
            )
        );
}
