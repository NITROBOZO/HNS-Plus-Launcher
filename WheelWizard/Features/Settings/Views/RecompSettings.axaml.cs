using System.IO.Abstractions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WheelWizard.HnsPlus;
using WheelWizard.Recomp;
using WheelWizard.Settings;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

namespace WheelWizard.Settings.Views;

public partial class RecompSettings : UserControl
{
    private readonly IFileSystem fileSystem;

    private bool _loading;
    private readonly Func<HnsLauncherPage>? hnsPage;

    private IFilePickerService FilePicker { get; }

    private ISettingsManager SettingsService { get; }

    private IRecompSettingManager RecompSettingsFile { get; }

    private IRecompDolphinDataService? DolphinData { get; }

    private IRecompEnvironment? RecompEnvironment { get; }

    private IRecompInstallService? RecompInstallService { get; }

    private IRecompPaths RecompPaths { get; }

    public RecompSettings(
        IFileSystem fileSystem,
        IFilePickerService filePicker,
        ISettingsManager settingsService,
        IRecompSettingManager recompSettingsFile,
        IRecompPaths recompPaths,
        IRecompDolphinDataService? dolphinData = null,
        IRecompEnvironment? recompEnvironment = null,
        IRecompInstallService? recompInstallService = null,
        Func<HnsLauncherPage>? hnsPage = null
    )
    {
        this.hnsPage = hnsPage;
        this.fileSystem = fileSystem;
        FilePicker = filePicker;
        SettingsService = settingsService;
        RecompSettingsFile = recompSettingsFile;
        RecompPaths = recompPaths;
        DolphinData = dolphinData;
        RecompEnvironment = recompEnvironment;
        RecompInstallService = recompInstallService;
        InitializeComponent();

        if (HnsState.IsHnsApp)
        {
            InstallationSectionLabel.Text = "HNS Plus WiiCompiled";
            NotInstalledMessage.Text = "Build WiiCompiled from Home using your own Mario Kart Wii ISO or WBFS.";
            UninstallButton.IsVisible = false;
        }

        // Config.toml is also written by the in-game settings bar, so opening the page rereads the
        // file rather than trusting whatever was loaded at startup.
        RecompSettingsFile.ReloadSettings(RecompPaths.ConfigFilePath);
        LoadSettings();

        // Attached after loading, so populating a control never writes it straight back.
        ShareDolphinData.IsCheckedChanged += ShareDolphinData_OnChanged;
        ResolutionDropdown.SelectionChanged += Resolution_OnChanged;
        GraphicsApiDropdown.SelectionChanged += GraphicsApi_OnChanged;
        ShowFps.IsCheckedChanged += ShowFps_OnChanged;
        PreventStutters.IsCheckedChanged += PreventStutters_OnChanged;
        GxWorker.IsCheckedChanged += GxWorker_OnChanged;
    }

    private bool IsInstalled =>
        HnsState.IsHnsApp ? HnsState.WiiCompiledExecutable is not null : RecompInstallService is { IsInstalled: true };

    private string InstallFolderPath =>
        HnsState.IsHnsApp && HnsState.WiiCompiledExecutable is { } executable
            ? fileSystem.Path.GetDirectoryName(executable)!
            : RecompEnvironment?.InstallFolderPath ?? RecompPaths.InstallFolderPath;

