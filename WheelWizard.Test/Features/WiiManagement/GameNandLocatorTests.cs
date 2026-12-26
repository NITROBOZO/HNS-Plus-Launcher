using WheelWizard.Dolphin.Paths;
using WheelWizard.HnsPlus;
using WheelWizard.Recomp;
using WheelWizard.Settings;
using WheelWizard.WiiManagement;

namespace WheelWizard.Test.Features.WiiManagement;

[Collection("HnsStateFeature")]
public class GameNandLocatorTests
{
    [Fact]
    public void DolphinModeUsesTheConfiguredDolphinNand()
    {
        var oldConfig = HnsState.Config;
        var oldIsHnsApp = HnsState.IsHnsApp;
        try
        {
            HnsState.IsHnsApp = true;
            HnsState.Config = new() { Mode = HnsState.DolphinMode };

            var settings = Substitute.For<ISettingsManager>();
            settings.IsRecompModeActive().Returns(false);
            var dolphinPaths = Substitute.For<IDolphinPaths>();
            dolphinPaths.UserFolderPath.Returns(@"C:\Dolphin\User");
            dolphinPaths.WiiFolderPath.Returns(@"C:\Dolphin\User\Wii");

            var locator = CreateLocator(settings, dolphinPaths);

            Assert.Equal(new GameNand(@"C:\Dolphin\User\Wii", GameNandKind.Dolphin), locator.Current);
        }
        finally
        {
            HnsState.Config = oldConfig;
            HnsState.IsHnsApp = oldIsHnsApp;
        }
    }

    [Fact]
    public void WiiCompiledModeUsesTheSelectedSharedNand()
    {
        var settings = Substitute.For<ISettingsManager>();
        settings.IsRecompModeActive().Returns(true);
        var recompData = Substitute.For<IRecompDolphinDataService>();
        recompData.IsSharingEnabled.Returns(true);
        recompData.NandFolderPath.Returns(@"C:\Dolphin\User\Wii");

        var locator = CreateLocator(settings, Substitute.For<IDolphinPaths>(), recompData);

        Assert.Equal(new GameNand(@"C:\Dolphin\User\Wii", GameNandKind.WiiCompiledShared), locator.Current);
    }

    [Fact]
    public void WiiCompiledModeUsesTheSelectedPrivateCopy()
    {
        var settings = Substitute.For<ISettingsManager>();
        settings.IsRecompModeActive().Returns(true);
        var recompData = Substitute.For<IRecompDolphinDataService>();
        recompData.IsSharingEnabled.Returns(false);
        recompData.CopyEnabled.Returns(true);
        recompData.NandFolderPath.Returns(@"C:\WheelWizard\Recomp\Nand");

        var locator = CreateLocator(settings, Substitute.For<IDolphinPaths>(), recompData);

        Assert.Equal(new GameNand(@"C:\WheelWizard\Recomp\Nand", GameNandKind.WiiCompiledCopy), locator.Current);
    }

    [Fact]
    public void WiiCompiledModeUsesTheConfiguredPrivateNandWhenNoDolphinDataIsSelected()
    {
        var settings = Substitute.For<ISettingsManager>();
        settings.IsRecompModeActive().Returns(true);
        var recompPaths = Substitute.For<IRecompPaths>();
        recompPaths.PrivateNandFolderPath.Returns(@"C:\HNSP\Build\HNS-Plus\UserData\NAND");

        var locator = CreateLocator(settings, Substitute.For<IDolphinPaths>(), recompPaths: recompPaths);

        Assert.Equal(new GameNand(@"C:\HNSP\Build\HNS-Plus\UserData\NAND", GameNandKind.WiiCompiledPrivate), locator.Current);
    }

    private static GameNandLocator CreateLocator(
        ISettingsManager settings,
        IDolphinPaths dolphinPaths,
        IRecompDolphinDataService? recompData = null,
        IRecompPaths? recompPaths = null
    ) => new(settings, recompPaths ?? Substitute.For<IRecompPaths>(), dolphinPaths, recompData);
}
