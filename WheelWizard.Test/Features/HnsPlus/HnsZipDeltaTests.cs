using System.IO.Compression;
using System.Security.Cryptography;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public sealed class HnsZipDeltaTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("delta-").FullName;
    private long _fetched;

    public void Dispose() => Directory.Delete(_folder, true);

    private static byte[] Noise(int seed, int length)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    private string Zip(string name, params (string Name, byte[] Data)[] files)
    {
        string path = Path.Combine(_folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (file, data) in files)
        {
            using var entry = zip.CreateEntry(file).Open();
            entry.Write(data);
        }
        return path;
    }

    private HnsZipDelta.Fetch Server(string file) =>
        (from, length, _) =>
        {
            byte[] all = File.ReadAllBytes(file);
            byte[] part = all[(int)from..(int)Math.Min(all.Length, from + length)];
            _fetched += part.Length;
            return Task.FromResult((part, (long)all.Length));
        };

    private static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));

    [Fact]
    public async Task OnlyChangedFilesAreFetched_AndTheResultIsTheSameFile()
    {
        var same = Enumerable.Range(0, 20).Select(i => ($"Tracks/{i}.szs", Noise(i, 400_000))).ToArray();
        string old = Zip("old.zip", [.. same[..10], ("Code.pul", Noise(100, 50_000)), .. same[10..], ("gone.txt", Noise(5, 99))]);
        string next = Zip("next.zip", [("new.txt", Noise(6, 10)), .. same[..10], ("Code.pul", Noise(101, 50_000)), .. same[10..]]);
        string target = Path.Combine(_folder, "result.zip");

        Assert.True(await HnsZipDelta.TryAsync(Server(next), Hash(next), [old], target, null, default));
        Assert.Equal(File.ReadAllBytes(next), File.ReadAllBytes(target));
        Assert.InRange(_fetched, 50_000, 700_000); // of 8 MB, 256 KB are the list of files
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));
    }

    [Fact]
    public async Task ADamagedEarlierZip_NeverGivesADamagedResult()
    {
        var files = Enumerable.Range(0, 8).Select(i => ($"{i}", Noise(i, 300_000))).ToArray();
        string old = Zip("old.zip", files),
            next = Zip("next.zip", [.. files, ("x", Noise(50, 10))]),
            target = Path.Combine(_folder, "result.zip");
        byte[] data = File.ReadAllBytes(old);
        data[150_000] ^= 1;
        File.WriteAllBytes(old, data);

        Assert.False(await HnsZipDelta.TryAsync(Server(next), Hash(next), [old], target, null, default));
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));
    }

    [Fact]
    public async Task NothingInCommon_IsLeftToAFullDownload()
    {
        string old = Zip("old.zip", ("a", Noise(1, 500_000))),
            next = Zip("next.zip", ("a", Noise(2, 900_000)));
        string half = Path.Combine(_folder, "half.zip");
        File.WriteAllBytes(half, File.ReadAllBytes(old)[..1000]);
        string target = Path.Combine(_folder, "result.zip");

        Assert.False(await HnsZipDelta.TryAsync(Server(next), Hash(next), [old, half], target, null, default));
        Assert.False(await HnsZipDelta.TryAsync(Server(next), Hash(next), [], target, null, default));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task AServerWithoutParts_IsLeftToAFullDownload()
    {
        string old = Zip("old.zip", ("a", Noise(1, 500_000)));
        HnsZipDelta.Fetch broken = (_, _, _) => throw new InvalidDataException();
        Assert.False(await HnsZipDelta.TryAsync(broken, Hash(old), [old], Path.Combine(_folder, "r.zip"), null, default));
    }
}
