using System.Text;
using Testably.Abstractions.Testing;
using WheelWizard.DiscImages;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsDiscTests
{
    [Theory]
    [InlineData("RMCP01", "524d4350", "mkwii")]
    [InlineData("RMCE01", "524d4345", "mkwii-ntsc-u")]
    [InlineData("RMCJ01", "524d434a", "mkwii-ntsc-j")]
    [InlineData("RMCK01", "524d434b", "mkwii-ntsc-k")]
    public void ReadsActualHeaderAndIsolatesSaves(string id, string title, string project)
    {
        var fs = new MockFileSystem();
        fs.Directory.CreateDirectory("/games");
        var data = new byte[0x50000];
        Encoding.ASCII.GetBytes(id).CopyTo(data, 0);
        new byte[] { 0x5D, 0x1C, 0x9E, 0xA3 }.CopyTo(data, 0x18);
        fs.File.WriteAllBytes("/games/unknown.iso", data);
        var disc = HnsDisc.Read(new DiscImageService(fs), "/games/unknown.iso");
        Assert.Equal(title, disc.Title);
        Assert.Equal($"projects/{project}/hns.yml", disc.Profile);
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var sync = new SharedSkins(null!, null!, null!) { Disc = disc };
            var cookie = (byte[])
                typeof(SharedSkins)
                    .GetField("cookie", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .GetValue(sync)!;
            foreach (var other in new[] { "524d4350", "524d4345", "524d434a", "524d434b" })
            {
                string folder = Directory.CreateDirectory(Path.Combine(root.FullName, "title", "00010004", other, "data")).FullName;
                var state = new byte[32];
                cookie.CopyTo(state, 0);
                state[11] = (byte)(other == title ? 3 : 1);
                File.WriteAllBytes(Path.Combine(folder, "hnssync.dat"), state);
            }
            Assert.Equal(3, sync.ActiveSlot(root.FullName));
            var xml = Path.Combine(root.FullName, "mod.xml");
            File.WriteAllText(xml, $"<wiidisc><id game='{id[..4]}'/></wiidisc>");
            disc.CheckXml(xml);
            File.WriteAllText(xml, "<wiidisc><id game='RMC'/></wiidisc>");
            disc.CheckXml(xml);
            foreach (var other in new[] { "RMCX", "RM", "", "RMCP02" })
            {
                File.WriteAllText(xml, $"<wiidisc><id game='{other}'/></wiidisc>");
                Assert.Throws<IOException>(() => disc.CheckXml(xml));
            }
            File.WriteAllText(xml, "<wiidisc><id game='RSBP'/></wiidisc>");
            Assert.Throws<IOException>(() => disc.CheckXml(xml));
            File.WriteAllText(xml, "<wiidisc>");
            Assert.Throws<IOException>(() => disc.CheckXml(xml));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void CrossRegionIncrementalBuildStopsBeforeCopying()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var stage = root.CreateSubdirectory("stage");
            var kit = stage.CreateSubdirectory("HNS-Plus");
            var live = root.CreateSubdirectory("live");
            File.WriteAllText(Path.Combine(kit.FullName, "disc-id.txt"), "RMCJ01");
            File.WriteAllText(Path.Combine(live.FullName, "disc-id.txt"), "RMCE01");
            Assert.Null(HnsIncrementalBuild.Prepare(live.FullName, stage.FullName, CancellationToken.None));
            Assert.Single(kit.GetFileSystemInfos());
            Assert.Single(live.GetFileSystemInfos());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData("RMCX01")]
    [InlineData("RMCE02")]
    [InlineData("RMCE")]
    [InlineData("XXXX01")]
    public void UnknownDiscCannotFallBackToPal(string id) => Assert.Throws<IOException>(() => HnsDisc.Parse(id));

    [Theory]
    [InlineData("RMCE01")]
    [InlineData("RMCJ01")]
    public void RequiresMatchingReleaseAndProject(string id)
    {
        var disc = HnsDisc.Parse(id);
        var feed = new HnsRelease();
        Assert.Same(feed, HnsDisc.Pal.Select(feed));
        Assert.Throws<IOException>(() => disc.Select(feed));
        var target = new HnsRelease
        {
            ModVersion = "214",
            Mod = new Asset { Sha256 = new string('A', 64) },
        };
        feed.Regions = new() { [id] = target };
        Assert.Same(target, disc.Select(feed));
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var dir = root.FullName;
            Assert.Equal(HnsDisc.Pal, HnsDisc.Installed(dir));
            Assert.Throws<IOException>(() => disc.CheckSetup(dir));
            File.WriteAllText(Path.Combine(dir, "disc-id.txt"), id);
            var project = Path.Combine(dir, disc.Profile);
            Directory.CreateDirectory(Path.GetDirectoryName(project)!);
            File.WriteAllText(project, "  game_id: RMCP01");
            Assert.Throws<IOException>(() => disc.CheckSetup(dir));
            File.WriteAllText(project, $"  game_id: {id}");
            disc.CheckSetup(dir);
            Assert.Equal(disc, HnsDisc.ForExecutable(Path.Combine(dir, "build-win", "HNS-Plus.exe")));
            Assert.Throws<IOException>(() => HnsDisc.Pal.CheckSetup(dir));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
