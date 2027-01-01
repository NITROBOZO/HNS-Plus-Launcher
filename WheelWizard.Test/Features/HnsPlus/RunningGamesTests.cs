using System.Diagnostics;
using System.Text.Json;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public sealed class RunningGamesTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"running-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_file);

    private static string OwnPath => Environment.ProcessPath!;

    [Fact]
    public void NothingStarted_NothingRuns()
    {
        Assert.False(new RunningGames(_file).Any("Dolphin"));
        // This test's own program runs, but nobody said that it is a game of ours.
        Assert.False(new RunningGames(_file).Any("WiiCompiled", Path.Combine(Path.GetTempPath(), Path.GetFileName(OwnPath))));
    }

    [Fact]
    public void StartedGame_CountsForItsModeOnly_AndForALaterLauncher()
    {
        using var self = Process.GetCurrentProcess();
        new RunningGames(_file).Add(self, "Dolphin");

        Assert.True(new RunningGames(_file).Any("Dolphin"));
        Assert.False(new RunningGames(_file).Any("WiiCompiled"));
    }

    [Fact]
    public void ReusedProcessId_DoesNotCount()
    {
        using var self = Process.GetCurrentProcess();
        var old = new RunningGames.Game(self.Id, self.StartTime.ToUniversalTime().AddHours(-1), "Dolphin");
        File.WriteAllText(_file, JsonSerializer.Serialize(new[] { old }));

        Assert.False(new RunningGames(_file).Any("Dolphin"));
    }

    [Fact]
    public void ClosedGame_DoesNotCount()
    {
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true }
            : new ProcessStartInfo("sleep", "60");
        start.UseShellExecute = false;
        using var process = Process.Start(start)!;
        var games = new RunningGames(_file);
        games.Add(process, "Dolphin");
        Assert.True(games.Any("Dolphin"));

        process.Kill();
        process.WaitForExit();
        Assert.False(games.Any("Dolphin"));
    }

    [Fact]
    public void InstalledGame_StartedFromTheDesktop_Counts() => Assert.True(new RunningGames(_file).Any("WiiCompiled", OwnPath));

    [Fact]
    public void DamagedFile_IsLikeNone()
    {
        File.WriteAllText(_file, "{");
        using var self = Process.GetCurrentProcess();
        var games = new RunningGames(_file);
        Assert.False(games.Any("Dolphin"));
        games.Add(self, "Dolphin");
        Assert.True(games.Any("Dolphin"));
    }
}
