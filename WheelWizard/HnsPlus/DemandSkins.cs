using System.Buffers.Binary;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace WheelWizard.HnsPlus;

public sealed partial class SharedSkins
{
    internal record Choice(string Name, string? Hash);

    internal record DemandRoom(string Me, bool Online, string[] Players, Dictionary<string, Choice> Choices);

    // PAL character and vehicle tables. The standard vehicles use "df".
    static readonly string[] Drivers = "mr bpc wl kp bds ka bmr lg ko dk ys wr blg kk nk ds pc ca dd kt jr bk fk rs".Split(' ');
    static readonly string[] Variants = ["df", "a", "b", "c", "d", "e"];

    internal static string ComboName(int driver, int vehicle)
    {
        if ((uint)driver >= 42 || (uint)vehicle >= 36)
            return "";
        var id = driver < 24 ? Drivers[driver] : $"{"sml"[(driver - 24) / 6]}{"abc"[driver % 6 / 2]}_mii_{(driver % 2 == 0 ? "m" : "f")}";
        return $"{"sml"[vehicle % 3]}{Variants[vehicle % 18 / 3]}_{(vehicle < 18 ? "kart" : "bike")}-{id}.szs";
    }

    internal string? Selection(string nand, int slot) => Selection(nand, slot, out _);

    internal string? Selection(string nand, int slot, out int ticket)
    {
        ticket = 0;
        try
        {
            using var file = new FileStream(
                Path.Combine(nand, "title", "00010004", Disc.Title, "data", "hnssync.dat"),
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            );
            Span<byte> data = stackalloc byte[32];
            file.ReadExactly(data);
            if (
                !data[..8].SequenceEqual(cookie)
                || BinaryPrimitives.ReadInt32BigEndian(data[8..]) != slot
                || BinaryPrimitives.ReadInt32BigEndian(data[12..]) != 0x484e5302
            )
                return null;
            int value = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
            if (BinaryPrimitives.ReadInt32BigEndian(data[20..]) != ~value)
                return null;
            int serial = BinaryPrimitives.ReadInt32BigEndian(data[24..]);
            if (serial != 0 && BinaryPrimitives.ReadInt32BigEndian(data[28..]) == ~serial)
                ticket = serial;
            return value >> 16 == 1 ? ComboName(data[18], data[19]) : "";
        }
        catch (IOException)
        {
            return null;
        }
    }

