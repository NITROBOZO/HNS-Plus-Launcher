using System.Buffers.Binary;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WheelWizard.Features.Archives;

namespace WheelWizard.HnsPlus;

public sealed partial class SharedSkins
{
    internal HnsDisc Disc { get; set; } = HnsDisc.Pal;
    internal static string Enabled => Path.Combine(HnsState.Data, HnsState.IsWiiCompiled ? "pc-sync.enabled" : "dolphin-sync.enabled");
    internal static string Device => Enabled + ".device";
    const int MaxPack = 16 * 1024 * 1024;

    internal record Catalog(string Me, string[] Players, Dictionary<string, string> Skins);

    internal static HttpClient Connect()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("https://5c04a5cb.nip.io/bozo-skins/v1/"),
            MaxResponseContentBufferSize = MaxPack,
            Timeout = TimeSpan.FromSeconds(15),
        };
        return client;
    }

    internal static string Authorize(HttpClient client, string device)
    {
        var fields = File.ReadAllText(device).Split('/');
        if (fields.Length != 2 || !Regex.IsMatch(fields[0], @"\A[0-9]{12}\z") || !Regex.IsMatch(fields[1], @"\A[a-f0-9]{64}\z"))
            throw new InvalidDataException("Invalid skin sync registration.");
        client.DefaultRequestHeaders.Remove("X-Bozo-Profile");
        client.DefaultRequestHeaders.Add("X-Bozo-Profile", fields[0]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fields[1]);
        return fields[0];
    }

    internal static async Task Pair(HttpClient client, string nand, string device, CancellationToken ct, int slot = 0, HnsDisc? disc = null)
    {
        var codes = LocalCodes(nand, slot, disc);
        if (File.Exists(device))
        {
            var fc = Authorize(client, device);
            if (!codes.Contains(fc))
                throw new InvalidDataException("Skin sharing is linked to another save. Stop sharing before switching profiles.");
            using var check = await client.GetAsync("catalog", ct);
            if (check.IsSuccessStatusCode)
                return;
            if (check.StatusCode != System.Net.HttpStatusCode.Forbidden)
                check.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Remove("X-Bozo-Profile");
            client.DefaultRequestHeaders.Authorization = null;
        }
        byte[] record = new byte[16];
        for (int i = 0; i < 4; i++)
        {
            if (slot != 0 && slot != i + 1)
                continue;
            using (
                var save = File.Open(
                    Path.Combine(nand, "title", "00010004", (disc ?? HnsDisc.Pal).Title, "data", "rksys.dat"),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite
                )
            )
            {
                save.Position = 8 + i * 0x8cc0 + 0x50;
                save.ReadExactly(record);
            }
            string fc = WheelWizard.WiiManagement.FriendCodes.FriendCode.GetFriendCode(record, 12).Replace("-", "");
            if (!codes.Contains(fc))
                continue;
            ulong uid = BinaryPrimitives.ReadUInt64BigEndian(record) & ((1UL << 43) - 1);
            uint pid = BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(12));
            if (uid == 0)
                continue;
            using var challenge = await client.PostAsync("challenge", null, ct);
            challenge.EnsureSuccessStatusCode();
            var nonce = await challenge.Content.ReadAsStringAsync(ct);
            if (!Regex.IsMatch(nonce, @"\A[a-f0-9]{64}\z"))
                throw new InvalidDataException();
            var proof = Hash(Encoding.ASCII.GetBytes(FormattableString.Invariant($"bozo-skins-v1/{nonce}/{pid}/{uid}")));
            using var content = new StringContent($"{fc}/{nonce}/{proof}");
            using var response = await client.PostAsync("pair", content, ct);
            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                continue;
            response.EnsureSuccessStatusCode();
            string token = await response.Content.ReadAsStringAsync(ct);
            if (!Regex.IsMatch(token, @"\A[a-f0-9]{64}\z"))
                throw new InvalidDataException();
            var tmp = device + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tmp, fc + "/" + token);
                File.Move(tmp, device, true);
            }
            finally
            {
                File.Delete(tmp);
            }
            Authorize(client, device);
            return;
        }
        throw new InvalidDataException("Connect to BOZO WFC once on this network, then relaunch to sync.");
    }

    static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    static readonly string[] Members = ["driver_model.brres", "kart_model.brres"];

    bool Known(string name) =>
        Regex.IsMatch(name, @"\A[a-z0-9_-]{1,48}\.szs\z")
        && index
            .FindCandidates(name, "szs")
            .Any(c => string.Equals(c.RelativePath, "Race/Kart/" + name, StringComparison.OrdinalIgnoreCase));

    static void CheckModel(ReadOnlySpan<byte> model)
    {
        if (
            model.Length is < 32 or > 4194304
            || !model.StartsWith("bres"u8)
            || BinaryPrimitives.ReadUInt16BigEndian(model[4..]) != 0xfeff
            || BinaryPrimitives.ReadUInt32BigEndian(model[8..]) != model.Length
            || !model[16..].StartsWith("root"u8)
        )
            throw new InvalidDataException("Invalid shared BRRES model.");
    }

    Dictionary<string, byte[]> Clean(string root, string iso, string name)
    {
        var path = "Race/Kart/" + name;
        byte[] data;
        if (HnsPulsar.Extracted(root, path) is { } extracted)
            data = File.ReadAllBytes(extracted);
        else
        {
            var read = disc.ReadFile(iso, path);
            if (read.IsFailure)
                throw new InvalidDataException("Cannot read " + path + " from your game.");
            data = read.Value;
        }
        var clean = decoder.TryDecodeU8Archive(data);
        if (clean.IsFailure)
            throw new InvalidDataException("Cannot decode " + path);
        return new(clean.Value.Files);
    }

    internal byte[] Export(string root, string iso, CancellationToken cancel, string? selected = null)
    {
        var paths = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false,
        };
        foreach (var folder in new[] { "My Stuff", "HnsLauncherPatches" })
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir))
                continue;
            foreach (var path in Directory.EnumerateFiles(dir, "*.szs", options))
            {
                cancel.ThrowIfCancellationRequested();
                var name = Path.GetFileName(path).ToLowerInvariant();
                if ((selected == null || name == selected) && Known(name))
                    paths[name] = path;
            }
        }
        using var buffer = new MemoryStream();
        Span<byte> size = stackalloc byte[4];
        int count = 0;
        foreach (var (name, path) in paths)
        {
            cancel.ThrowIfCancellationRequested();
            if (new FileInfo(path).Length is < 16 or > Limit)
                throw new InvalidDataException(name);
            var data = File.ReadAllBytes(path);
            if (data.AsSpan().StartsWith("Yaz0"u8) && BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4)) > Limit)
                throw new InvalidDataException(name);
            var archive = decoder.TryDecodeU8Archive(data);
            if (archive.IsFailure)
                throw new InvalidDataException(name);
            var clean = Clean(root, iso, name);
            for (byte i = 0; i < Members.Length; i++)
            {
                string member = Members[i];
                if (!archive.Value.Files.TryGetValue("./" + member, out var bytes) && !archive.Value.Files.TryGetValue(member, out bytes))
                    continue;
                if (!clean.TryGetValue("./" + member, out var original) && !clean.TryGetValue(member, out original))
                    continue;
                if (bytes.AsSpan().SequenceEqual(original))
                    continue;
                CheckModel(bytes);
                if (++count > 256 || buffer.Length + name.Length + 6 + bytes.Length > MaxPack)
                    throw new InvalidDataException("Skin sharing limit exceeded.");
                buffer.WriteByte((byte)name.Length);
                buffer.Write(Encoding.ASCII.GetBytes(name));
                buffer.WriteByte(i);
                BinaryPrimitives.WriteInt32BigEndian(size, bytes.Length);
                buffer.Write(size);
                buffer.Write(bytes);
            }
        }
        return buffer.ToArray();
    }

    internal void Parse(byte[] data, string fc, Action<string, string, Dictionary<string, byte[]>> apply)
    {
        if (!Regex.IsMatch(fc, @"\A[0-9]{12}\z") || ulong.Parse(fc) == 0 || data.Length is 0 or > MaxPack)
            throw new InvalidDataException();
        using var reader = new BinaryReader(new MemoryStream(data));
        var entries = new Dictionary<string, Dictionary<string, byte[]>>();
        int count = 0;
        while (reader.BaseStream.Position < data.Length)
        {
            string name = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
            int kind = reader.ReadByte();
            int length = BinaryPrimitives.ReverseEndianness(reader.ReadInt32());
            if (!Known(name) || kind >= Members.Length || length is < 32 or > 4194304 || ++count > 256)
                throw new InvalidDataException();
            byte[] body = reader.ReadBytes(length);
            if (body.Length != length)
                throw new InvalidDataException();
            CheckModel(body);
            if (!entries.TryGetValue(name, out var models))
                entries[name] = models = new();
            if (!models.TryAdd(Members[kind], body))
                throw new InvalidDataException();
        }
        foreach (var (name, models) in entries)
            apply($"{ulong.Parse(fc):x16}/{name}", name, models);
    }

    internal string[] OtherPlayers { get; private set; } = [];
    internal HashSet<string> OwnModels { get; } = new();

    internal static HashSet<string> LocalCodes(string nand, int slot = 0, HnsDisc? disc = null)
    {
        var path = Path.Combine(nand, "title", "00010004", (disc ?? HnsDisc.Pal).Title, "data", "rksys.dat");
        var codes = new HashSet<string>();
        using var save = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        byte[] pid = new byte[4];
        for (int i = 0; i < 4; i++)
        {
            if (slot != 0 && i + 1 != slot)
                continue;
            save.Position = 8 + i * 0x8cc0 + 0x5c;
            save.ReadExactly(pid);
            var code = WheelWizard.WiiManagement.FriendCodes.FriendCode.GetFriendCode(pid, 0).Replace("-", "");
            if (code.Length == 12)
                codes.Add(code);
        }
        return codes;
    }

    internal async Task<List<(string Fc, string Path)>> Sync(
        HttpClient client,
        string root,
        string iso,
        string cache,
        HashSet<string> localCodes,
        CancellationToken ct
    )
    {
        var catalog = await client.GetFromJsonAsync<Catalog>("catalog", ct) ?? throw new InvalidDataException();
        if (!Regex.IsMatch(catalog.Me, @"\A[0-9]{12}\z") || catalog.Skins.Count > 64)
            throw new InvalidDataException();
        if (!localCodes.Contains(catalog.Me))
            throw new InvalidDataException("Skin sync is linked to a different game profile.");
        var upload = Export(root, iso, ct);
        if (catalog.Players.Length > 64 || catalog.Players.Any(s => !Regex.IsMatch(s, @"\A[0-9]{12}\z") || ulong.Parse(s) == 0))
            throw new InvalidDataException();
        OtherPlayers = catalog.Players.Where(s => s != catalog.Me).Select(s => ulong.Parse(s).ToString("x16")).ToArray();
        OwnModels.Clear();
        if (upload.Length > 0)
            Parse(upload, catalog.Me, (_, name, _) => OwnModels.Add(name));
        catalog.Skins.Remove(catalog.Me, out var previous);
        if (!catalog.Players.Contains(catalog.Me) || (upload.Length == 0 ? null : Hash(upload)) != previous)
        {
            using var content = new ByteArrayContent(upload);
            using var response = await client.PutAsync("me", content, ct);
            response.EnsureSuccessStatusCode();
        }
        Directory.CreateDirectory(cache);
        var result = new List<(string, string)>();
        long total = 0;
        foreach (var (fc, hash) in catalog.Skins)
        {
            if (!Regex.IsMatch(hash, @"\A[a-f0-9]{64}\z") || !Regex.IsMatch(fc, @"\A[0-9]{12}\z"))
                throw new InvalidDataException();
            var dest = Path.Combine(cache, hash + ".pack");
            if (!File.Exists(dest) || new FileInfo(dest).Length > MaxPack || Hash(File.ReadAllBytes(dest)) != hash)
            {
                using var response = await client.GetAsync(fc, ct);
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(ct);
                if (Hash(bytes) != hash)
                    throw new InvalidDataException("Skin changed during download.");
                Parse(bytes, fc, (_, _, _) => { });
                var tmp = dest + "." + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllBytes(tmp, bytes);
                    File.Move(tmp, dest, true);
                }
                finally
                {
                    File.Delete(tmp);
                }
            }
            if ((total += new FileInfo(dest).Length) > 64 * 1024 * 1024)
                throw new InvalidDataException("Skin cache limit exceeded.");
            result.Add((fc, dest));
        }
        foreach (var old in Directory.EnumerateFiles(cache, "*.pack"))
            if (!catalog.Skins.ContainsValue(Path.GetFileNameWithoutExtension(old)))
                File.Delete(old);
        return result;
    }
}