    private void LoadSettings()
    {
        _loading = true;
        try
        {
            var installed = IsInstalled;
            NotInstalledText.IsVisible = !installed;
            VideoBorder.IsEnabled = installed;
            InstallationBorder.IsEnabled = installed;

            var installFolder = InstallFolderPath;
            InstallLocationText.Text = installFolder;
            OpenInstallFolder.IsEnabled = installed && fileSystem.Directory.Exists(installFolder);
            UninstallButton.IsEnabled = installed && !HnsState.IsHnsApp;
            WiiCompiledVersionText.Text = HnsState.IsHnsApp
                ? installed && !string.IsNullOrWhiteSpace(HnsState.Config.WiiCompiledModVersion)
                    ? $"v{HnsState.Config.WiiCompiledModVersion}"
                    : installed
                        ? "Built by HNS Plus Launcher"
                        : t("state.unknown")
                : t("helper_text.installed_version", new { version = installed ? t("state.loading") : t("state.unknown") });
            if (installed && HnsState.IsHnsApp && HnsState.IsWiiCompiled && hnsPage != null)
                _ = CheckHnsBuildAsync();
            if (installed && !HnsState.IsHnsApp)
                _ = RefreshWiiCompiledVersionAsync();

            LoadVideoSettings();

            var sharingDolphinData = DolphinData is { IsSharingEnabled: true, SourceNandFolderPath: not null };
            ShareDolphinData.IsChecked = sharingDolphinData;
            SharedNandWarningIcon.IsVisible = sharingDolphinData;

            var cloneFolder = RecompPaths.NandCopyFolderPath;
            DolphinCloneStatus.Text = fileSystem.Directory.Exists(cloneFolder)
                ? t("status.recomp_dolphin_clone_available", new { path = cloneFolder })
                : t("status.recomp_dolphin_clone_missing");
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task CheckHnsBuildAsync()
    {
        HnsUpdateButton.IsVisible = false;
        var installed = HnsState.Config.WiiCompiledVersion;
        WiiCompiledVersionText.Text = $"Installed build {installed}";
        try
        {
            var release = await HnsState.GameFeed();
            release = HnsDisc.Windows(release) ?? release;
            if (!HnsState.IsWiiCompiled || release.WiiCompiledVersion <= installed || installed != HnsState.Config.WiiCompiledVersion)
                return;
            var required = HnsState.IsGameUpdateAvailable(HnsState.InstalledModVersion, installed, true, release);
            WiiCompiledVersionText.Text += $" - Build {release.WiiCompiledVersion} ({(required ? "required for online" : "optional")})";
            HnsUpdateButton.IsVisible = true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            WiiCompiledVersionText.Text += " - Update check unavailable";
        }
    }

    private async void HnsUpdate_OnClick(object? sender, RoutedEventArgs e)
    {
        if (hnsPage == null || !HnsState.IsWiiCompiled)
            return;
        HnsUpdateButton.IsEnabled = false;
        try
        {
            var result = await hnsPage().InstallFromHomeAsync();
            if (result.IsFailure)
                WiiCompiledVersionText.Text = result.Error.Message;
            else
                await CheckHnsBuildAsync();
        }
        finally
        {
            HnsUpdateButton.IsEnabled = true;
        }
    }

    private async Task RefreshWiiCompiledVersionAsync()
    {
        var version = RecompInstallService is null ? null : await RecompInstallService.GetInstalledVersionAsync();
        if (!IsInstalled)
            return;
        WiiCompiledVersionText.Text = t("helper_text.installed_version", new { version = version ?? t("state.unknown") });
    }

    #region WiiCompiled video settings

    private void LoadVideoSettings()
    {
        ResolutionDropdown.Items.Clear();
        foreach (var multiplier in RecompVideoConfig.ResolutionMultipliers)
        {
            ResolutionDropdown.Items.Add(RecompVideoConfig.DescribeResolution(multiplier));
        }

        ResolutionDropdown.SelectedIndex = FindClosestResolutionIndex(
            SettingsService.Get<double>(SettingsService.RECOMP_RESOLUTION_MULTIPLIER)
        );

        GraphicsApiDropdown.Items.Clear();
        foreach (var api in RecompVideoConfig.OfferedGraphicsApis)
        {
            GraphicsApiDropdown.Items.Add(RecompVideoConfig.DescribeGraphicsApi(api));
        }

        // A value outside the offered list (such as the backend default "auto") simply shows no
        // selection; it is replaced the moment the user picks a real one.
        var currentApi = SettingsService.Get<string>(SettingsService.RECOMP_GRAPHICS_API);
        GraphicsApiDropdown.SelectedIndex = RecompVideoConfig.OfferedGraphicsApis.ToList().IndexOf(currentApi);

        ShowFps.IsChecked = SettingsService.Get<bool>(SettingsService.RECOMP_SHOW_FPS);
        PreventStutters.IsChecked = SettingsService.Get<bool>(SettingsService.RECOMP_PREVENT_STUTTERS);
        GxWorker.IsChecked = SettingsService.Get<bool>(SettingsService.RECOMP_GX_WORKER);
    }

    /// <summary>
    /// Maps whatever multiplier the recomp currently holds onto the nearest offered option, so a value
    /// set outside Wheel Wizard is shown as the closest thing rather than as an empty dropdown.
    /// </summary>
    private static int FindClosestResolutionIndex(double multiplier)
    {
        var multipliers = RecompVideoConfig.ResolutionMultipliers;
        var bestIndex = 0;
        var bestDistance = double.MaxValue;
        for (var index = 0; index < multipliers.Count; index++)
        {
            var distance = Math.Abs(multipliers[index] - multiplier);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            bestIndex = index;
        }

        return bestIndex;
    }

    private void Resolution_OnChanged(object? sender, SelectionChangedEventArgs e)
    {
        var index = ResolutionDropdown.SelectedIndex;
        if (_loading || index < 0 || index >= RecompVideoConfig.ResolutionMultipliers.Count)
            return;

        SettingsEditing.Set(SettingsService, SettingsService.RECOMP_RESOLUTION_MULTIPLIER, RecompVideoConfig.ResolutionMultipliers[index]);
    }

    private void GraphicsApi_OnChanged(object? sender, SelectionChangedEventArgs e)
    {
        var index = GraphicsApiDropdown.SelectedIndex;
        if (_loading || index < 0 || index >= RecompVideoConfig.OfferedGraphicsApis.Count)
            return;

        SettingsEditing.Set(SettingsService, SettingsService.RECOMP_GRAPHICS_API, RecompVideoConfig.OfferedGraphicsApis[index]);
    }

    private void ShowFps_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading)
            return;

        SettingsEditing.Set(SettingsService, SettingsService.RECOMP_SHOW_FPS, ShowFps.IsChecked == true);
    }

