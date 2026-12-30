using System.IO;
using System.Xml.Linq;
using WheelWizard.DiscImages;

namespace WheelWizard.HnsPlus;

internal sealed record HnsDisc(string Id, string Title, string Project)
{
    internal static readonly HnsDisc Pal = new("RMCP01", "524d4350", "mkwii");

    internal static HnsDisc Parse(string id) =>
        id switch
        {
            "RMCP01" => Pal,
            "RMCE01" => new(id, "524d4345", "mkwii-ntsc-u"),
            "RMCJ01" => new(id, "524d434a", "mkwii-ntsc-j"),
            "RMCK01" => new(id, "524d434b", "mkwii-ntsc-k"),
            _ => throw new IOException($"Unsupported game ID {id}. Choose Mario Kart Wii PAL, US, Japanese or Korean edition."),
        };

    internal static HnsDisc Read(IDiscImageService images, string path)
    {
        var info = images.ReadInfo(path);
        if (info.IsFailure)
            throw new IOException(info.Error.Message);
        return Parse(info.Value.GameId);
    }

    internal static HnsDisc Installed(string setup)
    {
        var path = Path.Combine(setup, "disc-id.txt");
        return File.Exists(path) ? Parse(File.ReadAllText(path).Trim()) : Pal;
    }

    internal static HnsDisc ForExecutable(string exe) => Installed(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe)!, "..")));

    internal string Suffix => this == Pal ? "" : "-" + Id;
    internal string Profile => $"projects/{Project}/hns.yml";

    internal HnsRelease Select(HnsRelease feed)
    {
        if (this == Pal)
            return feed;
        if (
            feed.Regions?.TryGetValue(Id, out var item) != true
            || item == null
            || string.IsNullOrWhiteSpace(item.ModVersion)
            || item.Mod == null
            || string.IsNullOrWhiteSpace(item.Mod.Sha256)
        )
            throw new IOException($"No HNS Plus release is available for {Id} yet. Your existing installation is unchanged.");
        return item;
    }

    // WiiCompiled: this version once it is released, one setup for all discs, else 214.
    internal static HnsRelease? Windows(HnsRelease feed) =>
        feed.Pulsar is { WiiCompiledVersion: > 0 } release && !string.IsNullOrWhiteSpace(release.Setup?.Sha256) ? release : null;

    internal HnsRelease SelectWindows(HnsRelease feed) => Windows(feed) ?? Select(feed);

    internal void CheckSetup(string setup)
    {
        string id = Path.Combine(setup, "disc-id.txt"),
            regions = Path.Combine(setup, "regions.txt");
        if (!File.Exists(id) && File.Exists(regions) && File.ReadAllText(regions).Split(' ').Contains(Id))
            File.WriteAllText(id, Id);
        if (Installed(setup) != this)
            throw new IOException($"The WiiCompiled setup does not match {Id}.");
        if (this != Pal && !File.ReadLines(Path.Combine(setup, Profile)).Any(line => line.Trim() == $"game_id: {Id}"))
            throw new IOException($"Missing WiiCompiled profile for {Id}.");
    }

    internal void CheckXml(string path)
    {
        string? game;
        try
        {
            game = (string?)XDocument.Load(path).Root?.Element("id")?.Attribute("game");
        }
        catch (System.Xml.XmlException error)
        {
            throw new IOException("Invalid HNS Plus XML. Reinstall the mod for your disc.", error);
        }
        // RMC alone is a pack for every region.
        if (game is not { Length: 3 or 4 or 6 } || !Id.StartsWith(game, StringComparison.Ordinal))
            throw new IOException($"This mod targets a different disc. Install the {Id} version of HNS Plus.");
    }
}
