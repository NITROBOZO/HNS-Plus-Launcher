using Avalonia.Threading;
using WheelWizard.AutoUpdating;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Platform;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

namespace WheelWizard.AutoUpdating.Presentation;

public sealed class UpdatePresentation(IRuntimeEnvironment environment) : IUpdatePresentation
{
    public async Task<bool> ConfirmUpdateAsync(string latestVersion, string currentVersion) =>
        await Dispatcher.UIThread.InvokeAsync(
            () =>
                new YesNoWindow()
                    .SetButtonText(t("action.update"), t("action.maybe_later"))
                    .SetMainText(t("question.new_version_wh_wz.title"))
                    .SetExtraText(
                        t("question.new_version_wh_wz.extra", new { latestVersion = latestVersion, currentVersion = currentVersion })!
                    )
                    .AwaitAnswer()
        );

    public async Task<bool> ConfirmHnsLauncherUpdateAsync(string latestVersion, string currentVersion) =>
        await Dispatcher.UIThread.InvokeAsync(
            () =>
                new YesNoWindow { ModalTitle = "HNS Plus Launcher" }
                    .SetButtonText("Update", "Maybe later")
                    .SetMainText("HNS Plus Launcher update available")
                    .SetExtraText(
                        $"Version {latestVersion} is available. You are currently using version {currentVersion}.\n\n"
                            + "Download and install this update from the HNS Plus server now?"
                    )
                    .AwaitAnswer()
        );

    public async Task<bool> ConfirmElevationAsync() =>
        await Dispatcher.UIThread.InvokeAsync(
            () =>
                new YesNoWindow().SetMainText(t("question.update_admin.title")).SetExtraText(t("question.update_admin.extra")).AwaitAnswer()
        );

    public async Task ShowCheckFailureAsync(string message) =>
        await Dispatcher.UIThread.InvokeAsync(
            () =>
                new MessageBoxWindow()
                    .SetMessageType(MessageBoxWindow.MessageType.Error)
                    .SetTitleText("Failed to check for updates")
                    .SetInfoText("An error occurred while checking for updates. Please try again later.\nError: " + message)
                    .ShowDialog()
        );

    public async Task ShowHnsLauncherUpdateCheckFailureAsync(string message) =>
        await Dispatcher.UIThread.InvokeAsync(
            () =>
                new MessageBoxWindow()
                    .SetMessageType(MessageBoxWindow.MessageType.Warning)
                    .SetTitleText("Unable to check for HNS Plus Launcher updates")
                    .SetInfoText("The HNS Plus update server could not be reached. Please try again later.\nError: " + message)
                    .ShowDialog()
        );

    public async Task ShowUpdateFailureAsync(string message) =>
        await Dispatcher.UIThread.InvokeAsync(
            () =>
                new MessageBoxWindow()
                    .SetMessageType(MessageBoxWindow.MessageType.Warning)
                    .SetTitleText("Unable to update Wheel Wizard")
                    .SetInfoText(message)
                    .ShowDialog()
        );

    public async Task ShowHnsLauncherUpdateFailureAsync(string message) =>
        await Dispatcher.UIThread.InvokeAsync(
            () =>
                new MessageBoxWindow()
                    .SetMessageType(MessageBoxWindow.MessageType.Warning)
                    .SetTitleText("Unable to update HNS Plus Launcher")
                    .SetInfoText(message)
                    .ShowDialog()
        );

    public async Task ShowManualUpdateAsync(string latestVersion, string currentVersion) =>
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var message = new MessageBoxWindow()
                .SetTitleText("New Wheel Wizard version")
                .SetWindowTitle("Update available")
                .SetTag($"v{latestVersion}")
                .SetInfoText(
                    $"There is a new Wheel Wizard version available!\nVersion {latestVersion} (You are currently on {currentVersion})\n\n"
                        + (
                            environment.IsLinux
                                ? "Update Wheel Wizard through your package manager.\n\nRelease details:"
                                : "You can manually update it by going to the GitHub releases at:"
                        )
                );
            message.SetLink("https://github.com/TeamWheelWizard/WheelWizard/releases");
            message.Show();
        });

    public async Task<OperationResult> RunUpdateAsync(
        Func<IProgress<DownloadProgress>, CancellationToken, Task<OperationResult>> operation
    ) => await RunUpdateAsync(operation, t("progress.update_wh_wz"), t("progress.latest_wh_wz_github"));

    public async Task<OperationResult> RunHnsLauncherUpdateAsync(
        Func<IProgress<DownloadProgress>, CancellationToken, Task<OperationResult>> operation
    ) => await RunUpdateAsync(operation, "Updating HNS Plus Launcher", "Downloading the verified update from the HNS Plus server.");

    private async Task<OperationResult> RunUpdateAsync(
        Func<IProgress<DownloadProgress>, CancellationToken, Task<OperationResult>> operation,
        string title,
        string extraText
    ) =>
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var owner = BaseWindow.GetModalOwner();
            using var cancellation = new CancellationTokenSource();
            ProgressWindow? window = null;
            var finished = false;
            var progress = new Progress<DownloadProgress>(update =>
            {
                if (finished)
                    return;
                if (window is null)
                {
                    window = new ProgressWindow(title).SetExtraText(extraText).SetCancellationTokenSource(cancellation);
                    window.SetModalOwner(owner);
                    window.Show();
                }
                if (update.Retrying)
                    window.SetExtraText($"Retrying... Attempt {update.Attempt}");
                window.SetGoal((update.TotalBytes ?? -1) / (1024d * 1024d));
                window.UpdateProgress(update.Percentage);
            });
            try
            {
                return await operation(progress, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return Ok();
            }
            finally
            {
                finished = true;
                window?.SetCancellationTokenSource(null);
                window?.Close();
            }
        });
}