    internal async Task Demand(
        HttpClient http,
        string root,
        string iso,
        string cache,
        string code,
        Func<string?> selection,
        Action<string> status,
        CancellationToken ct,
        int pollMs = 900,
        Func<int>? ticket = null,
        Action<int>? ready = null,
        Action<int, int, int>? progress = null
    )
    {
        Directory.CreateDirectory(cache);
        string? active = null,
            revision = null;
        byte[] outgoing = [];
        string? hash = null;
        long expires = 0,
            deadline = 0;
        var packs = new Dictionary<string, byte[]>();
        void Report(string message)
        {
            status(message);
            expires = message.Length == 0 ? 0 : Environment.TickCount64 + 3000;
        }
        bool reset = true;
        int completed = 0,
            activeTicket = 0,
            downloaded = 0;
        void Invalidate()
        {
            if (completed != 0)
                ready?.Invoke(0);
            completed = 0;
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (expires != 0 && Environment.TickCount64 >= expires)
                    Report("");
                int serial = ticket?.Invoke() ?? 0;
                string? name = selection();
                if (name == null)
                {
                    await Task.Delay(250, ct);
                    continue;
                }
                if (activeTicket != serial)
                {
                    Invalidate();
                    activeTicket = serial;
                    deadline = Environment.TickCount64 + 90000;
                    revision = null;
                }
                if (active == name && Environment.TickCount64 >= deadline)
                {
                    await Task.Delay(pollMs, ct);
                    continue;
                }
                var room = await http.GetFromJsonAsync<DemandRoom>("demand", ct) ?? throw new InvalidDataException();
                if (
                    room.Me != code
                    || room.Players.Length > 11
                    || room.Players.Any(fc => !Regex.IsMatch(fc, @"\A[0-9]{12}\z") || fc == code)
                )
                    throw new InvalidDataException();
                if (!room.Online || name == "" || room.Players.Length == 0)
                {
                    Invalidate();
                    downloaded = 0;
                    if (reset || active != null)
                    {
                        if (room.Choices.ContainsKey(code))
                            (await http.DeleteAsync("demand", ct)).EnsureSuccessStatusCode().Dispose();
                        Publish(root, iso, [], new(), new());
                        reset = false;
                        active = revision = null;
                        outgoing = [];
                        packs.Clear();
                        Report("");
                    }
                    await Task.Delay(pollMs, ct);
                    continue;
                }

                if (active != name)
                {
                    Invalidate();
                    outgoing = Export(root, iso, ct, name);
                    hash = outgoing.Length == 0 ? null : Hash(outgoing);
                    active = name;
                    deadline = Environment.TickCount64 + 90000;
                    revision = null;
                }
                if (selection() != name)
                    continue;
                if (room.Choices.GetValueOrDefault(code) != new Choice(name, hash))
                {
                    using var body = new ByteArrayContent(outgoing);
                    using var response = await http.PutAsync("demand/" + name, body, ct);
                    response.EnsureSuccessStatusCode();
                    if (hash != null)
                        Report(FormattableString.Invariant($"Upload complete {outgoing.Length / 1048576d:0.00} MiB"));
                }
                var peers = room.Players.Where(room.Choices.ContainsKey).Order().ToArray();
                var signature = string.Join(",", peers.Select(fc => fc + "=" + room.Choices[fc]));
                if (peers.Length != room.Players.Length)
                    Invalidate();
                if (revision != signature)
                {
                    Invalidate();
                    revision = null;
                    var selected = new Dictionary<string, string>();
                    foreach (var old in packs.Keys.ToArray())
                        if (!peers.Contains(old) || Hash(packs[old]) != room.Choices[old].Hash)
                            packs.Remove(old);
                    int expected = downloaded + peers.Count(fc => room.Choices[fc].Hash != null && !packs.ContainsKey(fc));
                    progress?.Invoke(serial, downloaded, expected);
                    long received = 0,
                        total = packs.Values.Sum(x => (long)x.Length);
                    foreach (var fc in peers)
                    {
                        var choice = room.Choices[fc];
                        if (Known(choice.Name))
                            selected[fc] = choice.Name;
                    }
                    // Pre-mount stock for players using the same combo as a local override.
                    var stock = selected.Values.ToHashSet();
                    Publish(root, iso, peers, packs, stock, selected);
                    foreach (var fc in peers)
                    {
                        if (selection() != name)
                            break;
                        if (
                            packs.ContainsKey(fc)
                            || !selected.ContainsKey(fc)
                            || room.Choices[fc].Hash is not string key
                            || !Regex.IsMatch(key, @"\A[a-f0-9]{64}\z")
                        )
                            continue;
                        var file = Path.Combine(cache, key + ".pack");
                        byte[]? bytes = File.Exists(file) && new FileInfo(file).Length <= 8390000 ? File.ReadAllBytes(file) : null;
                        if (bytes == null || Hash(bytes) != key)
                        {
                            using var get = await http.GetAsync($"demand/{fc}/{key}", ct);
                            if (!get.IsSuccessStatusCode)
                                continue;
                            bytes = await get.Content.ReadAsByteArrayAsync(ct);
                            if (bytes.Length > 8390000 || Hash(bytes) != key)
                                continue;
                            received += bytes.Length;
                        }
                        if ((total += bytes.Length) > 32 * 1024 * 1024)
                            break;
                        try
                        {
                            Parse(
                                bytes,
                                fc,
                                (_, archive, _) =>
                                {
                                    if (archive != selected[fc])
                                        throw new InvalidDataException();
                                }
                            );
                            if (!File.Exists(file) || Hash(File.ReadAllBytes(file)) != key)
                            {
                                File.WriteAllBytes(file + ".tmp", bytes);
                                File.Move(file + ".tmp", file, true);
                            }
                            packs[fc] = bytes;
                            if (selection() != name)
                                break;
                            Publish(root, iso, peers, packs, stock, selected);
                            downloaded++;
                            progress?.Invoke(serial, downloaded, expected);
                        }
                        catch (InvalidDataException)
                        {
                            packs.Remove(fc);
                        }
                    }
                    if (selection() == name && peers.All(fc => room.Choices[fc].Hash == null || packs.ContainsKey(fc)))
                        revision = signature;
                    if (received > 0 && expires == 0)
                        Report(FormattableString.Invariant($"Received {received / 1048576d:0.00} MiB"));
                }
                // Acknowledgements follow the last successful index write, including
                // stock choices. Missing peers must never count as ready.
                if (
                    serial != 0
                    && completed != serial
                    && revision == signature
                    && peers.Length == room.Players.Length
                    && peers.All(selectedFc => Known(room.Choices[selectedFc].Name))
                    && selection() == name
                    && ticket?.Invoke() == serial
                )
                {
                    ct.ThrowIfCancellationRequested();
                    ready?.Invoke(serial);
                    completed = serial;
                }
            }
            catch (Exception e)
                when (!ct.IsCancellationRequested
                    && e is IOException or HttpRequestException or InvalidDataException or TaskCanceledException
                )
            {
                if (expires == 0)
                    Report("Skin sync retrying");
            }
            await Task.Delay(pollMs, ct);
        }
    }
}
