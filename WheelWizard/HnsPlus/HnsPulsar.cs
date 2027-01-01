using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WheelWizard.HnsPlus;

// HNS Plus on Pulsar, the Dolphin mode. One pack for every region. The game shares
// skins and reads My Stuff and Patches itself, the launcher only adds its own mods.
public static class HnsPulsar
{
    public const string Title = "HNS Plus Pulsar";
    public const string Folder = "HNSPulsar";
    public const string PatchId = "HNSPulsarLoadPack";
    internal const string Files = "/HNSPulsar/hns/"; // the player's files, as the XML names them

    // Replaced as a whole, so that nothing of an older version stays.
    static readonly string[] Parts = ["Assets", "Binaries", "Tracks", "UI"];
    static readonly string[] Required = ["Binaries/Code.pul", "Binaries/Config.pul", "Binaries/Loader.pul", "hns/Wii/share.bin"];
    static readonly string[] Player = ["My Stuff", "MyStuff", "Patches"];

    public static string Xml(string root) => Path.Combine(root, "riivolution", "HNSPulsar.xml");

    public static string Hns(string root) => Path.Combine(root, Folder, "hns");

    public static bool Complete(string root) => File.Exists(Xml(root)) && Required.All(f => File.Exists(Path.Combine(root, Folder, f)));

