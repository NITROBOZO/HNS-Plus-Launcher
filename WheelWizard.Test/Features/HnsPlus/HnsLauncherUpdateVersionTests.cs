using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsLauncherUpdateVersionTests
{
    [Theory]
    [InlineData("1.2.7", "1.2.8", true)]
    [InlineData("1.2.7", "1.2.7", false)]
    [InlineData("1.2.8", "1.2.7", false)]
    [InlineData("invalid", "1.2.8", false)]
    [InlineData("1.2.7", "invalid", false)]
    public void IsLauncherUpdateAvailable_ComparesValidVersions(string current, string latest, bool expected) =>
        Assert.Equal(expected, HnsState.IsLauncherUpdateAvailable(current, latest));

    [Theory]
    [InlineData("208", 1, false, "208", 2, false)]
    [InlineData("207", 1, false, "208", 2, true)]
    [InlineData("208", 1, true, "208", 2, true)]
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
