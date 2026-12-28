using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using WheelWizard.Features.Archives;

namespace WheelWizard.HnsPlus;

public sealed partial class SharedSkins
{
    internal record Room(string Me, bool Online, string[] Players, Dictionary<string, string> Skins);

    const int Slots = 192;
    readonly Dictionary<string, int> published = new();
    string folder = "";

    static int Capacity(int i) => i < 160 ? 768 * 1024 : 2 * 1024 * 1024;

    internal static void ClearLive(string root, string xml)
    {
        var doc = XDocument.Load(xml);
        var old = doc.Descendants("file").Where(x => ((string?)x.Attribute("disc"))?.StartsWith("/hns/live/") == true).ToArray();
        if (old.Length == 0)
            return;
        var ids = old.Select(x => ((string?)x.Attribute("external"))?.Split('/').ElementAtOrDefault(2)).Distinct().ToArray();
        old.Remove();
        var tmp = xml + ".live.tmp";
        doc.Save(tmp);
        File.Move(tmp, xml, true);
        foreach (var id in ids)
            if (id != null && Regex.IsMatch(id, "^LiveModels-[0-9a-f]{32}$") && File.Exists(Path.Combine(root, id, ".owned")))
                Directory.Delete(Path.Combine(root, id), true);
    }

    internal void PrepareLive(string root, string xml, bool defaultOn = false)
    {
        var doc = XDocument.Load(xml);
        var patch = doc.Root!.Elements("patch").Single(e => (string?)e.Attribute("id") == "hns");
        var prior = patch.Elements("file").Where(x => ((string?)x.Attribute("disc"))?.StartsWith("/hns/live/") == true).ToArray();
        prior.Remove();
        var id = "LiveModels-" + Guid.NewGuid().ToString("N");
        folder = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
        File.WriteAllText(Path.Combine(folder, ".owned"), "Live models");
        void Add(string name, int size)
        {
            using var f = File.Create(Path.Combine(folder, name));
            f.SetLength(size);
            patch.Add(
                new XElement(
                    "file",
                    new XAttribute("disc", "/hns/live/" + name),
                    new XAttribute("external", "/hns/" + id + "/" + name),
                    new XAttribute("create", "true")
                )
            );
        }
        Add("index.bin", Slots * 64);
        if (defaultOn)
            Add("default.bin", 32);
        Add("status.bin", 96);
        WriteStatus(0, "");
        for (int i = 0; i < Slots; i++)
            Add(i + ".szs", Capacity(i));
        var tmp = xml + "." + id;
        doc.Save(tmp);
        File.Move(tmp, xml, true);
    }

    void WriteIndex()
    {
        var data = new byte[Slots * 64];
        foreach (var (key, slot) in published)
            Encoding.ASCII.GetBytes(key[..^4]).CopyTo(data, slot * 64);
        var dest = Path.Combine(folder, "index.bin");
        File.WriteAllBytes(dest + ".tmp", data);
        File.Move(dest + ".tmp", dest, true);
    }

    Dictionary<string, string> packVersions = new();

