using System.IO.Abstractions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WheelWizard.CustomDistributions;
using WheelWizard.CustomDistributions.Presentation;
using WheelWizard.HnsPlus;
using WheelWizard.Launching;
using WheelWizard.Recomp;
using WheelWizard.Settings;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Views.Dialogs;
using WheelWizard.WiiManagement;

namespace WheelWizard.Settings.Views;

public partial class OtherSettings : UserControl
{
    private readonly IFileSystem fileSystem;

    private readonly bool _settingsAreDisabled;

    private IFilePickerService FilePicker { get; }

    private ICustomDistributionPaths DistributionPaths { get; }

    private ICustomDistributionSingletonService CustomDistributionSingletonService { get; }

    private ISettingsManager SettingsService { get; }

    private ILauncherProvider Launchers { get; }

    private IGameNandLocator GameNandLocator { get; }

    public OtherSettings(
        IFileSystem fileSystem,
        IFilePickerService filePicker,
        ICustomDistributionPaths distributionPaths,
        ICustomDistributionSingletonService customDistributionSingletonService,
        ISettingsManager settingsService,
        ILauncherProvider launchers,
        IGameNandLocator gameNandLocator
    )
    {
        this.fileSystem = fileSystem;
        FilePicker = filePicker;
        DistributionPaths = distributionPaths;
        CustomDistributionSingletonService = customDistributionSingletonService;
        SettingsService = settingsService;
        Launchers = launchers;
        GameNandLocator = gameNandLocator;
        InitializeComponent();
        _settingsAreDisabled = !HnsState.IsHnsApp && !SettingsService.DolphinPathsSetupCorrectly();
        DisabledWarningText.IsVisible = _settingsAreDisabled;

        // Recomp can be enabled with only a game image configured. Disable the Dolphin-only
        // controls individually so the recomp switch never becomes trapped behind Dolphin setup.
        LaunchRrOnStartup.IsEnabled = !_settingsAreDisabled;
        DolphinReinstallButton.IsEnabled = !_settingsAreDisabled;
        OpenGameFolderButton.IsEnabled = !_settingsAreDisabled && fileSystem.Directory.Exists(DistributionPaths.RootFolderPath);
        OpenSaveFolderButton.IsEnabled = !_settingsAreDisabled;
        if (!_settingsAreDisabled)
            LoadSettings();
        ForceLoadSettings();
        RefreshRetroRewindVersion();
        if (HnsState.IsHnsApp)
        {
            DistributionSectionLabel.Text = "HNS Plus";
            LaunchOnStartupLabel.Text = "Launch HNS Plus on startup";
            LaunchOnStartupHelperText.Text = "Start HNS Plus when Wheel Wizard opens.";
            InstallationLabel.Text = "HNS Plus version";
            GameFolderLabel.Text = "HNS Plus folder";
            GameFolderHelperText.Text = "The installed HNS Plus mod and files.";
            DolphinReinstallButton.Text = "Update";
            DolphinReinstallButton.Tone = WheelWizard.Views.Components.ActionButtonTone.Secondary;
            OpenGameFolderButton.IsEnabled = fileSystem.Directory.Exists(HnsState.ModRoot);
            OpenSaveFolderButton.IsEnabled = fileSystem.Directory.Exists(GameNandLocator.Current.FolderPath);
        }

        // Attach event handlers after loading settings to avoid unwanted triggers
        LaunchRrOnStartup.IsCheckedChanged += ClickLaunchRrOnStartup;
        EnableRecomp.IsCheckedChanged += ClickEnableRecomp;
    }

    private void LoadSettings()
    {
        // Only loads when the settings are not disabled (aka when the paths are set up correctly)
        LaunchRrOnStartup.IsChecked = SettingsService.Get<bool>(SettingsService.LAUNCH_RR_ON_STARTUP);
        OpenGameFolderButton.IsEnabled = fileSystem.Directory.Exists(DistributionPaths.RootFolderPath);
        OpenSaveFolderButton.IsEnabled = fileSystem.Directory.Exists(DistributionPaths.SaveFolderPath);
    }

