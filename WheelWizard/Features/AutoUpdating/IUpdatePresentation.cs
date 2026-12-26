using WheelWizard.Shared.Downloads;

namespace WheelWizard.AutoUpdating;

public interface IUpdatePresentation
{
    Task<bool> ConfirmUpdateAsync(string latestVersion, string currentVersion);
    Task<bool> ConfirmHnsLauncherUpdateAsync(string latestVersion, string currentVersion);
    Task<bool> ConfirmElevationAsync();
    Task ShowCheckFailureAsync(string message);
    Task ShowHnsLauncherUpdateCheckFailureAsync(string message);
    Task ShowUpdateFailureAsync(string message);
    Task ShowHnsLauncherUpdateFailureAsync(string message);
    Task ShowManualUpdateAsync(string latestVersion, string currentVersion);
    Task<OperationResult> RunUpdateAsync(Func<IProgress<DownloadProgress>, CancellationToken, Task<OperationResult>> operation);
    Task<OperationResult> RunHnsLauncherUpdateAsync(Func<IProgress<DownloadProgress>, CancellationToken, Task<OperationResult>> operation);
}
