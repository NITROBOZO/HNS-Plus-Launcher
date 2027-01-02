using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Launching;
using WheelWizard.Models.Enums;
using WheelWizard.Recomp;
using WheelWizard.Settings;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Navigation;
using WheelWizard.Views.Shell.Startup;
using WheelWizard.WiiManagement;
using WheelWizard.WiiManagement.MiiManagement;
using WheelWizard.WiiManagement.MiiManagement.Views;
using WheelWizard.WiiManagement.MiiManagement.Views.Editor;

namespace WheelWizard.HnsPlus;

public class HnsConfig
{
    public string Dolphin { get; set; } = "";
    public string Iso { get; set; } = "";
    public string Mode { get; set; } = "Dolphin";
    public string ModVersion { get; set; } = "";
    public int WiiCompiledVersion { get; set; }
    public string? WiiCompiledModVersion { get; set; }
    public string BuildDirectory { get; set; } = @"C:\HNSP";
    public string ManagedExecutable { get; set; } = "";

    // Character models too large to share get a smaller copy for the game.
}

public class Asset
{
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
}

public class HnsRelease
{
    public Dictionary<string, HnsRelease>? Regions { get; set; }

    // The Dolphin mode, one pack for all regions. The rest of the feed is 214, for
    // WiiCompiled and for launchers from before this field.
    public HnsRelease? Pulsar { get; set; }
    public string Version { get; set; } = "";
    public string ModVersion { get; set; } = "";
    public int WiiCompiledVersion { get; set; }

    // Set only when an older native build cannot participate online.
    public int? MinimumWiiCompiledVersion { get; set; }
    public string News { get; set; } = "";
    public Asset Mod { get; set; } = new();
    public Asset Setup { get; set; } = new();
    public Asset? SetupCore { get; set; }
    public string? ToolsTreeSha256 { get; set; }
    public Asset Launcher { get; set; } = new();
    public Asset Source { get; set; } = new();
}

public sealed record HnsDownloadProgress(long BytesReceived, long? TotalBytes);

public static class HnsState
{
    public const string ReleaseFeed = "https://github.com/NITROBOZO/HNS-Plus-Launcher/releases/latest/download/release.json";

    public static bool IsReleaseAsset(Uri uri) =>
        uri.IsAbsoluteUri
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host == "github.com"
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0
        && Regex.IsMatch(
            uri.AbsolutePath,
            @"^/NITROBOZO/HNS-Plus(?:-Launcher)?/releases/download/hns-[0-9]+(?:\.[0-9]+){1,3}/HNS-Plus-[a-zA-Z0-9.-]+\.zip$"
        );

    public const string DolphinMode = "Dolphin";
    public const string WiiCompiledMode = "WiiCompiled";
    public static bool IsHnsApp { get; set; }

    // A separate local launcher profile can target test builds without replacing the installed games.
    public static string Data =
        Environment.GetEnvironmentVariable("HNS_PLUS_TEST_PROFILE") is { Length: > 0 } test && Path.IsPathFullyQualified(test)
            ? test
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HNSPlusLauncher");
    public static HnsConfig Config = new();

    // The pack beside the launcher itself.
    public static bool PortableDolphin => HnsPulsar.Complete(AppContext.BaseDirectory);
    public static string ModRoot => PortableDolphin ? AppContext.BaseDirectory : Path.Combine(Data, "Mod");
    public static string DolphinXml => HnsPulsar.Xml(ModRoot);
    public static string DolphinMyStuff => Path.Combine(HnsPulsar.Hns(ModRoot), "My Stuff");
    public static string DolphinUser => Path.Combine(Data, "DolphinUser");
    public static string InstalledModVersion => IsWiiCompiled ? Config.WiiCompiledModVersion ?? Config.ModVersion : Config.ModVersion;
    public static bool IsWiiCompiled => Config.Mode == WiiCompiledMode;
    public static string DefaultBuildDirectory => @"C:\HNSP";
    public static string? WiiCompiledExecutable =>
        File.Exists(Config.ManagedExecutable) ? Config.ManagedExecutable : FindWiiCompiledExecutable(Config.BuildDirectory);

    public static string? PreviousWiiCompiledExecutableForDataPreservation() =>
        WiiCompiledExecutable ?? (string.IsNullOrWhiteSpace(Config.ManagedExecutable) ? null : Config.ManagedExecutable);

    public static string Nand
    {
        get
        {
            if (Config.Mode == DolphinMode)
                return Path.Combine(DolphinUser, "Wii");
            string root = WiiCompiledExecutable is { } executable ? Path.GetDirectoryName(executable)! : Path.Combine(Data, "Game");
            return Path.Combine(root, "UserData", "NAND");
        }
    }

    public static void Load()
    {
        Directory.CreateDirectory(Data);
        string file = Path.Combine(Data, "hns-client.json");
        if (File.Exists(file))
            Config = JsonSerializer.Deserialize<HnsConfig>(File.ReadAllText(file)) ?? new();
        HnsIncrementalBuild.Recover(Config.ManagedExecutable, Config.BuildDirectory);
        // Snapshot legacy shared metadata before any Dolphin update changes it.
        Config.WiiCompiledModVersion ??= Config.WiiCompiledVersion > 0 ? Config.ModVersion : "";
        if (Config.Mode is not (DolphinMode or WiiCompiledMode))
            Config.Mode = DolphinMode;
        if (string.IsNullOrWhiteSpace(Config.BuildDirectory))
            Config.BuildDirectory = DefaultBuildDirectory;
    }

    public static void Save() =>
        File.WriteAllText(
            Path.Combine(Data, "hns-client.json"),
            JsonSerializer.Serialize(Config, new JsonSerializerOptions { WriteIndented = true })
        );

    public static RunningGames Games => new(Path.Combine(Data, "running-games.json"));

    public static bool Running(string mode) => Games.Any(mode, mode == WiiCompiledMode ? WiiCompiledExecutable : null);

    public static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    public static string ValidateBuildDirectory(string directory)
    {
        string requestedPath = directory.Trim();
        if (!Regex.IsMatch(requestedPath, @"^[A-Za-z]:\\[A-Za-z0-9_.\\-]+\\?$"))
            throw new IOException(@"Choose a build directory on a drive using only letters, numbers, '.', '_', '-', and '\'.");

        string fullPath = Path.GetFullPath(requestedPath).TrimEnd('\\');
        string setupRoot = Path.Combine(fullPath, "Build-00000000000000", "HNS-Plus");
        if (setupRoot.Length > 54)
            throw new IOException(
                @"The build directory is too long. Choose a path that keeps the HNS setup folder at 54 characters or less."
            );

        return fullPath;
    }

    public static string? FindWiiCompiledExecutable(string buildDirectory)
    {
        if (!Directory.Exists(buildDirectory))
            return null;

        return Directory
            .EnumerateDirectories(buildDirectory, "Build-*", SearchOption.TopDirectoryOnly)
            .OrderByDescending(static path => path, StringComparer.Ordinal)
            .Select(static path => Path.Combine(path, "HNS-Plus", "build-win", "HNS-Plus.exe"))
            .FirstOrDefault(File.Exists);
    }

    public static string? FindIncompleteWiiCompiledBuild(string buildDirectory, string identity)
    {
        if (!Directory.Exists(buildDirectory))
            return null;

        return Directory
            .EnumerateDirectories(buildDirectory, "Build-*", SearchOption.TopDirectoryOnly)
            .OrderByDescending(static path => Path.GetFileName(path), StringComparer.Ordinal)
            .FirstOrDefault(path =>
                MatchesSetup(path, identity)
                && File.Exists(Path.Combine(path, "HNS-Plus", "Install.ps1"))
                && File.Exists(Path.Combine(path, "HNS-Plus", "build-win", "build.ninja"))
                && !File.Exists(Path.Combine(path, "HNS-Plus", "build-win", "HNS-Plus.exe"))
            );
    }