    internal void Publish(
        string root,
        string iso,
        string[] peers,
        Dictionary<string, byte[]> packs,
        HashSet<string> local,
        Dictionary<string, string>? selected = null
    )
    {
        var next = new Dictionary<string, int>();
        var used = published.Values.ToHashSet();
        var versions = new Dictionary<string, string>();
        void Add(string key, string name, Dictionary<string, byte[]> models)
        {
            if (key.Length > 51 || next.ContainsKey(key))
                return;
            var files = Clean(root, iso, name);
            foreach (var (member, bytes) in models)
            {
                var target = files.ContainsKey("./" + member) ? "./" + member : member;
                if (!files.ContainsKey(target))
                    throw new InvalidDataException("Model mismatch.");
                files[target] = bytes;
            }
            var body = U8ArchiveBuilder.BuildYaz0(files);
            int slot = Enumerable.Range(0, Slots).FirstOrDefault(i => !used.Contains(i) && body.Length <= Capacity(i), -1);
            if (slot < 0)
                throw new InvalidDataException("Live model capacity reached.");
            var dest = Path.Combine(folder, slot + ".szs");
            using (var f = File.Create(dest + ".tmp"))
            {
                f.Write(body);
                f.SetLength(Capacity(slot));
            }
            File.Move(dest + ".tmp", dest, true);
            used.Add(slot);
            next[key] = slot;
        }
        foreach (var fc in peers)
        {
            var prefix = ulong.Parse(fc).ToString("x16") + "/";
            var version = packs.TryGetValue(fc, out var content) ? Hash(content) : "stock" + selected?.GetValueOrDefault(fc);
            versions[fc] = version;
            if (packVersions.GetValueOrDefault(fc) == version && published.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal)))
            {
                foreach (var row in published.Where(r => r.Key.StartsWith(prefix, StringComparison.Ordinal)))
                    next.Add(row.Key, row.Value);
                continue;
            }
            if (packs.TryGetValue(fc, out var pack))
                Parse(pack, fc, Add);
            foreach (var name in local)
                if (selected == null || selected.GetValueOrDefault(fc) == name)
                    Add($"{ulong.Parse(fc):x16}/{name}", name, new());
        }
        packVersions = versions;
        published.Clear();
        foreach (var row in next)
            published.Add(row.Key, row.Value);
        WriteIndex();
    }

    internal async Task Follow(
        HttpClient http,
        string root,
        string iso,
        string cache,
        string code,
        Action<string> status,
        CancellationToken ct
    )
    {
        Directory.CreateDirectory(cache);
        string? revision = null;
        byte[]? upload = null;
        var local = new HashSet<string>();
        string? previous = null;
        void Show(string line)
        {
            if (previous == line)
                return;
            status(line);
            previous = line;
        }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var room = await http.GetFromJsonAsync<Room>("room", ct) ?? throw new InvalidDataException();
                if (
                    room.Me != code
                    || room.Players.Length > 11
                    || room.Players.Any(fc => !Regex.IsMatch(fc, @"\A[0-9]{12}\z") || fc == code)
                )
                    throw new InvalidDataException();
                if (!room.Online)
                {
                    if (revision != null)
                    {
                        published.Clear();
                        WriteIndex();
                        revision = null;
                    }
                    upload = null;
                    local.Clear();
                    Show("Waiting for BOZO WFC");
                }
                else
                {
                    bool checking = upload == null;
                    bool uploaded = false;
                    long received = 0;
                    if (upload == null)
                    {
                        Show("Checking skins");
                        var data = Export(root, iso, ct);
                        if (data.Length > 0)
                            Parse(data, code, (_, name, _) => local.Add(name));
                        upload = data;
                    }
                    if ((upload.Length == 0 ? null : Hash(upload)) != room.Skins.GetValueOrDefault(code))
                    {
                        Show("Uploading skins");
                        using var content = new ByteArrayContent(upload);
                        using var put = await http.PutAsync("me", content, ct);
                        put.EnsureSuccessStatusCode();
                        uploaded = true;
                        Show(FormattableString.Invariant($"Upload complete {upload.Length / 1048576d:0.00} MiB"));
                    }
                    var signature = string.Join(",", room.Players.Select(fc => fc + "=" + room.Skins.GetValueOrDefault(fc)));
                    bool changed = revision != signature;
                    if (changed)
                    {
                        var packs = new Dictionary<string, byte[]>();
                        long total = 0;
                        foreach (var fc in room.Players)
                        {
                            if (!room.Skins.TryGetValue(fc, out var hash))
                                continue;
                            if (!Regex.IsMatch(hash, @"\A[a-f0-9]{64}\z"))
                                throw new InvalidDataException();
                            var path = Path.Combine(cache, hash + ".pack");
                            byte[]? bytes = File.Exists(path) && new FileInfo(path).Length <= MaxPack ? File.ReadAllBytes(path) : null;
                            if (bytes == null || Hash(bytes) != hash)
                            {
                                if (!uploaded)
                                    Show("Downloading skins");
                                using var response = await http.GetAsync(fc, ct);
                                response.EnsureSuccessStatusCode();
                                bytes = await response.Content.ReadAsByteArrayAsync(ct);
                                received += bytes.Length;
                                if (Hash(bytes) != hash)
                                    throw new InvalidDataException();
                                File.WriteAllBytes(path + ".tmp", bytes);
                                File.Move(path + ".tmp", path, true);
                            }
                            if ((total += bytes.Length) > 64 * 1024 * 1024)
                                throw new InvalidDataException();
                            packs.Add(fc, bytes);
                        }
                        ct.ThrowIfCancellationRequested();
                        Publish(root, iso, room.Players, packs, local);
                        revision = signature;
                    }
                    if (!uploaded)
                    {
                        if (received > 0)
                            Show(FormattableString.Invariant($"Received {received / 1048576d:0.00} MiB"));
                        else if (changed && room.Players.Length > 0)
                            Show("Room skins ready");
                        else if (checking || previous == "Skin sync retrying")
                            Show("Skins up to date");
                    }
                    if (!string.IsNullOrEmpty(previous))
                    {
                        await Task.Delay(3000, ct);
                        if (uploaded && received > 0)
                        {
                            Show(FormattableString.Invariant($"Received {received / 1048576d:0.00} MiB"));
                            await Task.Delay(3000, ct);
                        }
                        Show("");
                        continue;
                    }
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                Show("Skin sync retrying");
            }
            await Task.Delay(3000, ct);
        }
    }

    readonly byte[] cookie = RandomNumberGenerator.GetBytes(8);

    internal void WriteStatus(int slot, string message, int readyTicket = 0, int scan = 0, int counts = 0)
    {
        var bytes = new byte[96];
        cookie.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), slot);
        Encoding.ASCII.GetBytes(message.AsSpan(0, Math.Min(63, message.Length)), bytes.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(76), scan);
        if (scan != 0)
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(80), 0x534B0000 | counts);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(84), 0x484e5303);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(88), readyTicket);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(92), ~readyTicket);
        string path = Path.Combine(folder, "status.bin");
        File.WriteAllBytes(path + ".tmp", bytes);
        File.Move(path + ".tmp", path, true);
    }

    internal static string RuntimeNand(string executable)
    {
        string home = Path.GetDirectoryName(Path.GetFullPath(executable))!;
        string user = Path.Combine(home, "UserData");
        string config = Path.Combine(user, "Config.toml");
        if (File.Exists(config))
        {
            var settings = Tomlyn.Toml.ToModel(File.ReadAllText(config));
            if (
                settings.TryGetValue("paths", out var section)
                && section is Tomlyn.Model.TomlTable paths
                && paths.TryGetValue("nand_root", out var value)
                && value is string path
                && !string.IsNullOrWhiteSpace(path)
            )
                return Path.GetFullPath(path, user);
        }
        return Path.Combine(user, "NAND");
    }

    internal int ActiveSlot(string nand, bool includeOff = false)
    {
        try
        {
            using var file = new FileStream(
                Path.Combine(nand, "title", "00010004", "524d4350", "data", "hnssync.dat"),
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            );
            Span<byte> data = stackalloc byte[32];
            if (file.Length != 32)
                return 0;
            file.ReadExactly(data);
            if (!data[..8].SequenceEqual(cookie))
                return 0;
            int slot = BinaryPrimitives.ReadInt32BigEndian(data[8..]);
            if (includeOff && slot == 0 && data[12..16].SequenceEqual("HNS2"u8))
                return -1;
            return slot is >= 1 and <= 4 ? slot : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    internal void Watch(Process game, string root, string iso, string nand, string enabled, string cache, bool inGame = false)
    {
        _ = Task.Run(async () =>
        {
            int previous = 0;
            CancellationTokenSource? active = null;
            Task run = Task.CompletedTask;
            async Task Start(int slot, CancellationToken ct)
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var code = LocalCodes(nand, slot).SingleOrDefault();
                        if (code == null)
                        {
                            WriteStatus(slot, "Waiting for friend code");
                            await Task.Delay(2000, ct);
                            continue;
                        }
                        var device = enabled + "." + code + ".device";
                        using var http = Connect();
                        var old = enabled + ".device";
                        if (
                            !File.Exists(device)
                            && File.Exists(old)
                            && File.ReadAllText(old).StartsWith(code + "/", StringComparison.Ordinal)
                        )
                            File.Move(old, device);
                        await Pair(http, nand, device, ct, slot);
                        if (http.DefaultRequestHeaders.GetValues("X-Bozo-Profile").Single() != code)
                            throw new InvalidDataException();
                        if (Selection(nand, slot) != null)
                        {
                            int completedTicket = 0,
                                scan = 0,
                                counts = 0;
                            string lastMessage = "";
                            await Demand(
                                http,
                                root,
                                iso,
                                cache,
                                code,
                                () => Selection(nand, slot),
                                msg =>
                                {
                                    ct.ThrowIfCancellationRequested();
                                    WriteStatus(slot, lastMessage = msg, completedTicket, scan, counts);
                                },
                                ct,
                                ticket: () =>
                                {
                                    Selection(nand, slot, out var ticket);
                                    return ticket;
                                },
                                ready: ticket =>
                                {
                                    ct.ThrowIfCancellationRequested();
                                    WriteStatus(slot, lastMessage, ticket, scan, counts);
                                    completedTicket = ticket;
                                },
                                progress: (id, done, total) =>
                                {
                                    ct.ThrowIfCancellationRequested();
                                    scan = id;
                                    counts = Math.Min(done, 255) << 8 | Math.Min(total, 255);
                                    WriteStatus(slot, lastMessage, completedTicket, scan, counts);
                                }
                            );
                            return;
                        }
                        await Follow(
                            http,
                            root,
                            iso,
                            cache,
                            code,
                            message =>
                            {
                                ct.ThrowIfCancellationRequested();
                                WriteStatus(slot, message);
                                Console.WriteLine($"Skin sync L{slot} {message}");
                            },
                            ct
                        );
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested)
                    {
                        Console.WriteLine($"Skin sync L{slot} retry: {e.GetType().Name}");
                        try
                        {
                            WriteStatus(slot, "Skin sync retrying");
                        }
                        catch (IOException) { }
                        await Task.Delay(12000, ct);
                    }
                }
            }
            async Task Stop()
            {
                active?.Cancel();
                try
                {
                    await run;
                }
                catch (OperationCanceledException) { }
                active?.Dispose();
                active = null;
                published.Clear();
                packVersions.Clear();
                try
                {
                    WriteIndex();
                    WriteStatus(0, "");
                }
                catch (IOException) { }
            }
            try
            {
                while (!game.HasExited && (inGame || File.Exists(enabled)))
                {
                    var slot = ActiveSlot(nand, inGame);
                    if (slot < 0 && previous != 0)
                    {
                        await Stop();
                        previous = 0;
                    }
                    else if (slot > 0 && slot != previous)
                    {
                        await Stop();
                        previous = slot;
                        active = new CancellationTokenSource();
                        run = Start(slot, active.Token);
                    }
                    await Task.Delay(500);
                }
            }
            finally
            {
                await Stop();
            }
        });
    }
}
