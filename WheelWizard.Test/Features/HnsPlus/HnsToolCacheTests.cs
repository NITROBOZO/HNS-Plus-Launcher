using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public sealed class HnsToolCacheTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("hns-tools-").FullName;

    static string Hash(string data) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));

    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public async Task CachedArchiveUsesHashAndReplacesCorruption()
    {
        int calls = 0;
        var asset = new Asset { Sha256 = Hash("bundle") };
        Task Download(string file)
        {
            calls++;
            return File.WriteAllTextAsync(file, "bundle");
        }
        var path = await HnsToolCache.Archive(root, asset, Download, default);
        Assert.True(await HnsToolCache.HasFullArchive(root, asset, default));
        Assert.Equal(path, await HnsToolCache.Archive(root, asset, Download, default));
        Assert.Equal(1, calls);
        File.WriteAllText(path, "broken");
        Assert.False(await HnsToolCache.HasFullArchive(root, asset, default));
        await HnsToolCache.Archive(root, asset, Download, default);
        Assert.Equal(2, calls);
        Assert.Equal("bundle", File.ReadAllText(path));
    }

    [Fact]
    public async Task LegacyRetrySkipsDownloadAndDoesNotDeleteOriginal()
    {
        string old = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "Build-01")).FullName, "setup.zip");
        File.WriteAllText(old, "setup");
        var asset = new Asset { Sha256 = Hash("setup") };
        Assert.True(await HnsToolCache.HasFullArchive(root, asset, default));
        var file = await HnsToolCache.Archive(root, asset, _ => throw new Exception("Unexpected download"), default);
        Assert.Equal("setup", File.ReadAllText(file));
        Assert.True(File.Exists(old));
    }

    [Fact]
    public async Task OnlyVerifiedToolsReusedAndExtractionLeavesThemAlone()
    {
        string old = Path.Combine(root, "Build-01", HnsToolCache.Tools);
        Directory.CreateDirectory(old);
        string file = Path.Combine(old, "compiler");
        File.WriteAllText(file, "verified");
        string tree = Hash("compiler\0" + Hash("verified") + "\n");
        string stage = Path.Combine(root, "Build-02");
        Assert.False(HnsToolCache.TryExisting(root, null, stage, Hash("changed"), default));
        Assert.Throws<OperationCanceledException>(() => HnsToolCache.Reuse(old, stage, tree, new CancellationToken(true)));
        Assert.True(HnsToolCache.TryExisting(root, null, stage, tree, default));
        string archive = Path.Combine(root, "setup.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            zip.CreateEntry(HnsToolCache.Tools + "/compiler");
            zip.CreateEntry("HNS-Plus/Install.ps1");
        }
        await HnsArchiveExtractor.ExtractAsync(archive, stage, reuseTools: true);
        Assert.True(File.Exists(Path.Combine(stage, "HNS-Plus/Install.ps1")));
        File.Delete(file);
        Assert.Equal("verified", File.ReadAllText(Path.Combine(stage, HnsToolCache.Tools, "compiler")));
    }

    [Fact]
    public async Task InvalidDownloadIsNeverCached()
    {
        var asset = new Asset { Sha256 = Hash("expected") };
        await Assert.ThrowsAsync<InvalidDataException>(
            () => HnsToolCache.Archive(root, asset, p => File.WriteAllTextAsync(p, "wrong"), default)
        );
        Assert.Empty(Directory.GetFiles(Path.Combine(root, ".hns-cache")));
    }
}
