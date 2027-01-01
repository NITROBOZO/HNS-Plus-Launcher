using System.Text.Json;
using System.Xml.Linq;
using NSubstitute;
using WheelWizard.DiscImages;
using WheelWizard.Features.Archives;
using WheelWizard.Features.Patches;
using WheelWizard.HnsPlus;
using WheelWizard.Models.Mods;
using WheelWizard.Mods;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsPulsarTests : IDisposable
{
    readonly string temp = Directory.CreateTempSubdirectory("hns-pulsar-test-").FullName;
    readonly IModManager manager = Substitute.For<IModManager>();
    readonly IModPaths paths = Substitute.For<IModPaths>();
    readonly Testably.Abstractions.RealFileSystem fs = new();
    const string Text =
        "<wiidisc><id game='RMC'/><patch id='HNSPulsarLoadPack'><folder disc='/hns/built' external='/HNSPulsar/hns/HnsLauncherPatches'/></patch></wiidisc>";

    public void Dispose() => Directory.Delete(temp, true);

    static void Put(string root, string path, string text)
    {
        path = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    string Get(string path) => File.ReadAllText(Path.Combine(temp, "Mod", path));

    bool Has(string path) => File.Exists(Path.Combine(temp, "Mod", path));

    // A pack as tools/pack.py makes it.
    string Pack(string version)
    {
        string root = Path.Combine(temp, version);
        Put(root, "riivolution/HNSPulsar.xml", Text + "<!--" + version + "-->");
        foreach (
            var f in new[] { "Binaries/Code.pul", "Binaries/Config.pul", "Binaries/Loader.pul", "Assets/RaceAssets.szs", "UI/Patch.szs" }
        )
            Put(root, "HNSPulsar/" + f, version);
        Put(root, $"HNSPulsar/Tracks/hc{version}.szs", version);
        Put(root, "HNSPulsar/Ghosts/Experts/x.rkg", version);
        Put(root, "HNSPulsar/hns/Wii/share.bin", version);
        return root;
    }

    [Fact]
    public void InstallsUpdatesAndKeepsPlayerFiles()
    {
        string mod = Path.Combine(temp, "Mod");
        // An installed 214 with files of its player.
        Put(mod, "riivolution/HNS-Plus.xml", "214");
        Put(mod, "hns/My Stuff/a/la_bike-mr.szs", "mine");
        Put(mod, "hns/Patches/icon.tpl.Menu", "loose");
        Assert.False(HnsPulsar.Complete(mod));
        HnsPulsar.Install(Pack("1"), mod);
        Assert.True(HnsPulsar.Complete(mod));
        Assert.Equal("mine", Get("HNSPulsar/hns/My Stuff/a/la_bike-mr.szs"));
        Assert.Equal("loose", Get("HNSPulsar/hns/Patches/icon.tpl.Menu"));
        Assert.Equal("mine", Get("hns/My Stuff/a/la_bike-mr.szs"));
        Assert.Equal("214", Get("riivolution/HNS-Plus.xml"));

        Put(mod, "HNSPulsar/hns/Wii/share.bin", "used");
        File.Delete(Path.Combine(mod, "HNSPulsar/hns/My Stuff/a/la_bike-mr.szs"));
        HnsPulsar.Install(Pack("2"), mod);
        Assert.Equal("2", Get("HNSPulsar/Binaries/Code.pul"));
        Assert.Contains("<!--2-->", Get("riivolution/HNSPulsar.xml"));
        Assert.True(Has("HNSPulsar/Tracks/hc2.szs"));
        Assert.False(Has("HNSPulsar/Tracks/hc1.szs"));
        Assert.Equal("used", Get("HNSPulsar/hns/Wii/share.bin"));
        Assert.False(Has("HNSPulsar/hns/My Stuff/a/la_bike-mr.szs")); // removed by the player, not copied again
        Assert.DoesNotContain(
            Directory.GetFileSystemEntries(mod, "*", SearchOption.AllDirectories),
            f => f.Contains(".new") || f.Contains(".old")
        );
    }

    [Theory]
    [InlineData("HNSPulsar/Binaries/Code.pul")]
    [InlineData("HNSPulsar/hns/Wii/share.bin")]
    [InlineData("riivolution/HNSPulsar.xml")]
    [InlineData("HNSPulsar/UI")]
    public void RefusesIncompleteDownloads(string missing)
    {
        string mod = Path.Combine(temp, "Mod"),
            next = Pack("2");
        HnsPulsar.Install(Pack("1"), mod);
        missing = Path.Combine(next, missing);
        if (Directory.Exists(missing))
            Directory.Delete(missing, true);
        else
            File.Delete(missing);
        Assert.Throws<IOException>(() => HnsPulsar.Install(next, mod));
        Assert.Equal("1", Get("HNSPulsar/Binaries/Code.pul"));
    }

    [Fact]
    public void FailedUpdateRestoresEverything()
    {
        if (!OperatingSystem.IsWindows())
            return; // open files can be moved there
        string mod = Path.Combine(temp, "Mod");
        HnsPulsar.Install(Pack("1"), mod);
        using (File.Open(Path.Combine(mod, "HNSPulsar/UI/Patch.szs"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<Exception>(() => HnsPulsar.Install(Pack("2"), mod));
        foreach (var f in new[] { "Binaries/Code.pul", "Assets/RaceAssets.szs", "UI/Patch.szs", "Tracks/hc1.szs" })
            Assert.Equal("1", Get("HNSPulsar/" + f));
        Assert.Contains("<!--1-->", Get("riivolution/HNSPulsar.xml"));
        Assert.DoesNotContain(Directory.GetDirectories(Path.Combine(mod, "HNSPulsar")), f => f.Contains(".new") || f.Contains(".old"));
    }

    [Fact]
    public void DescriptorStartsTheOnlySwitch()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(HnsPulsar.Descriptor("C:/a.iso", temp)));
        var patch = json.RootElement.GetProperty("riivolution").GetProperty("patches")[0];
        Assert.Equal("C:/a.iso", json.RootElement.GetProperty("base-file").GetString());
        Assert.Equal(temp, patch.GetProperty("root").GetString());
        Assert.Equal(HnsPulsar.Xml(temp), patch.GetProperty("xml").GetString());
        var option = Assert.Single(patch.GetProperty("options").EnumerateArray());
        Assert.Equal(1, option.GetProperty("choice").GetInt32());
        Assert.Equal("HNS Plus Pulsar", option.GetProperty("option-name").GetString());
        Assert.Equal("HNS Plus Pulsar", option.GetProperty("section-name").GetString());
    }

    [Fact]
    public async Task LauncherModsAreAddedAndTheRestIsLeftToTheGame()
    {
        string mod = Path.Combine(temp, "Mod"),
            hns = HnsPulsar.Hns(mod),
            manual = Path.Combine(temp, "manual"),
            output = Path.Combine(hns, "HnsLauncherPatches");
        HnsPulsar.Install(Pack("1"), mod);
        string xml = Get("riivolution/HNSPulsar.xml");
        paths.RootFolderPath.Returns(temp);
        manager.Mods.Returns(
            [
                new Mod
                {
                    Title = "Voices",
                    IsEnabled = true,
                    Priority = 1,
                },
            ]
        );
        Put(temp, "Voices/163.brwsd", "mod sound");
        Put(temp, "Voices/7.0.brwav", "mod sample");
        Put(manual, "Bank.revo_kart.szs", "manual sounds");
        Put(manual, "song.brstm", "music");
        Put(hns, "My Stuff/5.brwsd", "player's sound");
        Put(hns, "Patches/6.brwsd", "player's patch");
        var disc = new DiscImageService(fs);
        var service = new HnsPatches(
            new ModsLaunchService(manager, fs, paths),
            disc,
            new GameBaselineStore(),
            new SzsArchiveDecoder(),
            manager,
            paths
        );
        await service.Prepare(hns, HnsPulsar.Xml(mod), "", manual);
        Assert.Equal(
            [".hns-owned", "163.brwsd", "7.0.brwav", "Bank.revo_kart.szs", "song.brstm"],
            Directory.GetFiles(output).Select(Path.GetFileName).Order(StringComparer.Ordinal)
        );
        Assert.Equal("mod sound", File.ReadAllText(Path.Combine(output, "163.brwsd")));
        Assert.Equal("", service.AudioNotice);
        Assert.Equal(xml, Get("riivolution/HNSPulsar.xml"));
        manager.Mods.Returns([]);
        Directory.Delete(manual, true);
        await service.Prepare(hns, HnsPulsar.Xml(mod), "", manual);
        // Only what makes the game offer its setting for smaller models.
        Assert.Equal([".hns-owned"], Directory.GetFiles(output).Select(Path.GetFileName));
        Assert.Equal("player's sound", File.ReadAllText(Path.Combine(hns, "My Stuff/5.brwsd")));
        // The same on a drive for a Wii.
        Put(manual, "song.brstm", "music");
        await service.Export(mod, "", manual);
        Assert.True(File.Exists(Path.Combine(output, "song.brstm")));
    }

    [Theory]
    [InlineData("the code with hnslooks.dat in it")]
    [InlineData("the code of 217")]
    public async Task ModsOfOneCharacterStayApart(string code)
    {
        string mod = Path.Combine(temp, "Mod"),
            hns = HnsPulsar.Hns(mod),
            output = Path.Combine(hns, "HnsLauncherPatches");
        HnsPulsar.Install(Pack("1"), mod);
        File.WriteAllText(Path.Combine(mod, "HNSPulsar/Binaries/Code.pul"), code);
        paths.RootFolderPath.Returns(temp);
        int order = 0;
        manager.Mods.Returns(
            [
                .. new[] { "Teto: 2", "Miku", "Voices", "Globe" }.Select(t => new Mod
                {
                    Title = t.Replace(":", "é~"),
                    IsEnabled = true,
                    Priority = ++order,
                }),
            ]
        );
        Put(temp, "Tetoé~ 2/Teto/Race/LA_bike-rs.szs", "teto");
        Put(temp, "Tetoé~ 2/Teto/Driver/rs_menu.brres", "teto menu");
        Put(temp, "Tetoé~ 2/Teto/Award/rs.brres", "award");
        Put(temp, "Tetoé~ 2/Icons/CSS.png", "picture");
        Put(temp, "Miku/la_bike-rs-3.szs", "miku 3");
        Put(temp, "Miku/la_bike-rs.szs", "miku");
        Put(temp, "Miku/rs-allkart_BT.szs", "battle");
        Put(temp, "Miku/Songs (Not Installation)/a.brstm", "music");
        Put(temp, "Miku/globe.arc", "miku's globe");
        Put(temp, "Miku/Miku.revo_kart.szs", "voice");
        Put(temp, "Voices/163.brwsd", "sound");
        Put(temp, "Globe/song.brstm", "song");
        var service = new HnsPatches(
            new ModsLaunchService(manager, fs, paths),
            new DiscImageService(fs),
            new GameBaselineStore(),
            new SzsArchiveDecoder(),
            manager,
            paths
        );
        await service.Export(mod, "", Path.Combine(temp, "none"));
        var files = Directory
            .GetFiles(output, "*", SearchOption.AllDirectories)
            .ToDictionary(
                f => Path.GetRelativePath(output, f).Replace(Path.DirectorySeparatorChar, '/'),
                File.ReadAllText,
                StringComparer.OrdinalIgnoreCase
            );
        Assert.Equal("sound", files["163.brwsd"]);
        Assert.Equal("song", files["song.brstm"]);
        Assert.Equal("miku's globe", files["globe.arc"]);
        Assert.DoesNotContain(files.Keys, f => f.EndsWith(".png"));
        if (code.EndsWith("217"))
        {
            Assert.Equal("teto", files["LA_bike-rs.szs"]);
            Assert.DoesNotContain(files.Keys, f => f.Contains('~'));
            return;
        }
        Assert.Equal(
            [
                "01~Tetoe- 2/la_bike-rs.szs",
                "01~Tetoe- 2/rs_menu.brres",
                "02~Miku/Miku.revo_kart.szs",
                "02~Miku/la_bike-rs-3.szs",
                "02~Miku/la_bike-rs.szs",
                "02~Miku/rs-allkart_BT.szs",
            ],
            files.Keys.Where(f => f.Contains('~')).Order(StringComparer.Ordinal)
        );
        Assert.Equal("miku", files["02~Miku/la_bike-rs.szs"]);
        Assert.DoesNotContain("a.brstm", files.Keys);
        // Any folder on the card leads to it.
        Assert.Equal(mod, HnsPatches.DriveRoot(Path.Combine(hns, "My Stuff")));
        Assert.Equal(mod, HnsPatches.DriveRoot(mod));
        Assert.Null(HnsPatches.DriveRoot(temp));
    }

    [Fact]
    public async Task ChangedTrackIsRefused()
    {
        string mod = Path.Combine(temp, "Mod"),
            hns = HnsPulsar.Hns(mod);
        byte[] Track(byte collision) =>
            U8ArchiveBuilder.BuildYaz0(
                new Dictionary<string, byte[]>
                {
                    ["./course.kcl"] = [collision],
                    ["./course.kmp"] = [2],
                    ["./a.brres"] = [collision],
                }
            );
        string pack = Pack("1");
        File.WriteAllBytes(Path.Combine(pack, "HNSPulsar/Tracks/hc1.szs"), Track(1));
        HnsPulsar.Install(pack, mod);
        paths.RootFolderPath.Returns(temp);
        manager.Mods.Returns([]);
        var service = new HnsPatches(
            new ModsLaunchService(manager, fs, paths),
            new DiscImageService(fs),
            new GameBaselineStore(),
            new SzsArchiveDecoder(),
            manager,
            paths
        );
        string mine = Path.Combine(Directory.CreateDirectory(Path.Combine(hns, "My Stuff")).FullName, "hc1.szs");
        File.WriteAllBytes(mine, Track(1));
        await service.Prepare(hns, HnsPulsar.Xml(mod), "", Path.Combine(temp, "none"));
        File.WriteAllBytes(mine, Track(9));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Prepare(hns, HnsPulsar.Xml(mod), "", Path.Combine(temp, "none")));
    }

    [Fact]
    public void WindowsBuildKeepsPlayerFilesOf214()
    {
        string old = Path.Combine(temp, "old"),
            fresh = Path.Combine(temp, "new");
        Put(old, "UserData/NAND/save.dat", "save");
        Put(old, "UserData/Config.toml", "[paths]\nnand_root = \"N\"\nretro_rewind_root = \"../hns\"\n\n[video]\nx = 1\n");
        Put(old, "hns/My Stuff/a.szs", "mine");
        Put(fresh, "HNSPulsar/xml/HNSPulsar.xml", Text);
        Put(fresh, "UserData/Config.toml", "[paths]\n");
        string exe = Path.Combine(fresh, "HNS-Plus.exe");
        Assert.False(HnsPulsar.IsPulsarBuild(Path.Combine(old, "HNS-Plus.exe")));
        Assert.Equal(Path.Combine(old, "hns"), HnsPulsar.WindowsHns(Path.Combine(old, "HNS-Plus.exe")));
        Assert.True(HnsPulsar.IsPulsarBuild(exe));
        HnsPulsar.KeepPlayerFiles(old, fresh);
        Assert.Equal("save", File.ReadAllText(Path.Combine(fresh, "UserData/NAND/save.dat")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(HnsPulsar.WindowsHns(exe), "My Stuff", "a.szs")));
        Assert.Equal(
            "[paths]\nnand_root = \"N\"\nretro_rewind_root = \"../HNSPulsar\"\n\n[video]\nx = 1\n",
            File.ReadAllText(Path.Combine(fresh, "UserData/Config.toml"))
        );
        // The next one, from this version to this version.
        string next = Path.Combine(temp, "next");
        Put(next, "HNSPulsar/xml/HNSPulsar.xml", Text);
        Put(fresh, "HNSPulsar/hns/Patches/b", "patch");
        HnsPulsar.KeepPlayerFiles(fresh, next);
        Assert.Equal("patch", File.ReadAllText(Path.Combine(next, "HNSPulsar/hns/Patches/b")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(next, "HNSPulsar/hns/My Stuff/a.szs")));
        // Settings without the line, and none at all.
        foreach (var text in new[] { "[paths]\n", "", "[video]\n" })
        {
            Put(next, "UserData/Config.toml", text);
            HnsPulsar.PointToFiles(next);
            Assert.StartsWith(
                "[paths]\nretro_rewind_root = \"../HNSPulsar\"\n",
                File.ReadAllText(Path.Combine(next, "UserData/Config.toml"))
            );
        }
    }

    [Fact]
    public void OneSetupServesEveryDisc()
    {
        foreach (
            var (id, project) in new[]
            {
                ("RMCP01", "mkwii"),
                ("RMCE01", "mkwii-ntsc-u"),
                ("RMCJ01", "mkwii-ntsc-j"),
                ("RMCK01", "mkwii-ntsc-k"),
            }
        )
        {
            string setup = Path.Combine(temp, id);
            Put(setup, "regions.txt", "RMCP01 RMCE01 RMCJ01 RMCK01");
            Put(setup, $"projects/{project}/hns.yml", "  game_id: " + id + "\n");
            HnsDisc.Parse(id).CheckSetup(setup);
            Assert.Equal(id, File.ReadAllText(Path.Combine(setup, "disc-id.txt")));
            HnsDisc.Parse(id).CheckSetup(setup);
            Assert.Throws<IOException>(() => HnsDisc.Parse(id == "RMCP01" ? "RMCE01" : "RMCP01").CheckSetup(setup));
        }
        string some = Path.Combine(temp, "some");
        Put(some, "regions.txt", "RMCP01 RMCE01");
        Assert.Throws<IOException>(() => HnsDisc.Parse("RMCK01").CheckSetup(some));
    }

    [Fact]
    public void WiiCompiledUsesPulsarOnceItHasASetup()
    {
        var feed = new HnsRelease
        {
            ModVersion = "214",
            WiiCompiledVersion = 14,
            MinimumWiiCompiledVersion = 14,
        };
        Assert.Same(feed, HnsDisc.Pal.SelectWindows(feed));
        feed.Pulsar = new HnsRelease { ModVersion = "215.0" };
        Assert.Same(feed, HnsDisc.Pal.SelectWindows(feed));
        feed.Pulsar.Setup = new Asset { Sha256 = new string('A', 64) };
        feed.Pulsar.WiiCompiledVersion = 20;
        feed.Pulsar.MinimumWiiCompiledVersion = 20;
        foreach (var id in new[] { "RMCP01", "RMCE01", "RMCJ01", "RMCK01" })
            Assert.Same(feed.Pulsar, HnsDisc.Parse(id).SelectWindows(feed));
        Assert.True(HnsState.IsGameUpdateAvailable("214", 14, true, feed.Pulsar));
        Assert.False(HnsState.IsGameUpdateAvailable("215.0", 20, true, feed.Pulsar));
    }

    [Fact]
    public void ExtractedDiscIsFoundInBothLayouts()
    {
        string build = Path.Combine(temp, "HNS-Plus", "build-win");
        Put(temp, "HNS-Plus/Assets/DATA/files/Scene/UI/Race.szs", "race");
        string old = Path.Combine(build, "hns"),
            now = Path.Combine(build, "HNSPulsar", "hns");
        Directory.CreateDirectory(now);
        Put(old, "readme", "");
        Assert.Null(HnsPulsar.Extracted(old, "Scene/UI/Race.szs"));
        Assert.Null(HnsPulsar.Extracted(now, "Scene/UI/Race.szs"));
        Put(old, "hns.xml", Text);
        Put(build, "HNSPulsar/xml/HNSPulsar.xml", Text);
        foreach (var root in new[] { old, now })
        {
            Assert.Equal("race", File.ReadAllText(HnsPulsar.Extracted(root, "Scene/UI/Race.szs")!));
            Assert.Null(HnsPulsar.Extracted(root, "Scene/UI/None.szs"));
        }
    }

    [Fact]
    public void FeedHasBothVersions()
    {
        var feed = JsonSerializer.Deserialize<HnsRelease>(
            "{\"modVersion\":\"214\",\"pulsar\":{\"modVersion\":\"215\",\"mod\":{\"url\":\"u\",\"sha256\":\"s\"}}}",
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
        )!;
        Assert.Equal(("214", "215", "u"), (feed.ModVersion, feed.Pulsar!.ModVersion, feed.Pulsar.Mod.Url));
    }

    // Set HNS_TEST_PULSAR to a finished pack.
    [Fact]
    public void RealPackInstalls()
    {
        if (Environment.GetEnvironmentVariable("HNS_TEST_PULSAR") is not string pack)
            return;
        string mod = Path.Combine(temp, "Mod");
        HnsPulsar.Install(pack, mod);
        foreach (var id in new[] { "RMCP01", "RMCE01", "RMCJ01", "RMCK01" })
            HnsDisc.Parse(id).CheckXml(HnsPulsar.Xml(mod));
        var doc = XDocument.Load(HnsPulsar.Xml(mod));
        Assert.Equal(HnsPulsar.PatchId, (string?)Assert.Single(doc.Root!.Elements("patch")).Attribute("id"));
        var option = Assert.Single(doc.Descendants("option"));
        Assert.Equal((HnsPulsar.Title, HnsPulsar.Title), ((string?)option.Attribute("name"), (string?)option.Parent!.Attribute("name")));
        // Every place it names is there, or the game would not start.
        foreach (var e in doc.Descendants("folder").Concat(doc.Descendants("file")))
        {
            string path = mod + (string?)e.Attribute("external");
            Assert.True(File.Exists(path) || Directory.Exists(path), path);
        }
    }
}
