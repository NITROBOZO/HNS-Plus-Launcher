using System.Runtime.InteropServices;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.HnsPlus;
using WheelWizard.Recomp;
using WheelWizard.Shared.Platform;

namespace WheelWizard.Test.Features.Recomp;

[Collection("HnsStateFeature")]
public class RecompPathsTests
{
    [Fact]
    public void WindowsLayout_KeepsRuntimeStateUnderPortableRoot_AndFollowsRelocation()
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
        var location = Substitute.For<IApplicationDataLocation>();
        var root = fs.Path.GetFullPath("/first");
        location.DirectoryPath.Returns(_ => root);
        var environment = Substitute.For<IRuntimeEnvironment>();
        environment.IsWindows.Returns(true);
        var paths = new RecompPaths(location, fs, environment);

        Assert.True(paths.IsPortableInstall);
        Assert.Equal(fs.Path.Combine(root, "Recomp", "UserData", "Config.toml"), paths.ConfigFilePath);
        Assert.Equal(fs.Path.Combine(root, "Recomp", "UserData", "NAND"), paths.PrivateNandFolderPath);
        Assert.Equal(fs.Path.Combine(root, "Recomp", "Install", "WiiCompiled-Setup.exe"), paths.SetupFilePath);

        root = fs.Path.GetFullPath("/relocated");

        Assert.Equal(fs.Path.Combine(root, "Recomp", "UserData", "Config.toml"), paths.ConfigFilePath);
        Assert.Equal(fs.Path.Combine(root, "Recomp", "Nand"), paths.NandCopyFolderPath);
        Assert.Equal(fs.Path.Combine(root, "Recomp", "portable.txt"), paths.PortableMarkerFilePath);
    }

    [CollectionDefinition("HnsStateFeature", DisableParallelization = true)]
    public sealed class HnsStateFeatureCollection { }

    [Theory]
    [InlineData(Architecture.X64)]
    [InlineData(Architecture.Arm64)]
    public void LinuxLayout_LeavesBackendStateInXdgData_WhenLauncherDataMoves(Architecture architecture)
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        var location = Substitute.For<IApplicationDataLocation>();
        var root = "/first";
        location.DirectoryPath.Returns(_ => root);
        var environment = Substitute.For<IRuntimeEnvironment>();
        environment.IsLinux.Returns(true);
        environment.OSArchitecture.Returns(architecture);
        environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).Returns("/xdg/data");
        var paths = new RecompPaths(location, fs, environment);

        Assert.False(paths.IsPortableInstall);
        Assert.Equal("/xdg/data/WiiCompiled/Config.toml", paths.ConfigFilePath);
        Assert.Equal("/xdg/data/WiiCompiled/NAND", paths.PrivateNandFolderPath);
        Assert.Equal("/xdg/data/WiiCompiled/install-state.json", paths.LinuxBackendStateFilePath);
        Assert.Equal("/first/Recomp/Install/WiiCompiled-Setup.AppImage", paths.SetupFilePath);

        root = "/relocated";

        Assert.Equal("/xdg/data/WiiCompiled/Config.toml", paths.ConfigFilePath);
        Assert.Equal("/xdg/data/WiiCompiled/install-state.json", paths.LinuxBackendStateFilePath);
        Assert.Equal("/relocated/Recomp/Cache", paths.CacheFolderPath);
        Assert.Equal("/relocated/Recomp/Install/install-state.json", paths.InstallStateFilePath);
        Assert.Equal("/relocated/Recomp/Nand", paths.NandCopyFolderPath);
    }

    [Fact]
    public void MacLayout_KeepsBackendStateInApplicationSupport_AndInstallsTheDownloadedRun()
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.MacOS));
        var location = Substitute.For<IApplicationDataLocation>();
        location.DirectoryPath.Returns("/first");
        var environment = Substitute.For<IRuntimeEnvironment>();
        environment.IsMacOS.Returns(true);
        environment.OSArchitecture.Returns(Architecture.Arm64);
        environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).Returns("/support");
        var paths = new RecompPaths(location, fs, environment);

        Assert.False(paths.IsPortableInstall);
        Assert.Equal("/support/WiiCompiled/Config.toml", paths.ConfigFilePath);
        Assert.Equal("/support/WiiCompiled/NAND", paths.PrivateNandFolderPath);
        Assert.Equal("/support/WiiCompiled/install-state.json", paths.LinuxBackendStateFilePath);
        Assert.Equal("/first/Recomp/Install/WiiCompiled-Setup-macos.run", paths.SetupFilePath);
    }

    [Fact]
    public void HnsWiiCompiledConfigPath_UsesTheLauncherManagedBuildUserData()
    {
        var previousConfig = HnsState.Config;
        var previousIsHnsApp = HnsState.IsHnsApp;
        var buildRoot = Path.Combine(Path.GetTempPath(), "HnsRecompSettings-" + Guid.NewGuid().ToString("N"));
        var executable = Path.Combine(buildRoot, "HNS-Plus", "build-win", "HNS-Plus.exe");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
            File.WriteAllText(executable, string.Empty);
            HnsState.IsHnsApp = true;
            HnsState.Config = new HnsConfig { Mode = HnsState.WiiCompiledMode, ManagedExecutable = executable };
            var fileSystem = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Windows));
            var location = Substitute.For<IApplicationDataLocation>();
            location.DirectoryPath.Returns("/wheel-wizard");
            var environment = Substitute.For<IRuntimeEnvironment>();
            environment.IsWindows.Returns(true);
            var paths = new RecompPaths(location, fileSystem, environment);

            var userDataPath = Path.Combine(Path.GetDirectoryName(executable)!, "UserData");
            Assert.Equal(Path.Combine(userDataPath, "Config.toml"), paths.ConfigFilePath);
            Assert.Equal(Path.Combine(userDataPath, "NAND"), paths.PrivateNandFolderPath);

            HnsState.Config.Mode = HnsState.DolphinMode;

            Assert.Equal(Path.Combine(userDataPath, "Config.toml"), paths.ConfigFilePath);
            Assert.Equal(Path.Combine(userDataPath, "NAND"), paths.PrivateNandFolderPath);
        }
        finally
        {
            HnsState.Config = previousConfig;
            HnsState.IsHnsApp = previousIsHnsApp;
            if (Directory.Exists(buildRoot))
                Directory.Delete(buildRoot, recursive: true);
        }
    }
}
