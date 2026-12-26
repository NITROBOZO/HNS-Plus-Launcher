using Semver;
using WheelWizard.AutoUpdating.Platforms;
using WheelWizard.Branding;
using WheelWizard.GitHub;
using WheelWizard.GitHub.Domain;
using WheelWizard.HnsPlus;
using WheelWizard.Shared.Platform;

namespace WheelWizard.AutoUpdating;

public interface IAutoUpdaterSingletonService
{
    bool IsUpdateAvailable { get; }
    event EventHandler? UpdateAvailable;
    Task CheckForUpdatesAsync();
    Task ShowAvailableUpdateAsync();
}

public class AutoUpdaterSingletonService(
    IUpdatePlatform updatePlatform,
    IBrandingSingletonService brandingService,
    IGitHubSingletonService gitHubService,
    IUpdatePresentation presentation,
    IRuntimeEnvironment environment,
    TimeProvider time,
    IHnsReleaseFeed hnsReleaseFeed,
    IHnsLauncherUpdatePlatform hnsUpdatePlatform
) : IAutoUpdaterSingletonService
{
    private bool _manualUpdateShown;
    private bool _updatePromptOpen;
    private GithubRelease? _availableRelease;
    private HnsRelease? _availableHnsRelease;
    public bool IsUpdateAvailable => _availableRelease is not null || _availableHnsRelease is not null;
    public event EventHandler? UpdateAvailable;
    private string CurrentVersion => brandingService.Branding.Version;

    public async Task CheckForUpdatesAsync()
    {
        if (HnsState.IsHnsApp)
        {
            await CheckForHnsLauncherUpdateAsync();
            return;
        }

        var latestRelease = await GetLatestReleaseAsync();
        if (latestRelease?.TagName is null)
            return;

        _availableRelease = latestRelease;
        UpdateAvailable?.Invoke(this, EventArgs.Empty);
        if (!updatePlatform.SupportsAutomaticUpdate && _manualUpdateShown)
            return;

        await ShowAvailableUpdateAsync();
    }

    public async Task ShowAvailableUpdateAsync()
    {
        if (HnsState.IsHnsApp && _availableHnsRelease is { } hnsRelease && !_updatePromptOpen)
        {
            _updatePromptOpen = true;
            try
            {
                if (!await presentation.ConfirmHnsLauncherUpdateAsync(hnsRelease.Version, CurrentVersion))
                    return;

                var updateResult = await presentation.RunHnsLauncherUpdateAsync(
                    (progress, cancellation) => hnsUpdatePlatform.ExecuteUpdateAsync(hnsRelease, progress, cancellation)
                );
                if (updateResult.IsFailure)
                    await presentation.ShowHnsLauncherUpdateFailureAsync(updateResult.Error.Message);
            }
            finally
            {
                _updatePromptOpen = false;
            }
            return;
        }

        if (_availableRelease is not { TagName: not null } latestRelease || _updatePromptOpen)
            return;

        _updatePromptOpen = true;
        try
        {
            var latestVersion = latestRelease.TagName.TrimStart('v');
            if (!updatePlatform.SupportsAutomaticUpdate)
            {
                _manualUpdateShown = true;
                await presentation.ShowManualUpdateAsync(latestVersion, CurrentVersion);
                return;
            }

            var asset = updatePlatform.GetAssetForCurrentPlatform(latestRelease);
            if (asset is null || !await presentation.ConfirmUpdateAsync(latestVersion, CurrentVersion))
                return;

            var updateResult = await presentation.RunUpdateAsync(
                (progress, cancellation) => updatePlatform.ExecuteUpdateAsync(asset.BrowserDownloadUrl, progress, cancellation)
            );
            if (updateResult.IsFailure)
                await presentation.ShowUpdateFailureAsync(updateResult.Error.Message);
        }
        finally
        {
            _updatePromptOpen = false;
        }
    }

    private async Task CheckForHnsLauncherUpdateAsync()
    {
        HnsRelease release;
        try
        {
            release = await hnsReleaseFeed.GetLatestAsync();
        }
        catch (Exception exception)
            when (exception is HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            await presentation.ShowHnsLauncherUpdateCheckFailureAsync(exception.Message);
            return;
        }

        if (!Version.TryParse(release.Version, out _) || !Version.TryParse(CurrentVersion, out _))
        {
            await presentation.ShowHnsLauncherUpdateCheckFailureAsync("The update feed or installed launcher has an invalid version.");
            return;
        }

        if (!HnsState.IsLauncherUpdateAvailable(CurrentVersion, release.Version))
            return;

        _availableHnsRelease = release;
        UpdateAvailable?.Invoke(this, EventArgs.Empty);
        await ShowAvailableUpdateAsync();
    }

    private async Task<GithubRelease?> GetLatestReleaseAsync()
    {
        var releasesResult = await gitHubService.GetReleasesAsync();
        if (releasesResult.IsFailure)
        {
            await presentation.ShowCheckFailureAsync(releasesResult.Error.Message);

            return null;
        }

        if (releasesResult.Value.Count == 0)
            return null;

        // Get the current version
        var currentVersion = SemVersion.Parse(CurrentVersion, SemVersionStyles.Any);

        // Iterate over the latest 3 releases and find the newest one that has an asset for this platform
        GithubRelease? bestMatch = null;
        SemVersion? bestVersion = null;

        foreach (var release in releasesResult.Value)
        {
            if (release.TagName == null!)
                continue;

            if (release.Prerelease)
                continue;

            if (!SemVersion.TryParse(release.TagName.TrimStart('v'), SemVersionStyles.Any, out var releaseVersion))
                continue;
            if (releaseVersion.ComparePrecedenceTo(currentVersion) <= 0)
                continue;

            if (
                environment.IsLinux && (release.PublishedAt is not { } publishedAt || time.GetUtcNow() - publishedAt < TimeSpan.FromDays(1))
            )
                continue;

            var asset = updatePlatform.GetAssetForCurrentPlatform(release);
            if (updatePlatform.SupportsAutomaticUpdate && asset is null)
                continue;

            if (bestVersion is null || releaseVersion.ComparePrecedenceTo(bestVersion) > 0)
            {
                bestMatch = release;
                bestVersion = releaseVersion;
            }
        }

        return bestMatch;
    }
}
