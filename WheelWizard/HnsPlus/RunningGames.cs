using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace WheelWizard.HnsPlus;

/// <summary>
/// The games this launcher has started, by process id. A Dolphin somebody else has started, for another
/// game or a test, has nothing to do with our files and never counts. They are kept in a file, so a
/// launcher that was closed in between still knows them.
/// </summary>
public sealed class RunningGames(string file)
{
    // Windows gives the number of a closed process to a new one. The start time tells them apart.
    public sealed record Game(int Id, DateTime Started, string Mode);

    private readonly object _gate = new();

    public void Add(Process process, string mode)
    {
        Game game;
        try
        {
            game = new(process.Id, process.StartTime.ToUniversalTime(), mode);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            return; // it has closed again already
        }
        lock (_gate)
            Write([.. Read().Where(IsAlive), game]);
    }

    /// <summary>
    /// Whether a game of this mode runs. The installed WiiCompiled game counts too when it was started from the
    /// desktop, as only our own file can have that path.
    /// </summary>
    public bool Any(string mode, string? installed = null)
    {
        lock (_gate)
            if (Read().Any(game => game.Mode == mode && IsAlive(game)))
                return true;
        return installed is not null && RunsFrom(installed);
    }

    private static bool IsAlive(Game game)
    {
        try
        {
            using var process = Process.GetProcessById(game.Id);
            return !process.HasExited && (process.StartTime.ToUniversalTime() - game.Started).Duration() < TimeSpan.FromSeconds(1);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false; // no such process, or one of somebody else that we may not look at
        }
    }

    private static bool RunsFrom(string executable)
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable));
        try
        {
            return processes.Any(process =>
            {
                try
                {
                    return string.Equals(process.MainModule?.FileName, Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                    return false;
                }
            });
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private Game[] Read()
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Game[]>(File.ReadAllText(file)) ?? [] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private void Write(Game[] games)
    {
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(games));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The game has started, a missing note must not look like a failed start.
        }
    }
}