    // The folder is replaced part by part. The player's own files stay, and those of
    // an older version are copied the first time.
    public static void Install(string unpacked, string root)
    {
        if (!Complete(unpacked) || Parts.Any(p => !Directory.Exists(Path.Combine(unpacked, Folder, p))))
            throw new IOException("Incomplete HNS Plus download.");
        bool first = !File.Exists(Xml(root));
        string pack = Directory.CreateDirectory(Path.Combine(root, Folder)).FullName;
        string id = "." + Guid.NewGuid().ToString("N");
        var moved = new List<(string Target, string Old)>();
        try
        {
            foreach (var part in Parts)
                Copy(Path.Combine(unpacked, Folder, part), Path.Combine(pack, part + id + ".new"), true);
            foreach (var part in Parts)
            {
                string target = Path.Combine(pack, part);
                string old = target + id + ".old";
                if (Directory.Exists(target))
                    Directory.Move(target, old);
                moved.Add((target, old));
                Directory.Move(target + id + ".new", target);
            }
            foreach (var directory in Directory.GetDirectories(Path.Combine(unpacked, Folder)))
                if (!Parts.Contains(Path.GetFileName(directory)))
                    Copy(directory, Path.Combine(pack, Path.GetFileName(directory)), false);
            foreach (var name in Player)
            {
                string mine = Directory.CreateDirectory(Path.Combine(pack, "hns", name)).FullName;
                string before = Path.Combine(root, "hns", name);
                if (first && Directory.Exists(before))
                    Copy(before, mine, false);
            }
            // A ZIP or a copy may leave out empty folders.
            foreach (var folder in XDocument.Load(Xml(unpacked)).Descendants("folder"))
                if (
                    (string?)folder.Attribute("external") is { } external
                    && external.StartsWith("/" + Folder + "/")
                    && !external.Contains("..")
                )
                    Directory.CreateDirectory(root + external);
            Directory.CreateDirectory(Path.GetDirectoryName(Xml(root))!);
            File.Copy(Xml(unpacked), Xml(root) + id);
            File.Move(Xml(root) + id, Xml(root), true); // last, it says that all is there
        }
        catch
        {
            foreach (var (target, old) in moved)
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, true);
                if (Directory.Exists(old))
                    Directory.Move(old, target);
            }
            throw;
        }
        finally
        {
            File.Delete(Xml(root) + id);
            foreach (var part in Parts)
                if (Directory.Exists(Path.Combine(pack, part + id + ".new")))
                    Directory.Delete(Path.Combine(pack, part + id + ".new"), true);
        }
        foreach (var (_, old) in moved)
            if (Directory.Exists(old))
                Directory.Delete(old, true);
    }

    static void Copy(string from, string to, bool replace)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (replace || !File.Exists(target))
                File.Copy(file, target, replace);
        }
    }

    // The WiiCompiled game. HNS Plus 214 has its files in hns, this version in HNSPulsar.
    public static bool IsPulsarBuild(string executable) => File.Exists(WindowsXml(executable));

    public static string WindowsXml(string executable) => Path.Combine(Path.GetDirectoryName(executable)!, Folder, "xml", "HNSPulsar.xml");

    public static string WindowsHns(string executable) =>
        IsPulsarBuild(executable) ? Hns(Path.GetDirectoryName(executable)!) : Path.Combine(Path.GetDirectoryName(executable)!, "hns");

    // From 218 on the game takes every mod with a folder of its own. Its code has the name of the
    // file where it keeps the choice. A WiiCompiled build has no such code beside it.
    public static bool ReadsModFolders(string hns)
    {
        string code = Path.Combine(hns, "..", "Binaries", "Code.pul");
        if (File.Exists(code))
            return File.ReadAllBytes(code).AsSpan().IndexOf("hnslooks.dat"u8) >= 0;
        return Version.TryParse(HnsState.Config.WiiCompiledModVersion, out var version) && version.Major >= 218;
    }

    // A file of the disc that a WiiCompiled build has extracted already, or nothing.
    internal static string? Extracted(string root, string file)
    {
        string? up =
            File.Exists(Path.Combine(root, "hns.xml")) ? Path.Combine("..", "..")
            : File.Exists(Path.Combine(root, "..", "xml", "HNSPulsar.xml")) ? Path.Combine("..", "..", "..")
            : null;
        if (up == null)
            return null;
        string path = Path.GetFullPath(Path.Combine(root, up, "Assets", "DATA", "files", file));
        return File.Exists(path) ? path : null;
    }

    // Saves, settings and the player's own files, from one WiiCompiled build to the next.
    internal static void KeepPlayerFiles(string old, string fresh)
    {
        void Take(string from, string to)
        {
            if (Directory.Exists(Path.Combine(old, from)))
                Copy(Path.Combine(old, from), Path.Combine(fresh, to), true);
        }
        Take("UserData", "UserData");
        if (!Directory.Exists(Path.Combine(fresh, Folder)))
        {
            Take("hns/My Stuff", "hns/My Stuff");
            return;
        }
        Take("hns/My Stuff", Folder + "/hns/My Stuff");
        foreach (var name in Player)
            Take(Folder + "/hns/" + name, Folder + "/hns/" + name);
        PointToFiles(fresh);
    }

    // The settings of a 214 build name its folder.
    internal static void PointToFiles(string build)
    {
        string config = Path.Combine(build, "UserData", "Config.toml");
        if (!File.Exists(config) || !Directory.Exists(Path.Combine(build, Folder)))
            return;
        const string line = "retro_rewind_root = \"../HNSPulsar\"";
        string text = File.ReadAllText(config);
        string result =
            Regex.IsMatch(text, @"(?m)^\s*retro_rewind_root\s*=") ? Regex.Replace(text, @"(?m)^\s*retro_rewind_root\s*=[^\r\n]*", line)
            : Regex.IsMatch(text, @"(?m)^\[paths\]") ? new Regex(@"(?m)^\[paths\][^\r\n]*").Replace(text, "[paths]\n" + line, 1)
            : "[paths]\n" + line + "\n\n" + text;
        if (result != text)
            File.WriteAllText(config, result);
    }

    // What Dolphin starts. The pack has a single switch.
    public static object Descriptor(string iso, string root) =>
        new Dictionary<string, object>
        {
            ["base-file"] = iso,
            ["display-name"] = "HNS Plus",
            ["type"] = "dolphin-game-mod-descriptor",
            ["version"] = 1,
            ["riivolution"] = new
            {
                patches = new[]
                {
                    new Dictionary<string, object>
                    {
                        ["root"] = root,
                        ["xml"] = Xml(root),
                        ["options"] = new[]
                        {
                            new Dictionary<string, object>
                            {
                                ["choice"] = 1,
                                ["section-name"] = Title,
                                ["option-name"] = Title,
                            },
                        },
                    },
                },
            },
        };
}
