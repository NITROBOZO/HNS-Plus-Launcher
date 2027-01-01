using NSubstitute;
using WheelWizard.DiscImages;
using WheelWizard.Features.Archives;
using WheelWizard.Features.Patches;
using WheelWizard.HnsPlus;
using WheelWizard.Models.Mods;
using WheelWizard.Mods;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsPatchesTests : IDisposable
{
    readonly string temp = Directory.CreateTempSubdirectory("hns-launch-test-").FullName;
    readonly SzsArchiveDecoder codec = new();
    readonly IModManager manager = Substitute.For<IModManager>();
    readonly IModPaths paths = Substitute.For<IModPaths>();
    readonly Testably.Abstractions.RealFileSystem fs = new();

    HnsPatches Service() =>
        new(new ModsLaunchService(manager, fs, paths), new DiscImageService(fs), new GameBaselineStore(), codec, manager, paths);

    public void Dispose() => Directory.Delete(temp, true);

    [Fact]
    public async Task ExportStandaloneKeepsXmlAndSourceAndClearsDisabledFiles()
    {
        paths.RootFolderPath.Returns(temp);
        manager.Mods.Returns([]);
        var root = Path.Combine(temp, "hns");
        var patches = Directory.CreateDirectory(Path.Combine(root, "Patches")).FullName;
        var xml = Path.Combine(Directory.CreateDirectory(Path.Combine(temp, "riivolution")).FullName, "HNS-Plus.xml");
        var original = "<wiidisc><patch id='hns'><folder disc='/hns/built' external='/hns/HnsLauncherPatches'/></patch></wiidisc>";
        File.WriteAllText(xml, original);
        var track = Path.Combine(patches, "example.brstm");
        File.WriteAllBytes(track, [1, 2, 3]);
        var output = Path.Combine(root, "HnsLauncherPatches", "example.brstm");
        var svc = Service();
        await svc.Export(temp, "", Path.Combine(temp, "manual"));
        Assert.Equal(File.ReadAllBytes(track), File.ReadAllBytes(output));
        File.Delete(track);
        await svc.Export(temp, "", Path.Combine(temp, "manual"));
        Assert.False(File.Exists(output));
        Assert.Equal(original, File.ReadAllText(xml));
    }

    // With a complete pack and a folder of models that are too large to share.
    [Fact]
    public async Task LocalLargeModels()
    {
        if (
            Environment.GetEnvironmentVariable("HNS_TEST_PACK") is not string pack
            || Environment.GetEnvironmentVariable("HNS_TEST_MODELS") is not string models
        )
            return;
        paths.RootFolderPath.Returns(temp);
        manager.Mods.Returns([]);
        string output = Path.Combine(HnsPulsar.Hns(pack), HnsPatches.Generated),
            kept = HnsPatches.SmallModels;
        HnsPatches.SmallModels = Path.Combine(temp, "small");
        try
        {
            var source = Directory.GetFiles(models, "*-bk.szs");
            var before = source.ToDictionary(
                f => f,
                f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))
            );
            await Service().Export(pack, "", models);
            Assert.All(
                source,
                f =>
                    Assert.Equal(
                        before[f],
                        Convert.ToHexString(
                            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(output, Path.GetFileName(f))))
                        )
                    )
            );
            Assert.All(
                source,
                f => Assert.InRange(new FileInfo(Path.Combine(output, "small", Path.GetFileName(f))).Length, 100_000, 448 * 1024)
            );
            Assert.All(
                before,
                f => Assert.Equal(f.Value, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f.Key))))
            );
        }
        finally
        {
            HnsPatches.SmallModels = kept;
            await Service().Export(pack, "", Path.Combine(temp, "none"));
        }
    }

    // The player's own mods onto a copy of a card.
    [Fact]
    public async Task LocalExport()
    {
        if (
            Environment.GetEnvironmentVariable("HNS_TEST_CARD") is not string card
            || Environment.GetEnvironmentVariable("HNS_TEST_MODS") is not string folder
        )
            return;
        paths.RootFolderPath.Returns(folder);
        int order = 0;
        manager.Mods.Returns(
            [
                .. Directory
                    .GetDirectories(folder)
                    .Select(d => new Mod
                    {
                        Title = Path.GetFileName(d),
                        IsEnabled = true,
                        Priority = ++order,
                    }),
            ]
        );
        await Service().Export(card, Environment.GetEnvironmentVariable("HNS_TEST_ISO") ?? "", Path.Combine(temp, "none"));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(HnsPulsar.Hns(card), HnsPatches.Generated), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void ReadEditorLabelsAndRejectTruncation()
    {
        byte[] patch = new byte[80];
        "LABL"u8.CopyTo(patch.AsSpan(32));
        patch[39] = 32;
        "RWAR"u8.CopyTo(patch.AsSpan(64));
        patch[75] = 16;
        Assert.Equal(patch[64..], BrsarPatchConverter.ReadPatchWave(patch, 32, 163));
        Assert.Null(BrsarPatchConverter.ReadPatchWave(patch[..64], 32, 163));
        Assert.Throws<InvalidDataException>(() => BrsarPatchConverter.ReadPatchWave(patch[..79], 32, 163));
        patch[39] = 100;
        Assert.Throws<InvalidDataException>(() => BrsarPatchConverter.ReadPatchWave(patch, 32, 163));
    }

    [Theory]
    [InlineData("hns/hns.xml")]
    [InlineData("riivolution/HNS-Plus.xml")]
    public async Task LocalVoicePack(string xmlName)
    {
        if (Environment.GetEnvironmentVariable("HNS_TEST_VOICES") is not string voices)
            return;
        paths.RootFolderPath.Returns(temp);
        var root = Path.Combine(temp, "hns");
        var xml = Path.Combine(temp, xmlName);
        Directory.CreateDirectory(Path.GetDirectoryName(xml)!);
        File.WriteAllText(xml, "<wiidisc><patch id='mystuffhns'><folder external='/hns/My Stuff'/></patch></wiidisc>");
        var stuff = Directory.CreateDirectory(Path.Combine(root, "My Stuff")).FullName;
        File.Copy(Environment.GetEnvironmentVariable("HNS_TEST_RSAR")!, Path.Combine(stuff, "revo_kart.brsar"));
        var pack = Directory.CreateDirectory(Path.Combine(temp, "VoicePack")).FullName;
        foreach (var file in Directory.GetFiles(voices, "*.br*"))
            File.Copy(file, Path.Combine(pack, Path.GetFileName(file)));
        manager.Mods.Returns(
            [
                new Mod
                {
                    Title = "VoicePack",
                    IsEnabled = true,
                    Priority = 1,
                },
            ]
        );
        await Service().Prepare(root, xml, "", Path.Combine(temp, "Patches"));
        var output = File.ReadAllBytes(Path.Combine(root, "HnsLauncherPatches", "revo_kart.brsar"));
        Assert.Contains("HnsLauncherPatches", File.ReadAllText(xml));
        File.WriteAllBytes(Path.Combine(Environment.GetEnvironmentVariable("HNS_TEST_OUTPUT")!, Path.GetFileName(xml) + ".brsar"), output);
    }

    [Theory]
    [InlineData("hns/hns.xml")]
    [InlineData("riivolution/HNS-Plus.xml")]
    public async Task MergeAndDisable(string xmlName)
    {
        paths.RootFolderPath.Returns(temp);
        var root = Path.Combine(temp, "hns");
        var manual = Path.Combine(temp, "Patches");
        var xml = Path.Combine(temp, xmlName);
        Directory.CreateDirectory(Path.GetDirectoryName(xml)!);
        File.WriteAllText(xml, "<wiidisc><patch id='mystuffhns'><folder external='/hns/My Stuff'/></patch></wiidisc>");
        var stuff = Directory.CreateDirectory(Path.Combine(root, "My Stuff")).FullName;
        var original = U8ArchiveBuilder.BuildYaz0(
            new Dictionary<string, byte[]>
            {
                ["./a/icon.tpl"] = [1],
                ["./a/file.bin"] = [2],
                ["./keep.bin"] = [3],
            }
        );
        File.WriteAllBytes(Path.Combine(stuff, "Earth.szs"), original);
        Mod high = new()
        {
            Title = "High",
            IsEnabled = true,
            Priority = 1,
        };
        Mod low = new()
        {
            Title = "Low",
            IsEnabled = true,
            Priority = 2,
        };
        manager.Mods.Returns([high, low]);
        foreach (var m in manager.Mods)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, m.Title)).FullName;
            File.WriteAllBytes(
                Path.Combine(folder, "icons.Earth.szs"),
                U8ArchiveBuilder.Build(new Dictionary<string, byte[]> { ["a/icon.tpl"] = [(byte)(m.Priority + 4)] })
            );
            File.WriteAllBytes(Path.Combine(folder, "globe.arc"), [(byte)m.Priority]);
            File.WriteAllBytes(Path.Combine(folder, "[a]file.bin.delete.Earth"), []);
        }
        var service = Service();
        await service.Prepare(root, xml, "", manual);
        string output = Path.Combine(root, "HnsLauncherPatches");
        var result = codec.TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(output, "Earth.szs"))).Value.Files;
        Assert.Equal(5, result["./a/icon.tpl"][0]);
        Assert.Equal(3, result["./keep.bin"][0]);
        Assert.False(result.ContainsKey("./a/file.bin"));
        Assert.Equal(1, File.ReadAllBytes(Path.Combine(output, "globe.arc"))[0]);
        Directory.CreateDirectory(manual);
        File.WriteAllBytes(Path.Combine(manual, "bad.Earth.szs"), [0]);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Prepare(root, xml, "", manual));
        Assert.True(File.Exists(Path.Combine(output, "Earth.szs")));
        File.Delete(Path.Combine(manual, "bad.Earth.szs"));
        high.IsEnabled = low.IsEnabled = false;
        Directory.CreateDirectory(Path.Combine(manual, "a"));
        string loose = Path.Combine(manual, "a", "icon.tpl.Earth");
        File.WriteAllBytes(loose, [7]);
        await service.Prepare(root, xml, "", manual);
        var manualFiles = codec.TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(output, "Earth.szs"))).Value.Files;
        Assert.Equal(7, manualFiles["./a/icon.tpl"][0]);
        Assert.Equal(2, manualFiles["./a/file.bin"][0]);
        Assert.False(File.Exists(Path.Combine(output, "globe.arc")));
        Assert.Single(
            System.Xml.Linq.XDocument.Load(xml).Descendants("folder"),
            x => (string?)x.Attribute("external") == "/hns/HnsLauncherPatches"
        );
        File.Delete(loose);
        await service.Prepare(root, xml, "", manual);
        Assert.False(Directory.Exists(output));
        Assert.DoesNotContain("HnsLauncherPatches", File.ReadAllText(xml));
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(stuff, "Earth.szs")));
    }

    [Fact]
    public void MissingOrUnknownThemeDoesNotReplaceUserMappings()
    {
        string xml = Path.Combine(temp, "hns.xml");
        string theme = Path.Combine(temp, "UIAssets.szs");
        File.WriteAllBytes(theme, new byte[549393]);
        foreach (var existing in new[] { "", "<file disc='/hns/rr426.szs' external='/custom.szs'/>" })
        {
            string original = $"<wiidisc><patch id='hns'>{existing}</patch></wiidisc>";
            File.WriteAllText(xml, original);
            HnsTrophyTheme.Mount(temp, xml, [theme]);
            Assert.Equal(original, File.ReadAllText(xml));
            Assert.False(File.Exists(Path.Combine(temp, "HnsLocalTheme.szs")));
        }
    }

    [Theory]
    [InlineData("hc1.szs", "course.kcl")]
    [InlineData("beginner_course.szs", "course.kmp")]
    [InlineData("hc1.szs", "objects/extra.kcl")]
    public async Task EnforceCoursePhysics(string name, string changed)
    {
        paths.RootFolderPath.Returns(temp);
        manager.Mods.Returns([]);
        string root = Directory.CreateDirectory(Path.Combine(temp, "build-win", "hns")).FullName;
        string xml = Path.Combine(root, "hns.xml");
        string manual = Directory.CreateDirectory(Path.Combine(temp, "Patches")).FullName;
        string stuff = Directory.CreateDirectory(Path.Combine(root, "My Stuff")).FullName;
        string clean = Directory
            .CreateDirectory(
                name == "hc1.szs" ? Path.Combine(root, "Courses") : Path.Combine(temp, "Assets", "DATA", "files", "Race", "Course")
            )
            .FullName;
        File.WriteAllText(xml, "<wiidisc><patch id='mystuffhns'><folder external='/hns/My Stuff'/></patch></wiidisc>");
        var files = new Dictionary<string, byte[]>
        {
            ["course.kcl"] = [1],
            ["course.kmp"] = [2],
            ["course_model.brres"] = [3],
        };
        File.WriteAllBytes(Path.Combine(clean, name), U8ArchiveBuilder.Build(files));
        files["course_model.brres"] = [5];
        string target = Path.Combine(stuff, name);
        File.WriteAllBytes(target, U8ArchiveBuilder.BuildYaz0(files));
        var service = Service();
        await service.Prepare(root, xml, "", manual);
        files[changed] = [9];
        File.WriteAllBytes(target, U8ArchiveBuilder.Build(files));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => service.Prepare(root, xml, "", manual));
        Assert.Contains(name, error.Message);
        File.Delete(target);
        File.WriteAllBytes(Path.Combine(manual, "course.kmp." + Path.GetFileNameWithoutExtension(name)), [8]);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Prepare(root, xml, "", manual));
    }

    [Fact]
    public void SharedModelsArePerFriendAndIgnorePackParameters()
    {
        string root = Directory.CreateDirectory(Path.Combine(temp, "build-win", "hns")).FullName;
        string original = Directory.CreateDirectory(Path.Combine(temp, "Assets", "DATA", "files", "Race", "Kart")).FullName;
        string xml = Path.Combine(root, "hns.xml");
        string pack = Path.Combine(temp, "friends.zip");
        File.WriteAllText(xml, "<wiidisc><patch id='hns'/></wiidisc>");
        const string name = "ma_bike-mr.szs";
        byte[] Archive(byte value, byte param)
        {
            byte[] model = new byte[32];
            "bres"u8.CopyTo(model);
            model[11] = 32;
            model[31] = value;
            return U8ArchiveBuilder.Build(
                new Dictionary<string, byte[]>
                {
                    ["./driver_model.brres"] = model,
                    ["./kart_model.brres"] = model,
                    ["./param/test.bin"] = [param],
                }
            );
        }
        File.WriteAllBytes(Path.Combine(original, name), Archive(0, 7));
        using (var z = System.IO.Compression.ZipFile.Open(pack, System.IO.Compression.ZipArchiveMode.Create))
            for (byte id = 1; id <= 2; id++)
            {
                using var output = z.CreateEntry("0000-0000-000" + id + "/" + name).Open();
                output.Write(Archive(id, 9));
            }
        var skins = new SharedSkins(new DiscImageService(fs), new GameBaselineStore(), codec);
        skins.Mount(root, xml, "", pack);
        var dir = Directory.GetDirectories(root).Single();
        for (int i = 1; i <= 2; i++)
        {
            var key = i.ToString("x16") + "/" + name;
            Assert.Contains("/hns/skins/" + key, File.ReadAllText(xml));
            var files = codec.TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(dir, key))).Value.Files;
            Assert.Equal(i, files["./driver_model.brres"][31]);
            Assert.Equal(i, files["./kart_model.brres"][31]);
            Assert.Equal(7, files["./param/test.bin"][0]);
        }
        File.Delete(pack);
        skins.Mount(root, xml, "", pack);
        Assert.False(Directory.Exists(dir));
        Assert.DoesNotContain("/hns/skins/", File.ReadAllText(xml));
    }

    [Fact]
    public async Task LocalCourseAndSkinSmoke()
    {
        if (Environment.GetEnvironmentVariable("HNS_LOCAL_DATA") is not string data)
            return;
        paths.RootFolderPath.Returns(temp);
        manager.Mods.Returns([]);
        var root = Directory.CreateDirectory(Path.Combine(temp, "build-win", "hns")).FullName;
        var xml = Path.Combine(root, "hns.xml");
        File.WriteAllText(xml, "<wiidisc><patch id='hns'/><patch id='mystuffhns'><folder external='/hns/My Stuff'/></patch></wiidisc>");
        var stuff = Directory.CreateDirectory(Path.Combine(root, "My Stuff")).FullName;
        const string model = "ma_bike-mr.szs";
        const string course = "beginner_course.szs";
        foreach (var item in new[] { "Course/" + course, "Kart/" + model })
        {
            var target = Path.Combine(temp, "Assets", "DATA", "files", "Race", item);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(data, "Race", item), target);
        }
        var original = Path.Combine(data, "Race", "Course", course);
        File.Copy(original, Path.Combine(stuff, course));
        await Service().Prepare(root, xml, "", Path.Combine(temp, "Patches"));
        File.Copy(Path.Combine(data, "Race", "Course", "farm_course.szs"), Path.Combine(stuff, course), true);
        await Assert.ThrowsAsync<InvalidDataException>(() => Service().Prepare(root, xml, "", Path.Combine(temp, "Patches")));
        string pack = Path.Combine(temp, "pack.zip");
        using (var z = System.IO.Compression.ZipFile.Open(pack, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var output = z.CreateEntry("1234-5678-9012/" + model).Open();
            output.Write(File.ReadAllBytes(Path.Combine(data, "Race", "Kart", model)));
        }
        new SharedSkins(new DiscImageService(fs), new GameBaselineStore(), codec).Mount(root, xml, "", pack);
        Assert.Contains("/hns/skins/0000001cbe991a14/", File.ReadAllText(xml));
    }

    [Fact]
    public async Task SyncModelRoundTrip()
    {
        if (Environment.GetEnvironmentVariable("HNS_LOCAL_DATA") is not string data)
            return;
        var service = new SharedSkins(new DiscImageService(fs), new GameBaselineStore(), codec);
        var root = Directory.CreateDirectory(Path.Combine(temp, "build-win", "hns")).FullName;
        var xml = Path.Combine(root, "hns.xml");
        File.WriteAllText(xml, "<wiidisc><patch id='hns'/></wiidisc>");
        var stuff = Directory.CreateDirectory(Path.Combine(root, "My Stuff")).FullName;
        const string model = "la_bike-rs.szs";
        var assets = Directory.CreateDirectory(Path.Combine(temp, "Assets", "DATA", "files", "Race", "Kart")).FullName;
        var source = Path.Combine(data, "Race", "Kart", model);
        File.Copy(source, Path.Combine(assets, model));
        var target = Path.Combine(stuff, model);
        File.Copy(source, target);
        File.WriteAllText(Path.Combine(stuff, "beginner_course.szs"), "ignored");
        Assert.Empty(service.Export(root, "", default));
        var files = new Dictionary<string, byte[]>(codec.TryDecodeU8Archive(File.ReadAllBytes(source)).Value.Files);
        var driver = files.Keys.Single(x => x.EndsWith("driver_model.brres"));
        files[driver][^1] ^= 1;
        files["./private.txt"] = "secret"u8.ToArray();
        File.WriteAllBytes(target, U8ArchiveBuilder.BuildYaz0(files));
        var pack = service.Export(root, "", default);
        Assert.NotEmpty(pack);
        var path = Path.Combine(temp, "sync.pack");
        File.WriteAllBytes(path, pack);
        service.Parse(
            pack,
            "123456789012",
            (key, name, models) =>
            {
                Assert.Single(models);
                Assert.Equal(files[driver], models["driver_model.brres"]);
            }
        );
        Assert.Throws<InvalidDataException>(() => service.Parse(pack[..^1], "123456789012", (_, _, _) => { }));
        service.Mount(root, xml, "", "absent", [("123456789012", path)]);
        Assert.Contains("/hns/skins/0000001cbe991a14/", File.ReadAllText(xml));
        var http = new FakeCatalog();
        using var client = new System.Net.Http.HttpClient(http) { BaseAddress = new Uri("https://example.invalid/") };
        var cache = Path.Combine(temp, "cache");
        await Assert.ThrowsAsync<InvalidDataException>(() => service.Sync(client, root, "", cache, ["987654321012"], default));
        Assert.Equal(0, http.Writes);
        var peers = await service.Sync(client, root, "", cache, ["123456789012"], default);
        Assert.Equal(pack, http.Payload);
        service.Mount(root, xml, "", "absent", peers);
        Assert.Contains("/stock/" + model, File.ReadAllText(xml));
        await service.Sync(client, root, "", cache, ["123456789012"], default);
        Assert.Equal(1, http.Writes);
        File.Delete(target);
        await service.Sync(client, root, "", cache, ["123456789012"], default);
        Assert.Empty(http.Payload);
        Assert.Equal(2, http.Writes);
        Assert.Empty(service.Export(root, "", default));
        service.Mount(root, xml, "", "absent", []);
        Assert.DoesNotContain("/hns/skins/", File.ReadAllText(xml));
    }

    sealed class FakeCatalog : System.Net.Http.HttpMessageHandler
    {
        public byte[] Payload = [];
        public int Writes;

        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(
            System.Net.Http.HttpRequestMessage req,
            CancellationToken ct
        )
        {
            const string me = "123456789012";
            if (req.Method == System.Net.Http.HttpMethod.Put)
            {
                Writes++;
                Payload = await req.Content!.ReadAsByteArrayAsync(ct);
                return new(System.Net.HttpStatusCode.NoContent);
            }
            var skins = new Dictionary<string, string>();
            if (Payload.Length > 0)
                skins.Add(me, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Payload)).ToLowerInvariant());
            return new(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(
                    new
                    {
                        me,
                        players = new[] { me, "987654321012" },
                        skins,
                    }
                ),
            };
        }
    }

    [Fact]
    public async Task PairOnceWithoutFilesFromPlayer()
    {
        var folder = Directory.CreateDirectory(Path.Combine(temp, "title/00010004/524d4350/data")).FullName;
        var data = new byte[4 * 0x8cc0];
        data[8 + 0x57] = 42;
        data[8 + 0x5f] = 17;
        File.WriteAllBytes(Path.Combine(folder, "rksys.dat"), data);
        var handler = new PairServer();
        using var client = new System.Net.Http.HttpClient(handler) { BaseAddress = new Uri("https://example.invalid/") };
        var device = Path.Combine(temp, "device");
        await SharedSkins.Pair(client, temp, device, default);
        await SharedSkins.Pair(client, temp, device, default);
        Assert.Equal(1, handler.PairCount);
        Assert.Equal(new string('b', 64), client.DefaultRequestHeaders.Authorization!.Parameter);
        File.WriteAllBytes(Path.Combine(folder, "rksys.dat"), new byte[data.Length]);
        await Assert.ThrowsAsync<InvalidDataException>(() => SharedSkins.Pair(client, temp, device, default));
    }

    sealed class PairServer : System.Net.Http.HttpMessageHandler
    {
        public int PairCount;

        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(
            System.Net.Http.HttpRequestMessage req,
            CancellationToken ct
        )
        {
            var nonce = new string('a', 64);
            if (req.RequestUri!.AbsolutePath == "/challenge")
                return new() { Content = new System.Net.Http.StringContent(nonce) };
            if (req.RequestUri!.AbsolutePath == "/catalog")
                return new();
            PairCount++;
            var body = await req.Content!.ReadAsStringAsync(ct);
            var expected = Convert
                .ToHexString(
                    System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes("bozo-skins-v1/" + nonce + "/17/42"))
                )
                .ToLowerInvariant();
            Assert.EndsWith("/" + nonce + "/" + expected, body);
            return new() { Content = new System.Net.Http.StringContent(new string('b', 64)) };
        }
    }
}
