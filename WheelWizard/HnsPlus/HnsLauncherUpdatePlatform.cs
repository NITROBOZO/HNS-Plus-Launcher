using System.Diagnostics;
using System.IO.Compression;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Processes;

namespace WheelWizard.HnsPlus;

public interface IHnsReleaseFeed
{
    Task<HnsRelease> GetLatestAsync(CancellationToken cancellationToken = default);
}

public sealed class HnsReleaseFeed : IHnsReleaseFeed
{
    public Task<HnsRelease> GetLatestAsync(CancellationToken cancellationToken = default) => HnsState.Feed(cancellationToken);
}

public interface IHnsLauncherUpdatePlatform
{
    Task<OperationResult> ExecuteUpdateAsync(
        HnsRelease release,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default
    );
}

public sealed class HnsLauncherUpdatePlatform(IApplicationProcess application, IProcessLauncher processes) : IHnsLauncherUpdatePlatform
{
    public async Task<OperationResult> ExecuteUpdateAsync(
        HnsRelease release,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        string? stageDirectory = null;
        string? replacementExecutable = null;
        string? scriptPath = null;
        var updateScriptStarted = false;
        try
        {
            if (!OperatingSystem.IsWindows())
                return new OperationError { Message = "Automatic HNS Plus Launcher updates are supported on Windows only." };

            var currentExecutable = application.ExecutablePath;
            var currentDirectory = currentExecutable is null ? null : Path.GetDirectoryName(currentExecutable);
            if (currentExecutable is null || currentDirectory is null || !File.Exists(currentExecutable))
                return new OperationError { Message = "The current launcher location could not be determined." };

            stageDirectory = Path.Combine(HnsState.Data, "LauncherUpdate-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stageDirectory);
            var packagePath = Path.Combine(stageDirectory, "launcher.zip");
            var downloadProgress = progress is null
                ? null
                : new Progress<HnsDownloadProgress>(p => progress.Report(new DownloadProgress(p.BytesReceived, p.TotalBytes)));

            await HnsState.Download(release.Launcher, packagePath, downloadProgress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var extractedDirectory = Path.Combine(stageDirectory, "package");
            ZipFile.ExtractToDirectory(packagePath, extractedDirectory);
            var packageExecutable = Path.Combine(extractedDirectory, "HNS-Plus-Launcher.exe");
            if (!File.Exists(packageExecutable))
                return new OperationError { Message = "The downloaded launcher package is missing HNS-Plus-Launcher.exe." };

            replacementExecutable = currentExecutable + ".update.exe";
            File.Copy(packageExecutable, replacementExecutable, overwrite: true);
            var backupExecutable =
                currentExecutable + "." + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N") + ".bak";
            scriptPath = Path.Combine(currentDirectory, "hnsplus-update-" + Guid.NewGuid().ToString("N") + ".ps1");
            File.WriteAllText(
                scriptPath,
                CreateUpdateScript(application.Id, currentExecutable, replacementExecutable, backupExecutable, stageDirectory)
            );

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", scriptPath },
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = currentDirectory,
            };
            processes.Start(startInfo);
            updateScriptStarted = true;
            application.Exit(0);
            return Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new OperationError
            {
                Message = $"Failed to prepare the HNS Plus Launcher update: {exception.Message}",
                Exception = exception,
            };
        }
        finally
        {
            if (!updateScriptStarted)
            {
                if (replacementExecutable is not null && File.Exists(replacementExecutable))
                    File.Delete(replacementExecutable);
                if (scriptPath is not null && File.Exists(scriptPath))
                    File.Delete(scriptPath);
                if (stageDirectory is not null && Directory.Exists(stageDirectory))
                    Directory.Delete(stageDirectory, recursive: true);
            }
        }
    }

    private static string CreateUpdateScript(
        int processId,
        string currentExecutable,
        string replacementExecutable,
        string backupExecutable,
        string stageDirectory
    ) =>
        $$"""
            $ErrorActionPreference = 'Stop'
            $processIdToReplace = {{processId}}
            $target = {{ShellQuoting.QuotePowerShellArgument(currentExecutable)}}
            $replacement = {{ShellQuoting.QuotePowerShellArgument(replacementExecutable)}}
            $backup = {{ShellQuoting.QuotePowerShellArgument(backupExecutable)}}
            $stage = {{ShellQuoting.QuotePowerShellArgument(stageDirectory)}}
            $script = $MyInvocation.MyCommand.Path

            while (Get-Process -Id $processIdToReplace -ErrorAction SilentlyContinue) {
                Start-Sleep -Milliseconds 250
            }

            try {
                Move-Item -LiteralPath $target -Destination $backup -ErrorAction Stop
                Move-Item -LiteralPath $replacement -Destination $target -ErrorAction Stop
                $updated = Start-Process -FilePath $target -PassThru -ErrorAction Stop
                Start-Sleep -Seconds 3
                if ($updated.HasExited) {
                    throw 'The updated launcher exited during startup.'
                }
            }
            catch {
                if (Test-Path -LiteralPath $backup) {
                    if (Test-Path -LiteralPath $target) {
                        Remove-Item -LiteralPath $target -Force
                    }
                    Move-Item -LiteralPath $backup -Destination $target -ErrorAction Stop
                    Start-Process -FilePath $target -ErrorAction SilentlyContinue
                }
                throw
            }
            finally {
                Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath $script -Force -ErrorAction SilentlyContinue
            }
            """;
}