    private void ForceLoadSettings()
    {
        // Always loads

        // The recomp only runs where a setup backend exists for it, so elsewhere the whole section stays hidden.
        // A Windows too old for the setup still shows it, to say why it cannot be turned on.
        var recompSupported = RecompPlatform.IsSupported;
        RecompSectionLabel.IsVisible = recompSupported || RecompPlatform.IsWindowsTooOld;
        RecompBorder.IsVisible = recompSupported || RecompPlatform.IsWindowsTooOld;
        EnableRecomp.IsEnabled = recompSupported;
        if (recompSupported)
            EnableRecomp.IsChecked = SettingsService.Get<bool>(SettingsService.ENABLE_RECOMP);
        else if (RecompPlatform.IsWindowsTooOld)
            EnableRecompHelperText.Text = t("helper_text.recomp_needs_newer_windows");

        if (HnsState.IsHnsApp && recompSupported)
            EnableRecompHelperText.Text = "Uses WiiCompiled as the home-page launcher. Turn this off to use Dolphin and HNS Plus instead.";
    }

    private void RefreshRetroRewindVersion()
    {
        if (HnsState.IsHnsApp)
        {
            RetroRewindVersionText.Text = string.IsNullOrWhiteSpace(HnsState.InstalledModVersion)
                ? "Not installed"
                : $"v{HnsState.InstalledModVersion}";
            return;
        }
        var version = CustomDistributionSingletonService.RetroRewind.GetCurrentVersion()?.ToString() ?? t("state.unknown");
        RetroRewindVersionText.Text = t("helper_text.installed_version", new { version = version });
    }

    private void ClickLaunchRrOnStartup(object? sender, RoutedEventArgs e)
    {
        SettingsEditing.Set(SettingsService, SettingsService.LAUNCH_RR_ON_STARTUP, LaunchRrOnStartup.IsChecked == true);
    }

    private void ClickEnableRecomp(object? sender, RoutedEventArgs e)
    {
        var enabled = EnableRecomp.IsChecked == true;
        SettingsEditing.Set(SettingsService, SettingsService.ENABLE_RECOMP, enabled);
        if (HnsState.IsHnsApp)
        {
            HnsState.Config.Mode = enabled ? HnsState.WiiCompiledMode : HnsState.DolphinMode;
            HnsState.Save();
        }
    }

    private async void Reinstall_RetroRewind(object sender, RoutedEventArgs e)
    {
        if (HnsState.IsHnsApp)
        {
            var hnsResult = await Launchers.GetActiveLauncher().Update();
            if (hnsResult.IsFailure)
                MessageTranslationHelper.ShowMessage(hnsResult.Error);
            RefreshRetroRewindVersion();
            return;
        }

        var progressWindow = new ProgressWindow();
        OperationResult result;
        try
        {
            progressWindow.Show();
            result = await CustomDistributionSingletonService.RetroRewind.ReinstallAsync(progressWindow);
        }
        catch (Exception exception)
        {
            result = Fail(exception);
        }
        finally
        {
            progressWindow.Close();
            RefreshRetroRewindVersion();
        }

        if (result.IsFailure)
            MessageTranslationHelper.ShowMessage(result.Error);
    }

    private void OpenSaveFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        if (HnsState.IsHnsApp)
        {
            FilePicker.OpenFolderInFileManager(GameNandLocator.Current.FolderPath);
            return;
        }
        FilePicker.OpenFolderInFileManager(DistributionPaths.SaveFolderPath);
    }

    private void GameFileFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (HnsState.IsHnsApp)
        {
            var path = HnsState.IsWiiCompiled
                ? Path.GetDirectoryName(HnsState.WiiCompiledExecutable ?? HnsState.ModRoot)!
                : HnsState.ModRoot;
            if (fileSystem.Directory.Exists(path))
                FilePicker.OpenFolderInFileManager(path);
            return;
        }
        if (!fileSystem.Directory.Exists(DistributionPaths.RootFolderPath))
            return;

        FilePicker.OpenFolderInFileManager(DistributionPaths.RootFolderPath);
    }
}