    private void PreventStutters_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading)
            return;

        SettingsEditing.Set(SettingsService, SettingsService.RECOMP_PREVENT_STUTTERS, PreventStutters.IsChecked == true);
    }

    private void GxWorker_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading)
            return;

        SettingsEditing.Set(SettingsService, SettingsService.RECOMP_GX_WORKER, GxWorker.IsChecked == true);
    }

    #endregion

    private async void ShareDolphinData_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading || DolphinData is null)
            return;

        if (ShareDolphinData.IsChecked != true)
        {
            DolphinData.SetSharingEnabled(false);
            await ApplyNandSettingAsync();
            LoadSettings();
            return;
        }

        var userFolder = DolphinData.LinkedUserFolderPath ?? await Task.Run(DolphinData.FindCandidateUserFolder);
        if (userFolder is null)
        {
            LoadSettings();
            await new MessageBoxWindow()
                .SetMessageType(MessageBoxWindow.MessageType.Warning)
                .SetTitleText(t("status.recomp_dolphin_data_not_found"))
                .SetInfoText(t("helper_text.recomp_dolphin_data_not_found"))
                .ShowDialog();
            return;
        }

        var confirmed = await new YesNoWindow()
            .SetMainText(t("question.recomp_share_dolphin_data.title"))
            .SetExtraText(t("question.recomp_share_dolphin_data.extra"))
            .SetButtonText(t("action.recomp_nand_share"), t("action.cancel"))
            .SetButtonTones(WheelWizard.Views.Components.ActionButtonTone.Primary, WheelWizard.Views.Components.ActionButtonTone.Secondary)
            .AwaitAnswer();
        if (!confirmed)
        {
            LoadSettings();
            return;
        }

        var result = DolphinData.Link(userFolder);
        if (result.IsFailure)
        {
            await new MessageBoxWindow()
                .SetMessageType(MessageBoxWindow.MessageType.Error)
                .SetTitleText(t("status.recomp_dolphin_data_not_found"))
                .SetInfoText(result.Error.Message)
                .ShowDialog();
        }
        else
        {
            await ApplyNandSettingAsync();
        }
        LoadSettings();
    }

    private async void CloneDolphinData_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DolphinData is null)
            return;

        var sourceNand = await Task.Run(() => DolphinData.SourceNandFolderPath);
        if (sourceNand is null)
        {
            await new MessageBoxWindow()
                .SetMessageType(MessageBoxWindow.MessageType.Warning)
                .SetTitleText(t("status.recomp_dolphin_data_not_found"))
                .SetInfoText(t("helper_text.recomp_dolphin_data_not_found"))
                .ShowDialog();
            return;
        }

        var cloneFolder = RecompPaths.NandCopyFolderPath;
        if (fileSystem.Directory.Exists(cloneFolder))
        {
            var overwrite = await new YesNoWindow()
                .SetMainText(t("question.recomp_overwrite_dolphin_clone.title"))
                .SetExtraText(t("question.recomp_overwrite_dolphin_clone.extra"))
                .SetButtonText(t("action.clone"), t("action.cancel"))
                .SetButtonTones(
                    WheelWizard.Views.Components.ActionButtonTone.Primary,
                    WheelWizard.Views.Components.ActionButtonTone.Secondary
                )
                .AwaitAnswer();
            if (!overwrite)
                return;
        }

        var progressText = t("progress.recomp_copying_nand");
        var progressWindow = new ProgressWindow(progressText).SetGoal(progressText).SetIndeterminate();
        IsEnabled = false;
        progressWindow.Show();
        try
        {
            var copyResult = await Task.Run(DolphinData.CopyNandForRecomp);
            if (copyResult.IsFailure)
            {
                MessageTranslationHelper.ShowMessage(copyResult.Error);
                return;
            }

            // A clone is private data, so completing one also leaves direct sharing mode.
            DolphinData.SetCopyEnabled(true);
            DolphinData.SetSharingEnabled(false);
            if (await ApplyNandSettingAsync())
                ViewUtils.ShowSnackbar(t("status.recomp_dolphin_data_cloned"));
        }
        finally
        {
            progressWindow.Close();
            IsEnabled = true;
            LoadSettings();
        }
    }

    /// <summary>
    /// The runtime reads <c>paths.nand_root</c> from its Config.toml at launch, so a changed sharing
    /// choice takes effect on the next launch without reinstalling anything.
    /// </summary>
    private async Task<bool> ApplyNandSettingAsync()
    {
        var dolphinData = DolphinData;
        if (dolphinData is null)
            return false;

        var result = await Task.Run(dolphinData.ApplySelectedNand);
        if (result.IsFailure)
            MessageTranslationHelper.ShowMessage(result.Error);
        return result.IsSuccess;
    }

    private void OpenInstallFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var installFolder = InstallFolderPath;
        if (fileSystem.Directory.Exists(installFolder))
            FilePicker.OpenFolderInFileManager(installFolder);
    }

    private async void Uninstall_OnClick(object? sender, RoutedEventArgs e)
    {
        if (HnsState.IsHnsApp || RecompInstallService is null)
            return;

        var extraText =
            RecompInstallService.PreservesSharedDataOnUninstall ? t("question.recomp_uninstall.extra_preserved")
            : DolphinData is { IsSharingEnabled: true, SourceNandFolderPath: not null } ? t("question.recomp_uninstall.extra_shared")
            : DolphinData is { CopyEnabled: true, NandFolderPath: not null } ? t("question.recomp_uninstall.extra_copy")
            : t("question.recomp_uninstall.extra_private");
        var confirmed = await new YesNoWindow()
            .SetMainText(t("question.recomp_uninstall.title"))
            .SetExtraText(extraText)
            .SetButtonText(t("action.un_install"), t("action.cancel"))
            .AwaitAnswer();
        if (!confirmed)
            return;

        var progressText = t("progress.uninstalling_recomp");
        var progressWindow = new ProgressWindow(progressText).SetGoal(progressText).SetIndeterminate();

        IsEnabled = false;
        progressWindow.Show();
        try
        {
            var result = await RecompInstallService.UninstallAsync();
            if (result.IsFailure)
            {
                MessageTranslationHelper.ShowMessage(result.Error);
                return;
            }

            // The next install asks about the data again, unless WiiCompiled's data was kept (then it stays in use).
            DolphinData?.ForgetNandChoice();
            ViewUtils.ShowSnackbar(t("status.recomp_uninstalled"));
        }
        finally
        {
            progressWindow.Close();
            IsEnabled = true;
            LoadSettings();
        }
    }
}
