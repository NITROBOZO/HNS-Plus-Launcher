using System.Security.Cryptography;
using System.Text;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public sealed class HnsToolsSeenTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tools-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string Source => Path.Combine(_folder, "artifacts");
    private string Seen => Path.Combine(_folder, ".hns-cache", "tools-seen.txt");

    private string Fill()
    {
        Directory.CreateDirectory(Path.Combine(Source, "bin"));
        File.WriteAllText(Path.Combine(Source, "a.txt"), "first");
        File.WriteAllText(Path.Combine(Source, "bin/b.txt"), "second");
        string tree = string.Concat(
            new[] { "a.txt", "bin/b.txt" }.Select(n =>
                n + "\0" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Source, n)))) + "\n"
            )
        );
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tree)));
    }

    private bool Reuse(string hash, string stage) => HnsToolCache.Reuse(Source, Path.Combine(_folder, stage), hash, default, Seen);

    [Fact]
    public void VerifiedTools_AreTakenAgainWithoutReadingThem_UntilOneChanges()
    {
        string hash = Fill();
        Assert.True(Reuse(hash, "one"));
        Assert.Equal("second", File.ReadAllText(Path.Combine(_folder, "one", HnsToolCache.Tools, "bin/b.txt")));
        Assert.True(Reuse(hash, "two"));
        // Linked files keep their time, so the next version's folder is known as well.
        string linked = Path.Combine(_folder, "two", HnsToolCache.Tools);
        Assert.True(HnsToolCache.Reuse(linked, Path.Combine(_folder, "three"), hash, default, Seen));

        File.WriteAllText(Path.Combine(Source, "a.txt"), "other");
        File.SetLastWriteTimeUtc(Path.Combine(Source, "a.txt"), DateTime.UtcNow.AddMinutes(1));
        Assert.False(Reuse(hash, "four"));
        Assert.False(Directory.Exists(Path.Combine(_folder, "four", HnsToolCache.Tools)));
    }

    [Fact]
    public void WrongTools_AreNeverRemembered()
    {
        Fill();
        string other = new('A', 64);
        Assert.False(Reuse(other, "one"));
        Assert.False(Reuse(other, "two"));
        Assert.False(File.Exists(Seen));
    }

    [Fact]
    public void Prune_KeepsTheLastTwoSetups_AndNothingElseIsTouched()
    {
        string cache = Directory.CreateDirectory(Path.Combine(_folder, ".hns-cache")).FullName;
        for (int i = 0; i < 4; i++)
        {
            string file = Path.Combine(cache, new string((char)('A' + i), 64) + ".zip");
            File.WriteAllText(file, "");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(i - 10));
        }
        string own = Path.Combine(cache, "mine.zip");
        File.WriteAllText(own, "");
        File.SetLastWriteTimeUtc(own, DateTime.UtcNow.AddDays(-100));
        HnsToolCache.Prune(_folder);
        Assert.Equal(["C", "D", "m"], Directory.GetFiles(cache).Select(f => Path.GetFileName(f)[..1]).Order(StringComparer.Ordinal));
    }
}
