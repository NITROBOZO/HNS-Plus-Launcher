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

    HnsPatches Service() => new(new ModsLaunchService(manager, fs, paths), new DiscImageService(fs), new GameBaselineStore(), codec);

    public void Dispose() => Directory.Delete(temp, true);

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
        if (Environment.GetEnvironmentVariable("HNS_TEST_VOICES") is not string voices) return;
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
        manager.Mods.Returns([new Mod { Title = "VoicePack", IsEnabled = true, Priority = 1 }]);
        await Service().Prepare(root, xml, "", Path.Combine(temp, "Patches"));
        var output = File.ReadAllBytes(Path.Combine(root, "HnsLauncherPatches", "revo_kart.brsar"));
        Assert.Contains("HnsLauncherPatches", File.ReadAllText(xml));
        File.WriteAllBytes(Path.Combine(Environment.GetEnvironmentVariable("HNS_TEST_OUTPUT")!, Path.GetFileName(xml)+".brsar"),output);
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
}