    // Older launchers also tagged unknown caches on resume. Only trust markers
    // written after extracting a verified installer in this version or later.
    internal const string SetupMarker = ".hns-verified-setup-v1";

    private static bool MatchesSetup(string path, string identity)
    {
        try
        {
            string marker = Path.Combine(path, "HNS-Plus", SetupMarker);
            return File.Exists(marker) && File.ReadAllText(marker).Equals(identity, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A release beside the launcher, in desktop/release.json. Its Urls are the names of
    // ZIPs there. For installing without a download and for testing before a release.
    static string LocalFolder => Path.Combine(AppContext.BaseDirectory, "desktop");
    public static bool PortableBuild => File.Exists(Path.Combine(LocalFolder, "release.json"));

    internal static bool IsLocalAsset(string url) => Regex.IsMatch(url, @"\AHNS-Plus-[a-zA-Z0-9.-]+\.zip\z");

    static readonly JsonSerializerOptions FeedOptions = new() { PropertyNameCaseInsensitive = true };

    public static async Task<HnsRelease> GameFeed(CancellationToken token = default)
    {
        if (!PortableBuild)
            return await Feed(token);
        await using var file = File.OpenRead(Path.Combine(LocalFolder, "release.json"));
        return await JsonSerializer.DeserializeAsync<HnsRelease>(file, FeedOptions, token) ?? throw new IOException("Empty release.json.");
    }

    public static async Task<HnsRelease> Feed(CancellationToken cancellationToken = default)
    {
        return await Http.GetFromJsonAsync<HnsRelease>(ReleaseFeed, FeedOptions, cancellationToken)
            ?? throw new IOException("Empty update feed.");
    }

    public static bool IsLauncherUpdateAvailable(string currentVersion, string latestVersion) =>
        Version.TryParse(currentVersion, out var current) && Version.TryParse(latestVersion, out var latest) && latest > current;

    public static bool IsGameUpdateAvailable(string installedModVersion, int installedBuildVersion, bool isWiiCompiled, HnsRelease release)
    {
        if (!isWiiCompiled)
            return release.ModVersion != installedModVersion;
        if (installedBuildVersion > release.WiiCompiledVersion)
            return false;
        // A declared compatibility floor wins. Legacy feeds use the room ID
        // before the first dot (208 and 208.1 share an online protocol).
        if (release.MinimumWiiCompiledVersion is int minimum && minimum > 0 && minimum <= release.WiiCompiledVersion)
            return installedBuildVersion < minimum;
        return installedModVersion.Split('.')[0] != release.ModVersion.Split('.')[0];
    }

    public static async Task Download(
        Asset asset,
        string path,
        IProgress<HnsDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? earlier = null
    )
    {
        if (PortableBuild && IsLocalAsset(asset.Url))
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                await using var input = File.OpenRead(Path.Combine(LocalFolder, asset.Url));
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    await input.CopyToAsync(output, cancellationToken);
                    output.Position = 0;
                    var actual = Convert.ToHexString(await SHA256.HashDataAsync(output, cancellationToken));
                    if (!actual.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new IOException(asset.Url + " beside the launcher is incomplete or another version.");
                }
                File.Move(temp, path, true);
            }
            finally
            {
                File.Delete(temp);
            }
            return;
        }
        if (
            !Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri)
            || !IsReleaseAsset(uri)
            || !Regex.IsMatch(asset.Sha256 ?? "", @"^[A-Fa-f0-9]{64}$")
        )
            throw new IOException("Unexpected download location.");
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (directory is null)
            throw new IOException("Download path has no parent directory.");
        Directory.CreateDirectory(directory);
        if (
            earlier is { Count: > 0 }
            && await HnsZipDelta.TryAsync(HnsZipDelta.FromServer(Http, uri), asset.Sha256!, earlier, fullPath, progress, cancellationToken)
        )
            return;
        string temporaryPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            long? totalBytes = response.Content.Headers.ContentLength;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var destination = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long received = 0;
                progress?.Report(new HnsDownloadProgress(received, totalBytes));
                while (true)
                {
                    int count = await source.ReadAsync(buffer, cancellationToken);
                    if (count == 0)
                        break;
                    await destination.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    received += count;
                    progress?.Report(new HnsDownloadProgress(received, totalBytes));
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            string actual;
            await using (var input = File.OpenRead(temporaryPath))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(input, cancellationToken));
            if (!actual.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Download checksum failed. Please retry.");
            File.Move(temporaryPath, fullPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}

public sealed class HnsDesktopStartup(IServiceProvider services) : IDesktopStartup
{
    public async Task StartAsync(
        IClassicDesktopStyleApplicationLifetime desktop,
        WheelWizard.ApplicationLifecycle.StartupOptions options,
        CancellationToken cancel
    )
    {
        HnsState.IsHnsApp = true;
        HnsState.Load();
        var settings = services.GetRequiredService<ISettingsManager>();
        settings.LoadSettings();
        if (string.IsNullOrWhiteSpace(settings.Get<string>(settings.GAME_LOCATION)) && File.Exists(HnsState.Config.Iso))
            settings.GAME_LOCATION.Set(HnsState.Config.Iso);
        if (string.IsNullOrWhiteSpace(settings.Get<string>(settings.DOLPHIN_LOCATION)) && File.Exists(HnsState.Config.Dolphin))
            settings.DOLPHIN_LOCATION.Set(HnsState.Config.Dolphin);
        HnsState.Config.Mode = settings.IsRecompModeActive() ? HnsState.WiiCompiledMode : HnsState.DolphinMode;
        await services.GetRequiredService<IDesktopStartup>().StartAsync(desktop, options, cancel);
    }
}

public sealed class HnsLauncher(IServiceProvider services, Func<HnsLauncherPage> createPage) : WheelWizard.Launching.ILauncher
{
    private readonly HnsLauncherPage actions = createPage();
    private readonly ISettingsManager settings = services.GetRequiredService<ISettingsManager>();

    public string GameTitle => HnsState.IsWiiCompiled ? "WiiCompiled" : "HNS Plus";

    public Task<OperationResult> Launch() => actions.LaunchFromHomeAsync();

    public Task<OperationResult> Install() => actions.InstallFromHomeAsync();

    public Task<OperationResult> Update() => actions.InstallFromHomeAsync();

    public async Task<WheelWizardStatus> GetCurrentStatus()
    {
        actions.SyncSettings();
        var installed = HnsState.IsWiiCompiled ? HnsState.WiiCompiledExecutable is not null : File.Exists(HnsState.DolphinXml);
        if (!settings.GAME_LOCATION.IsValid() && (!HnsState.IsWiiCompiled || !installed))
            return WheelWizardStatus.ConfigNotFinished;
        if (!HnsState.IsWiiCompiled && !settings.DOLPHIN_LOCATION.IsValid())
            return WheelWizardStatus.NoDolphin;
        try
        {
            var iso = HnsState.Config.Iso;
            if (!HnsState.IsWiiCompiled)
            {
                if (File.Exists(iso))
                    HnsDisc.Read(services.GetRequiredService<WheelWizard.DiscImages.IDiscImageService>(), iso);
                if (!installed)
                    return WheelWizardStatus.NotInstalled;
                if (HnsState.PortableDolphin || (await HnsState.GameFeed()).Pulsar is not { } latest)
                    return WheelWizardStatus.Ready;
                return latest.ModVersion != HnsState.InstalledModVersion ? WheelWizardStatus.OutOfDate : WheelWizardStatus.Ready;
            }
            var release = await HnsState.GameFeed();
            if (File.Exists(iso) || installed)
            {
                var selected = File.Exists(iso)
                    ? HnsDisc.Read(services.GetRequiredService<WheelWizard.DiscImages.IDiscImageService>(), iso)
                    : HnsDisc.ForExecutable(HnsState.WiiCompiledExecutable!);
                if (installed && HnsDisc.ForExecutable(HnsState.WiiCompiledExecutable!) != selected)
                    return WheelWizardStatus.NotInstalled;
                release = selected.SelectWindows(release);
            }
            if (!installed || string.IsNullOrWhiteSpace(HnsState.InstalledModVersion))
                return WheelWizardStatus.NotInstalled;
            var needsUpdate = HnsState.IsGameUpdateAvailable(
                HnsState.InstalledModVersion,
                HnsState.Config.WiiCompiledVersion,
                HnsState.IsWiiCompiled,
                release
            );
            return needsUpdate ? WheelWizardStatus.OutOfDate : WheelWizardStatus.Ready;
        }
        catch (IOException)
        {
            return WheelWizardStatus.NotInstalled;
        }
        catch (HttpRequestException)
        {
            return installed ? WheelWizardStatus.NoServerButInstalled : WheelWizardStatus.NoServer;
        }
        catch (TaskCanceledException)
        {
            return installed ? WheelWizardStatus.NoServerButInstalled : WheelWizardStatus.NoServer;
        }
    }
}

public enum HnsLauncherPageMode
{
    Home,
    Settings,
}

public sealed class HnsLauncherPage : UserControl
{
    readonly IServiceProvider services;
    readonly ContentControl host = new();
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock settingsStatus = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBox iso = new(),
        dolphin = new(),
        buildDirectory = new();
    readonly ComboBox mode = new() { ItemsSource = new[] { "Dolphin", "WiiCompiled" }, Width = 180 };
    readonly StackPanel home = new() { Spacing = 12 };
    readonly ScrollViewer homeScroll = new();
    readonly StackPanel settings = new() { Spacing = 12 };
    readonly ScrollViewer settingsScroll = new();
    readonly List<Button> actions = [];
    bool busy;
    bool initialized;
    HnsRelease? release;

    public HnsLauncherPage(IServiceProvider sp, HnsLauncherPageMode pageMode = HnsLauncherPageMode.Home)
    {
        services = sp;
        home.Children.Add(
            new TextBlock
            {
                Text = "Home",
                FontSize = 24,
                FontWeight = FontWeight.Bold,
            }
        );
        home.Children.Add(
            new TextBlock
            {
                Text = "HNS Plus",
                FontSize = 30,
                FontWeight = FontWeight.Bold,
                Margin = new Thickness(0, 2, 0, 0),
            }
        );
        home.Children.Add(
            new TextBlock
            {
                Text = "Unofficial fork of CLF78’s HideNSeek",
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            }
        );
        home.Children.Add(new TextBlock { Text = "BOZO WFC • Private multiplayer", Opacity = .7 });
        home.Children.Add(
            new TextBlock
            {
                Text = "Dolphin is the primary play mode. WiiCompiled is available as an optional Windows build.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = .75,
            }
        );
        mode.SelectedItem = HnsState.Config.Mode;
        mode.SelectionChanged += (_, _) =>
        {
            if (!busy)
            {
                HnsState.Config.Mode = mode.SelectedItem?.ToString() ?? HnsState.DolphinMode;
                services.GetRequiredService<ISettingsManager>().ENABLE_RECOMP.Set(HnsState.IsWiiCompiled);
                Save();
            }
        };
        iso.Text = HnsState.Config.Iso;
        dolphin.Text = HnsState.Config.Dolphin;
        buildDirectory.Text = HnsState.Config.BuildDirectory;
        home.Children.Add(Button("Play HNS Plus", Play));
        home.Children.Add(Button("Download / update HNS Plus mod", UpdateMod));
        home.Children.Add(
            new TextBlock
            {
                Text = "Optional: WiiCompiled for Windows",
                FontSize = 16,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 8, 0, 0),
            }
        );
        home.Children.Add(Button("Build / use WiiCompiled", SelectWiiCompiled));
        home.Children.Add(Button("Check launcher and mod updates", Updates));
        home.Children.Add(Button("Download source", DownloadSource));
        home.Children.Add(Button("Open My Stuff", MyStuff));
        home.Children.Add(status);

        settings.Children.Add(
            new TextBlock
            {
                Text = "Settings",
                FontSize = 24,
                FontWeight = FontWeight.Bold,
            }
        );
        settings.Children.Add(
            new TextBlock
            {
                Text = "Play mode",
                FontSize = 18,
                FontWeight = FontWeight.SemiBold,
            }
        );
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(new TextBlock { Text = "Primary mode", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(mode);
        settings.Children.Add(row);
        settings.Children.Add(
            new TextBlock
            {
                Text =
                    "Dolphin is the recommended default. WiiCompiled is optional and compiles locally from your own supported game dump.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = .75,
            }
        );
        settings.Children.Add(
            new TextBlock
            {
                Text = "Game and Dolphin paths",
                FontSize = 18,
                FontWeight = FontWeight.SemiBold,
            }
        );
        Field(
            settings,
            "Mario Kart Wii game dump (PAL / US / Japan / Korea)",
            iso,
            () => Pick(iso, "Game dump", "*.iso", "*.wbfs", "*.rvz")
        );
        Field(settings, "Dolphin executable", dolphin, () => Pick(dolphin, "Dolphin.exe", "*.exe"));
        settings.Children.Add(
            new TextBlock
            {
                Text = "The launcher builds and manages the WiiCompiled executable from your ISO or WBFS.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = .75,
            }
        );
        settings.Children.Add(new TextBlock { Text = "WiiCompiled build directory" });
        var buildDirectoryRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        buildDirectoryRow.Children.Add(buildDirectory);
        var buildDirectoryBrowse = Button("Browse", PickBuildDirectory);
        Grid.SetColumn(buildDirectoryBrowse, 1);
        buildDirectoryRow.Children.Add(buildDirectoryBrowse);
        settings.Children.Add(buildDirectoryRow);
        settings.Children.Add(
            new TextBlock
            {
                Text =
                    @"Use a short path without spaces (default C:\HNSP). The extracted setup folder must remain at or below 54 characters.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = .75,
            }
        );
        settings.Children.Add(settingsStatus);
        settingsScroll.Content = settings;
        homeScroll.Content = home;
        host.Content = pageMode == HnsLauncherPageMode.Settings ? settingsScroll : homeScroll;
        Content = host;
        AttachedToVisualTree += async (_, _) =>
        {
            if (initialized)
                return;
            initialized = true;
            await Run(async () =>
            {
                release = await HnsState.Feed();
                SetStatus(release.News + "\nLauncher " + release.Version + " • Mod " + release.ModVersion);
            });
        };
    }

    Button Button(string label, Func<Task> run)
    {
        var b = new Button { Content = label, Margin = new Thickness(0, 4, 8, 4) };
        b.Click += async (_, _) => await Run(run);
        actions.Add(b);
        return b;
    }

    void Field(StackPanel page, string label, TextBox box, Func<Task> pick)
    {
        page.Children.Add(new TextBlock { Text = label });
        var r = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        r.Children.Add(box);
        var b = Button("Browse", pick);
        Grid.SetColumn(b, 1);
        r.Children.Add(b);
        page.Children.Add(r);
    }

    void SetStatus(string message)
    {
        status.Text = message;
        settingsStatus.Text = message;
    }

    async Task Run(Func<Task> work)
    {
        if (busy)
            return;
        busy = true;
        var navigation = services.GetRequiredService<INavigationService>();
        var window = TopLevel.GetTopLevel(this) as Layout;
        navigation.IsLocked = true;
        window?.SetCloseBlocked(true);
        foreach (var b in actions)
            b.IsEnabled = false;
        mode.IsEnabled = false;
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            SetStatus("Canceled.");
        }
        catch (Exception e)
        {
            SetStatus(e.Message);
        }
        finally
        {
            busy = false;
            navigation.IsLocked = false;
            window?.SetCloseBlocked(false);
            foreach (var b in actions)
                b.IsEnabled = true;
            mode.IsEnabled = true;
        }
    }

    async Task Pick(TextBox box, string title, params string[] ext)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new IOException("File picker is unavailable.");
        var fs = await storage.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(title) { Patterns = ext }],
            }
        );
        if (fs.Count > 0)
            box.Text = fs[0].TryGetLocalPath();
        Save();
    }

    async Task PickBuildDirectory()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new IOException("Folder picker is unavailable.");
        var folders = await storage.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Choose a short WiiCompiled build directory", AllowMultiple = false }
        );
        if (folders.Count > 0)
            buildDirectory.Text = folders[0].TryGetLocalPath();
        Save();
    }

    void Save()
    {
        HnsState.Config.Iso = iso.Text?.Trim() ?? "";
        HnsState.Config.Dolphin = dolphin.Text?.Trim() ?? "";
        HnsState.Config.BuildDirectory = buildDirectory.Text?.Trim() ?? HnsState.DefaultBuildDirectory;
        HnsState.Config.Mode = mode.SelectedItem?.ToString() ?? HnsState.DolphinMode;
        HnsState.Save();
        if (File.Exists(HnsState.Config.Iso))
            services.GetRequiredService<ISettingsManager>().GAME_LOCATION.Set(HnsState.Config.Iso);
    }

    public void SyncSettings()
    {
        var settings = services.GetRequiredService<ISettingsManager>();
        var gamePath = settings.Get<string>(settings.GAME_LOCATION);
        var dolphinPath = settings.Get<string>(settings.DOLPHIN_LOCATION);
        if (!string.IsNullOrWhiteSpace(gamePath))
            iso.Text = gamePath;
        if (!string.IsNullOrWhiteSpace(dolphinPath))
            dolphin.Text = dolphinPath;
        HnsState.Config.Mode = settings.IsRecompModeActive() ? HnsState.WiiCompiledMode : HnsState.DolphinMode;
        mode.SelectedItem = HnsState.Config.Mode;
        HnsState.Config.Iso = iso.Text ?? "";
        HnsState.Config.Dolphin = dolphin.Text ?? "";
    }

    public Task<OperationResult> LaunchFromHomeAsync() => RunFromHomeAsync(Play);

    public Task<OperationResult> InstallFromHomeAsync() => RunFromHomeAsync(() => HnsState.IsWiiCompiled ? Install() : UpdateMod());

    async Task<OperationResult> RunFromHomeAsync(Func<Task> operation)
    {
        SyncSettings();
        try
        {
            await operation();
            return Ok();
        }
        catch (OperationCanceledException)
        {
            return Ok();
        }
        catch (Exception exception)
        {
            return Fail(exception);
        }
    }

    async Task DownloadAsset(Asset asset, string path, string title, IReadOnlyList<string>? earlier = null)
    {
        using var cancellation = new CancellationTokenSource();
        var window = new ProgressWindow(title).SetGoal(title).SetIndeterminate();
        window.SetCancellationTokenSource(cancellation);
        window.Show();
        var progress = new Progress<HnsDownloadProgress>(update =>
        {
            if (update.TotalBytes is > 0)
            {
                var totalMb = update.TotalBytes.Value / (1024d * 1024d);
                var receivedMb = update.BytesReceived / (1024d * 1024d);
                window.SetIndeterminate(false);
                window.SetGoal(title, totalMb);
                window.UpdateProgress((int)Math.Clamp(update.BytesReceived * 100d / update.TotalBytes.Value, 0, 100));
                window.SetExtraText($"Downloaded {receivedMb:F1} of {totalMb:F1} MB");
            }
            else
            {
                window.SetIndeterminate();
                window.SetExtraText($"Downloaded {update.BytesReceived / (1024d * 1024d):F1} MB; total size is unknown.");
            }
        });
        try
        {
            await DownloadAsset(asset, path, progress, cancellation.Token, earlier);
        }
        finally
        {
            window.SetCancellationTokenSource(null);
            window.Close();
        }
    }

    static Task DownloadAsset(
        Asset asset,
        string path,
        IProgress<HnsDownloadProgress> progress,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? earlier = null
    ) => HnsState.Download(asset, path, progress, cancellationToken, earlier);

    // The mod's last ZIP stays, as nearly all of the next one is in it. Older launchers left some too.
    static string LastMod => Path.Combine(HnsState.Data, "LastMod.zip");

    static IReadOnlyList<string> EarlierMods() =>
        [LastMod, .. Directory.EnumerateFiles(HnsState.Data, "HNS-Plus-2*.zip").OrderDescending().Take(3)];

    static void KeepMod(string zip)
    {
        try
        {
            File.Move(zip, LastMod, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next update downloads all of it.
        }
    }

    // Each mode has its own files and save, so only a game of the same one is in the way.
    void Idle(string? mode = null)
    {
        mode ??= HnsState.Config.Mode;
        if (HnsState.Running(mode))
            throw new IOException($"HNS Plus is still open in {mode}. Close it first, its files and Miis are in use.");
    }

    async Task Home()
    {
        var nav = services.GetRequiredService<INavigationService>();
        if (nav.CurrentPage is INavigationGuard { HasUnsavedWork: true } g && !await g.ConfirmLeaveAsync())
            return;
        host.Content = homeScroll;
    }

    async Task Settings()
    {
        Save();
        var nav = services.GetRequiredService<INavigationService>();
        if (nav.CurrentPage is INavigationGuard { HasUnsavedWork: true } guard && !await guard.ConfirmLeaveAsync())
            return;
        host.Content = settingsScroll;
    }

    async Task Miis(bool create)
    {
        Save();
        Idle();
        if (!File.Exists(HnsState.Config.Iso))
            throw new IOException("Choose your game dump in Settings first. The Mii preview uses its face library.");
        if (HnsState.IsWiiCompiled && HnsState.WiiCompiledExecutable is null)
            throw new IOException("Build WiiCompiled from your game dump before opening its Mii database.");
        var repository = services.GetRequiredService<IMiiRepositoryService>();
        if (!repository.Exists())
        {
            var r = repository.ForceCreateDatabase();
            if (r.IsFailure)
                throw new IOException(r.Error.Message);
        }
        BackupMiis();
        var navigation = services.GetRequiredService<INavigationService>();
        if (create)
            navigation.NavigateTo<MiiEditorPage>(new MiiEditorRequest(null));
        else
            navigation.NavigateTo<MiiListPage>();
        await Task.CompletedTask;
    }

    void BackupMiis()
    {
        var nandFolder = services.GetRequiredService<IGameNandLocator>().Current.FolderPath;
        var file = Path.Combine(nandFolder, "shared2/menu/FaceLib/RFL_DB.dat");
        if (File.Exists(file))
            File.Copy(file, file + "." + DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".bak");
    }

    async Task SelectWiiCompiled()
    {
        Save();
        HnsState.Config.Mode = HnsState.WiiCompiledMode;
        mode.SelectedItem = HnsState.WiiCompiledMode;
        services.GetRequiredService<ISettingsManager>().ENABLE_RECOMP.Set(true);
        Save();
        if (HnsState.WiiCompiledExecutable is not null)
        {
            SetStatus("The launcher-built WiiCompiled game is ready. Press Play HNS Plus to launch it.");
            return;
        }
        await Install();
    }

    Action<Process>? liveWatch;
    string skinStatus = "";

    HnsDisc SelectedDisc() => HnsDisc.Read(services.GetRequiredService<WheelWizard.DiscImages.IDiscImageService>(), HnsState.Config.Iso);

    async Task PreparePatches(string root, string xml, string nand, HnsDisc disc)
    {
        SetStatus("Preparing Wheel Wizard patches...");
        var reload = await services.GetRequiredService<WheelWizard.Mods.IModManager>().ReloadAsync();
        if (reload.IsFailure)
            throw new IOException(reload.Error.Message);
        var patches = ActivatorUtilities.CreateInstance<HnsPatches>(services);
        await patches.Prepare(root, xml, HnsState.Config.Iso, HnsPatches.Manual);
        var load = services.GetRequiredService<IDolphinPaths>().ConfiguredLoadFolderPath;
        var skins = ActivatorUtilities.CreateInstance<SharedSkins>(services);
        skins.Disc = disc;
        skinStatus = "";
        liveWatch = null;
        bool synced = false;
        SharedSkins.ClearLive(root, xml);
        var protocol = Path.Combine(root, "live-skins-v1");
        bool inGame = File.Exists(protocol) && File.ReadAllText(protocol).Trim() == "vote-v4";
        if (inGame || (File.Exists(SharedSkins.Enabled + disc.Suffix) && File.Exists(protocol)))
        {
            var iso = HnsState.Config.Iso;
            var enabled = SharedSkins.Enabled + disc.Suffix;
            var cache = Path.Combine(HnsState.Data, "BozoSkinCache", HnsState.Config.Mode + disc.Suffix);
            await Task.Run(() =>
            {
                skins.Mount(root, xml, iso, SharedSkins.Installed, []);
                skins.PrepareLive(root, xml);
            });
            liveWatch = game => skins.Watch(game, root, iso, nand, enabled, cache, inGame);
            synced = true;
            skinStatus = inGame
                ? " Skin sharing defaults to On. BOZO WFC receives your profile ID and selected custom model. Change in Settings > Online."
                : " Live skin sync is waiting for BOZO WFC. Keep the launcher open.";
        }
        else if (File.Exists(SharedSkins.Enabled + disc.Suffix))
        {
            SetStatus("Syncing BOZO WFC skins...");
            try
            {
                using var client = SharedSkins.Connect();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                await Task.Run(async () =>
                {
                    await SharedSkins.Pair(client, nand, SharedSkins.Device + disc.Suffix, timeout.Token, disc: disc);
                    if (!File.Exists(SharedSkins.Enabled + disc.Suffix))
                        throw new OperationCanceledException();
                    var remote = await skins.Sync(
                        client,
                        root,
                        HnsState.Config.Iso,
                        Path.Combine(HnsState.Data, "BozoSkinCache", HnsState.Config.Mode + disc.Suffix),
                        SharedSkins.LocalCodes(nand, disc: disc),
                        timeout.Token
                    );
                    skins.Mount(root, xml, HnsState.Config.Iso, SharedSkins.Installed, remote);
                });
                synced = true;
                skinStatus = " BOZO WFC skins synced for " + client.DefaultRequestHeaders.GetValues("X-Bozo-Profile").Single() + ".";
            }
            catch (Exception ex)
            {
                skinStatus = " Skin sync skipped. " + ex.Message;
            }
        }
        if (!synced)
            await Task.Run(() => skins.Mount(root, xml, HnsState.Config.Iso, SharedSkins.Installed));
        skinStatus += patches.AudioNotice;
        HnsTrophyTheme.Mount(root, xml, HnsTrophyTheme.Candidates(HnsState.Config.Iso, HnsState.Config.Dolphin, load));
    }

    // Mods of the Patches page and the manual folder. All else is the game's work.
    async Task PreparePulsar(string root, string xml, HnsDisc disc)
    {
        SetStatus("Preparing Wheel Wizard patches...");
        var reload = await services.GetRequiredService<WheelWizard.Mods.IModManager>().ReloadAsync();
        if (reload.IsFailure)
            throw new IOException(reload.Error.Message);
        var patches = ActivatorUtilities.CreateInstance<HnsPatches>(services);
        await patches.Prepare(root, xml, HnsState.Config.Iso, HnsPatches.Manual);
        var skins = ActivatorUtilities.CreateInstance<SharedSkins>(services);
        skins.Disc = disc;
        await Task.Run(() => skins.Mount(root, xml, HnsState.Config.Iso, SharedSkins.Installed));
        skinStatus = " The game shares skins itself, see Settings > Online." + patches.AudioNotice;
        liveWatch = null;
    }

    async Task Play()
    {
        Idle();
        Save();
        if (HnsState.IsWiiCompiled)
        {
            string? executable = HnsState.WiiCompiledExecutable;
            if (executable is null)
            {
                await Install();
                executable = HnsState.WiiCompiledExecutable;
            }
            if (executable is null)
                throw new IOException("The launcher finished without producing HNS-Plus.exe.");
            var disc = HnsDisc.ForExecutable(executable);
            if (File.Exists(HnsState.Config.Iso) && SelectedDisc() != disc)
                throw new IOException($"Installed WiiCompiled uses {disc.Id}. Build WiiCompiled for the selected disc first.");
            bool pulsar = HnsPulsar.IsPulsarBuild(executable);
            string root = HnsPulsar.WindowsHns(executable),
                xml = pulsar ? HnsPulsar.WindowsXml(executable) : Path.Combine(root, "hns.xml");
            disc.CheckXml(xml);
            var recompData = services.GetRequiredService<IRecompDolphinDataService>();
            bool disabledDolphinNandSharing = recompData.IsSharingEnabled;
            var nandResult = recompData.ApplyPathsToRecompConfig(forcePrivateNand: true);
            if (nandResult.IsFailure)
                throw new IOException(nandResult.Error.Message);
            // Apply the path choice first. The game may use a private copy or a custom
            // NAND instead of the portable default, even with Dolphin sharing disabled.
            string nand = SharedSkins.RuntimeNand(executable);
            if (pulsar)
                await PreparePulsar(root, xml, disc);
            else
                await PreparePatches(root, xml, nand, disc);
            if (disabledDolphinNandSharing)
                SetStatus(
                    "For HNS online play, live Dolphin NAND sharing was disabled. Dolphin data is untouched; WiiCompiled will use its private NAND or copy."
                );
            var process = Process.Start(
                new ProcessStartInfo(executable) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(executable) }
            );
            if (process != null)
            {
                HnsState.Games.Add(process, HnsState.WiiCompiledMode);
                liveWatch?.Invoke(process);
            }
        }
        else
        {
            if (!File.Exists(HnsState.Config.Dolphin) || !File.Exists(HnsState.Config.Iso))
                throw new IOException("Select Dolphin and your game dump first.");
            if (!HnsPulsar.Complete(HnsState.ModRoot))
                throw new IOException("Download the HNS Plus mod first.");
            var disc = SelectedDisc();
            disc.CheckXml(HnsState.DolphinXml);
            var dolphinPaths = services.GetRequiredService<IDolphinPaths>();
            var userFolderPath = string.IsNullOrWhiteSpace(dolphinPaths.UserFolderPath)
                ? HnsState.DolphinUser
                : dolphinPaths.UserFolderPath;
            if (
                Environment.GetEnvironmentVariable("HNS_PLUS_TEST_PROFILE") != null
                && Environment.GetEnvironmentVariable("HNS_PLUS_TEST_USER") is { Length: > 0 } testUser
                && Directory.Exists(testUser)
            )
                userFolderPath = testUser;
            Directory.CreateDirectory(userFolderPath);
            await PreparePulsar(HnsPulsar.Hns(HnsState.ModRoot), HnsState.DolphinXml, disc);
            string file = Path.Combine(HnsState.Data, "HNS-Plus.json");
            File.WriteAllText(file, JsonSerializer.Serialize(HnsPulsar.Descriptor(HnsState.Config.Iso, HnsState.ModRoot)));
            var p = new ProcessStartInfo(HnsState.Config.Dolphin) { UseShellExecute = false };
            foreach (var a in new[] { "-u", userFolderPath, "-C", "Dolphin.Core.EnableCheats=False", "-e", file })
                p.ArgumentList.Add(a);
            var process = Process.Start(p);
            if (process != null)
            {
                HnsState.Games.Add(process, HnsState.DolphinMode);
                liveWatch?.Invoke(process);
            }
        }
        SetStatus("HNS Plus started." + skinStatus);
        await Task.CompletedTask;
    }

    async Task UpdateMod()
    {
        Save();
        Idle();
        if (HnsState.IsWiiCompiled)
        {
            await Install();
            return;
        }
        if (HnsState.PortableDolphin)
        {
            SetStatus("Portable HNS Plus is ready. Extract a newer portable ZIP into a separate folder to update.");
            return;
        }
        var disc = SelectedDisc();
        release = await HnsState.GameFeed();
        var pulsar = release.Pulsar ?? throw new IOException("The Pulsar version of HNS Plus has not been released yet.");
        string temp = Path.Combine(HnsState.Data, "stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            SetStatus("Downloading HNS Plus from GitHub Releases...");
            string zip = Path.Combine(temp, "mod.zip");
            await DownloadAsset(pulsar.Mod, zip, "Downloading HNS Plus mod", EarlierMods());
            string unpack = Path.Combine(temp, "mod");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, unpack));
            if (HnsPulsar.Complete(unpack))
                disc.CheckXml(HnsPulsar.Xml(unpack));
            await Task.Run(() => HnsPulsar.Install(unpack, HnsState.ModRoot));
            KeepMod(zip);
            HnsState.Config.ModVersion = pulsar.ModVersion;
            HnsState.Save();
            SetStatus("HNS Plus " + pulsar.ModVersion + " installed. Everyone in a room needs this version.");
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    async Task Install()
    {
        Save();
        Idle(HnsState.WiiCompiledMode);
        if (!File.Exists(HnsState.Config.Iso))
            throw new IOException("Choose your ISO or WBFS first.");
        if (Path.GetExtension(HnsState.Config.Iso).ToLowerInvariant() is not (".iso" or ".wbfs"))
            throw new IOException("WiiCompiled requires an ISO or WBFS game dump.");
        string selectedIso = HnsState.Config.Iso;
        var disc = SelectedDisc();
        string buildRoot = HnsState.ValidateBuildDirectory(buildDirectory.Text ?? HnsState.DefaultBuildDirectory);
        string? previous = HnsState.PreviousWiiCompiledExecutableForDataPreservation();
        HnsState.Config.BuildDirectory = buildRoot;
        buildDirectory.Text = buildRoot;
        HnsState.Save();

        using var cancellation = new CancellationTokenSource();
        var window = new ProgressWindow("Installing WiiCompiled") { ShowElapsedTime = true }
            .SetGoal("Checking for WiiCompiled updates")
            .SetExtraText("Preparing the local WiiCompiled build. Keep the launcher open; use Cancel to stop safely.")
            .SetCancellationTokenSource(cancellation);
        window.Show();
        var ownerWindow = TopLevel.GetTopLevel(this) as Layout;
        var closeBlocked = false;
        double overallProgress = 0;
        void Report(string goal, string description, double percent)
        {
            overallProgress = Math.Max(overallProgress, Math.Clamp(percent, 0, 100));
            window.SetIndeterminate(false);
            window.SetGoal(goal);
            window.SetExtraText(description + " Keep the launcher open; use Cancel to stop safely.");
            window.UpdateProgress(overallProgress);
        }

        IProgress<HnsDownloadProgress> DownloadProgress(string title, double start, double end) =>
            new Progress<HnsDownloadProgress>(update =>
            {
                if (update.TotalBytes is > 0)
                {
                    double totalMb = update.TotalBytes.Value / (1024d * 1024d);
                    double receivedMb = update.BytesReceived / (1024d * 1024d);
                    double fraction = Math.Clamp(update.BytesReceived / (double)update.TotalBytes.Value, 0, 1);
                    Report(title, $"Downloaded {receivedMb:F1} of {totalMb:F1} MB.", start + (end - start) * fraction);
                }
                else
                {
                    window.SetIndeterminate();
                    window.SetGoal(title);
                    window.SetExtraText(
                        $"Downloaded {update.BytesReceived / (1024d * 1024d):F1} MB; total size is unknown. Keep the launcher open; use Cancel to stop safely."
                    );
                }
            });

        try
        {
            ownerWindow?.SetCloseBlocked(true);
            closeBlocked = ownerWindow is not null;
            cancellation.Token.ThrowIfCancellationRequested();
            release = disc.SelectWindows(await HnsState.GameFeed(cancellation.Token));
            if (release.Setup == null || string.IsNullOrWhiteSpace(release.Setup.Sha256) || release.WiiCompiledVersion <= 0)
                throw new IOException($"WiiCompiled is not available for {disc.Id} yet.");
            string currentBuildIdentity = $"{release.WiiCompiledVersion}:{release.Setup.Sha256}";
            string? incompleteBuild = HnsState.FindIncompleteWiiCompiledBuild(buildRoot, currentBuildIdentity);
            string dir =
                incompleteBuild
                ?? Path.Combine(buildRoot, "Build-" + DateTime.Now.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N")[..8]);
            bool hasBuildCache = incompleteBuild is not null;
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new IOException($"Cannot create the WiiCompiled build directory '{dir}'. Choose a writable location.", e);
            }

            string buildMarker = Path.Combine(dir, "HNS-Plus", HnsState.SetupMarker);
            string modZip = Path.Combine(HnsState.Data, "HNS-Plus-" + release.ModVersion + disc.Suffix + ".zip");
            if (File.Exists(modZip))
            {
                await using var modStream = File.OpenRead(modZip);
                string actualHash = Convert.ToHexString(await SHA256.HashDataAsync(modStream, cancellation.Token));
                if (!actualHash.Equals(release.Mod.Sha256, StringComparison.OrdinalIgnoreCase))
                    File.Delete(modZip);
            }
            if (!File.Exists(modZip))
                await DownloadAsset(
                    release.Mod,
                    modZip,
                    DownloadProgress("Downloading HNS Plus build source", 5, 12),
                    cancellation.Token,
                    EarlierMods()
                );

            bool reusedTools = false;
            async Task StageSetup()
            {
                var token = cancellation.Token;
                Report("Checking WiiCompiled tools", "Checking the local tool files against this release.", 12);
                string? tree =
                    release.ToolsTreeSha256
                    ?? (HnsToolCache.Setup9.Equals(release.Setup.Sha256, StringComparison.OrdinalIgnoreCase) ? HnsToolCache.Tree9 : null);
                reusedTools = await Task.Run(() => HnsToolCache.TryExisting(buildRoot, previous, dir, tree, token), token);
                Asset bundle = release.Setup;
                if (reusedTools && release.SetupCore != null && !await HnsToolCache.HasFullArchive(buildRoot, release.Setup, token))
                    bundle = release.SetupCore;
                string title = reusedTools && bundle != release.Setup ? "Downloading build changes" : "Downloading WiiCompiled setup";
                Report(
                    "Checking setup cache",
                    reusedTools ? "Reusing verified compiler tools." : "Looking for a verified setup archive.",
                    18
                );
                string archive = await HnsToolCache.Archive(
                    buildRoot,
                    bundle,
                    path => DownloadAsset(bundle, path, DownloadProgress(title, 18, 25), token, HnsToolCache.Archives(buildRoot)),
                    token
                );
                string goal = reusedTools ? "Preparing build files" : "Extracting compiler tools";
                Report(
                    goal,
                    reusedTools ? "Using local tools. Extracting the remaining inputs." : "Preparing the verified tool bundle.",
                    25
                );
                var progress = new Progress<HnsArchiveExtractionProgress>(update =>
                    Report(
                        goal,
                        $"Extracted {update.BytesExtracted / 1048576d:F0} of {update.TotalBytes / 1048576d:F0} MiB.",
                        25 + 10 * update.Percentage / 100
                    )
                );
                try
                {
                    await Task.Run(() => HnsArchiveExtractor.ExtractAsync(archive, dir, progress, token, reusedTools), token);
                }
                catch (UnauthorizedAccessException e)
                {
                    throw new IOException($"Cannot extract WiiCompiled tools to '{dir}'. Choose a writable build directory.", e);
                }
            }

            if (hasBuildCache)
                Report("Resuming WiiCompiled build", "Reusing the existing local Ninja build cache from the interrupted build.", 35);
            else
                await StageSetup();

            disc.CheckSetup(Path.Combine(dir, "HNS-Plus"));
            string stage = dir;
            async Task<string> Build(string directory, bool reuseTranslation = false)
            {
                disc.CheckSetup(Path.Combine(directory, "HNS-Plus"));
                string installer = Path.Combine(directory, "HNS-Plus", reuseTranslation ? "Install.cached.ps1" : "Install.ps1");
                if (!File.Exists(installer))
                    throw new IOException("Invalid HNS Plus setup.");
                string compileLog = Path.Combine(Path.GetDirectoryName(installer)!, "compile.log");
                if (File.Exists(compileLog))
                    File.Move(compileLog, compileLog + ".previous", overwrite: true);
                await RunBuildProcess(
                    installer,
                    selectedIso,
                    modZip,
                    compileLog,
                    directory,
                    cancellation.Token,
                    Report,
                    value => window.SetProgressStalled(value)
                );
                string result = Path.Combine(directory, "HNS-Plus/build-win/HNS-Plus.exe");
                if (!File.Exists(result))
                    throw new IOException("Build finished without HNS-Plus.exe. See logs in " + directory);
                HnsPulsar.PointToFiles(Path.GetDirectoryName(result)!);
                disc.CheckXml(
                    HnsPulsar.IsPulsarBuild(result)
                        ? HnsPulsar.WindowsXml(result)
                        : Path.Combine(directory, "HNS-Plus/build-win/hns/hns.xml")
                );
                return result;
            }

            HnsIncrementalBuild? update = null;
            if (!hasBuildCache)
            {
                try
                {
                    string? live = HnsIncrementalBuild.Candidate(
                        buildRoot,
                        previous != null && HnsDisc.ForExecutable(previous) == disc ? previous : null,
                        HnsState.Config.WiiCompiledVersion,
                        release.WiiCompiledVersion
                    );
                    if (live != null)
                    {
                        Report("Preparing incremental update", "Checking the compiler and reusing unchanged Ninja objects.", 35);
                        update = await Task.Run(
                            () => HnsIncrementalBuild.Prepare(live, stage, cancellation.Token, release.Setup.Sha256, reusedTools)
                        );
                        Idle(HnsState.WiiCompiledMode);
                        update?.Activate();
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or AggregateException)
                {
                    update?.Dispose();
                    update = null;
                    cancellation.Token.ThrowIfCancellationRequested();
                    Idle(HnsState.WiiCompiledMode);
                    Report("Preparing clean build", "The old cache cannot be reused. Preparing fresh inputs.", 35);
                    HnsIncrementalBuild.Quarantine(stage);
                    await StageSetup();
                }
            }

            using var transaction = update;
            string exe;
            try
            {
                if (!hasBuildCache && update == null)
                    File.WriteAllText(buildMarker, currentBuildIdentity);
                if (update?.ReusesTranslation == true)
                    Report("Reusing base translation", "Verified the base game. Translating only the updated mod.", 35);
                exe = await Build(update?.DirectoryPath ?? stage, update?.ReusesTranslation == true);
            }
            catch (IOException) when (update != null && !cancellation.IsCancellationRequested)
            {
                update.Dispose();
                Report("Retrying clean build", "Incremental compilation failed. The previous installation was restored.", 35);
                HnsIncrementalBuild.Quarantine(stage);
                await StageSetup();
                File.WriteAllText(buildMarker, currentBuildIdentity);
                exe = await Build(stage);
                update = null;
            }
            cancellation.Token.ThrowIfCancellationRequested();
            if (update != null)
            {
                File.WriteAllText(Path.Combine(update.DirectoryPath, "HNS-Plus", HnsState.SetupMarker), currentBuildIdentity);
                update.Commit();
            }
            else if (previous is not null)
                HnsPulsar.KeepPlayerFiles(Path.GetDirectoryName(previous)!, Path.GetDirectoryName(exe)!);
            HnsState.Config.ManagedExecutable = exe;
            HnsState.Config.Mode = HnsState.WiiCompiledMode;
            HnsState.Config.WiiCompiledModVersion = release.ModVersion;
            HnsState.Config.WiiCompiledVersion = release.WiiCompiledVersion;
            mode.SelectedItem = HnsState.WiiCompiledMode;
            services.GetRequiredService<ISettingsManager>().ENABLE_RECOMP.Set(true);
            Save();
            Report("WiiCompiled installed", "Your existing UserData, NAND, saves and My Stuff were preserved.", 100);
            KeepMod(modZip);
            HnsToolCache.Prune(buildRoot);
            SetStatus("WiiCompiled is installed. Your existing UserData, NAND, saves and My Stuff were preserved. Press Play HNS Plus.");
        }
        finally
        {
            window.SetCancellationTokenSource(null);
            window.Close();
            if (closeBlocked)
                ownerWindow!.SetCloseBlocked(false);
        }
    }

    async Task RunBuildProcess(
        string installer,
        string disc,
        string modZip,
        string compileLog,
        string buildRoot,
        CancellationToken cancellationToken,
        Action<string, string, double> report,
        Action<bool> setProgressStalled
    )
    {
        var info = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(installer)!,
        };
        foreach (
            var argument in new[]
            {
                "-NoProfile",
                "-STA",
                "-ExecutionPolicy",
                "Bypass",
                "-File",
                installer,
                "-Disc",
                disc,
                "-Mod",
                modZip,
                "-NoShortcut",
            }
        )
            info.ArgumentList.Add(argument);

        report("Preparing game data", "Validating the selected dump and preparing the local build.", 35);
        using var process = new Process { StartInfo = info };
        var outputLock = new object();
        var standardOutput = new StringBuilder();
        var standardError = new StringBuilder();
        var standardOutputClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var standardErrorClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.OutputDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is null)
            {
                standardOutputClosed.TrySetResult();
                return;
            }
            lock (outputLock)
                standardOutput.AppendLine(eventArgs.Data);
        };
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is null)
            {
                standardErrorClosed.TrySetResult();
                return;
            }
            lock (outputLock)
                standardError.AppendLine(eventArgs.Data);
        };
        if (!process.Start())
            throw new IOException("Could not start the WiiCompiled compiler.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        string? activeStage = null;
        string logDirectory = Path.GetDirectoryName(compileLog)!;
        string installerLog = Path.Combine(buildRoot, "installer.log");
        int? exitCode = null;
        string finalError = "";
        bool outputCaptureTimedOut = false;
        try
        {
            while (!process.HasExited)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (GetBuildStage(logDirectory) is { } stage && stage.Id != activeStage)
                {
                    activeStage = stage.Id;
                    double stageProgress = stage.Id switch
                    {
                        "base-translation" => 0.08,
                        "manifest" => 0.34,
                        "hns-translation" => 0.38,
                        "shards" => 0.48,
                        "configure" => 0.52,
                        "compile" => 0.58,
                        _ => 0,
                    };
                    report(stage.Goal, stage.Description, 35 + 64 * stageProgress);
                    setProgressStalled(stage.Id == "compile");
                }
                if (HnsBuildProgressReader.ReadLatest(compileLog) is { } progress)
                {
                    double buildProgress = 0.58 + (0.97 - 0.58) * progress.Completed / progress.Total;
                    setProgressStalled(progress.Completed == 0);
                    report(
                        $"Compiling WiiCompiled ({progress.Completed}/{progress.Total})",
                        progress.Completed == 0
                            ? "Waiting for Ninja to complete its first build step; ETA is unavailable until progress is measured."
                            : "Build steps reported by Ninja; estimated time updates from measured progress.",
                        35 + 64 * buildProgress
                    );
                }
                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            }
            await process.WaitForExitAsync();
            exitCode = process.ExitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await StopProcessTree(process);
            throw;
        }
        catch
        {
            await StopProcessTree(process);
            throw;
        }
        finally
        {
            var outputReaders = Task.WhenAll(standardOutputClosed.Task, standardErrorClosed.Task);
            if (await Task.WhenAny(outputReaders, Task.Delay(TimeSpan.FromSeconds(2))) != outputReaders)
            {
                outputCaptureTimedOut = true;
                if (!standardOutputClosed.Task.IsCompleted)
                {
                    try
                    {
                        process.CancelOutputRead();
                    }
                    catch (InvalidOperationException) { }
                }
                if (!standardErrorClosed.Task.IsCompleted)
                {
                    try
                    {
                        process.CancelErrorRead();
                    }
                    catch (InvalidOperationException) { }
                }
            }

            string output;
            string error;
            lock (outputLock)
            {
                output = standardOutput.ToString();
                error = standardError.ToString();
            }
            if (process.HasExited)
                exitCode ??= process.ExitCode;
            File.WriteAllText(
                installerLog,
                $"PowerShell exit code: {exitCode?.ToString() ?? "unknown"}{Environment.NewLine}"
                    + (
                        outputCaptureTimedOut
                            ? "Process output streams did not close within 2 seconds; partial output follows." + Environment.NewLine
                            : ""
                    )
                    + output
                    + Environment.NewLine
                    + error
            );
            finalError = error;
        }

        if (exitCode != 0)
        {
            string detail = ReadFailureDetail(finalError, compileLog);
            throw new IOException(
                $"WiiCompiled build failed with exit code {exitCode}. See {compileLog} and {installerLog}."
                    + (detail.Length == 0 ? "" : Environment.NewLine + detail)
            );
        }
    }

    static string ReadFailureDetail(string standardError, string compileLog)
    {
        string detail = standardError.Trim();
        if (detail.Length == 0 && File.Exists(compileLog))
            detail = File.ReadAllText(compileLog).TrimEnd();
        return detail.Length > 2000 ? detail[^2000..] : detail;
    }

    static (string Id, string Goal, string Description)? GetBuildStage(string directory)
    {
        if (File.Exists(Path.Combine(directory, "compile.log")))
            return ("compile", "Compiling WiiCompiled", "The ETA follows Ninja's measured completed-step count.");
        if (File.Exists(Path.Combine(directory, "configure.log")))
            return ("configure", "Configuring the Windows build", "CMake is generating the native Ninja build.");
        if (File.Exists(Path.Combine(directory, "shards.log")))
            return ("shards", "Generating translated code", "Generating the C++ shards for HNS Plus.");
        if (File.Exists(Path.Combine(directory, "hns.log")))
            return ("hns-translation", "Translating HNS Plus", "Applying HNS Plus code and resource translations.");
        if (File.Exists(Path.Combine(directory, "manifest.log")))
            return ("manifest", "Preparing the base translation manifest", "Generating WiiCompiled metadata for the game build.");
        if (File.Exists(Path.Combine(directory, "base.log")))
            return ("base-translation", "Translating the base game", "Translating the game data for WiiCompiled.");
        return null;
    }

    static async Task StopProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) when (process.HasExited) { }
        await process.WaitForExitAsync();
    }

    async Task Updates()
    {
        Save();
        release = await HnsState.Feed();
        var disc =
            File.Exists(HnsState.Config.Iso) ? SelectedDisc()
            : HnsState.IsWiiCompiled && HnsState.WiiCompiledExecutable is { } installedExe ? HnsDisc.ForExecutable(installedExe)
            : HnsDisc.Pal;
        var available =
            !HnsState.IsWiiCompiled ? release.Pulsar
            : HnsDisc.Windows(release) is { } windows ? windows
            : disc == HnsDisc.Pal ? release
            : release.Regions?.GetValueOrDefault(disc.Id);
        SetStatus(
            release.News
                + $"\nLatest mod for {disc.Id} "
                + (available?.ModVersion ?? "not yet available")
                + "; installed "
                + (HnsState.InstalledModVersion.Length == 0 ? "not recorded" : HnsState.InstalledModVersion)
                + "."
        );
        var current = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
        if (Version.TryParse(release.Version, out var latest) && latest > current)
        {
            string path = Path.Combine(HnsState.Data, "HNS-Plus-Launcher-" + release.Version + ".zip");
            await DownloadAsset(release.Launcher, path, "Downloading HNS Plus Launcher update");
            string staged = Path.Combine(HnsState.Data, "Launcher-" + release.Version);
            ZipFile.ExtractToDirectory(path, staged, true);
            string exe = Path.Combine(staged, "HNS-Plus-Launcher.exe");
            if (!File.Exists(exe))
                throw new IOException("Launcher update missing its executable.");
            SetStatus(status.Text + "\nUpdate downloaded to " + staged + ". Close this launcher and open the new executable.");
            Process.Start(new ProcessStartInfo("explorer.exe", staged) { UseShellExecute = true });
        }
    }

    async Task DownloadSource()
    {
        release = await HnsState.Feed();
        if (string.IsNullOrWhiteSpace(release.Source.Url))
            throw new IOException("The HNS Plus source package is not available in the update feed.");
        string path = Path.Combine(HnsState.Data, "HNS-Plus-Launcher-Source-" + release.Version + ".zip");
        await DownloadAsset(release.Source, path, "Downloading HNS Plus launcher source");
        SetStatus("HNS Plus launcher source downloaded to " + path);
        Process.Start(new ProcessStartInfo("explorer.exe", HnsState.Data) { UseShellExecute = true });
    }

    async Task MyStuff()
    {
        Save();
        string dir =
            HnsState.Config.Mode == HnsState.DolphinMode ? HnsState.DolphinMyStuff
            : HnsState.WiiCompiledExecutable is { } executable ? Path.Combine(HnsPulsar.WindowsHns(executable), "My Stuff")
            : throw new IOException("Build WiiCompiled from your game dump first.");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        await Task.CompletedTask;
    }
}
