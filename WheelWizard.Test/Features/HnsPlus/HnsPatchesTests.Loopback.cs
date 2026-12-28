using System.Net.Http;
using System.Xml.Linq;
using WheelWizard.DiscImages;
using WheelWizard.Features.Archives;
using WheelWizard.Features.Patches;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsPatchesTestsLoopback
{
    [Fact]
    public async Task PrivateRoomOnTwoRuntimes()
    {
        if (Environment.GetEnvironmentVariable("HNS_TEST_SKIN_PORT") is not string port)
            return;
        var iso = Environment.GetEnvironmentVariable("HNS_TEST_ISO")!;
        var data = Environment.GetEnvironmentVariable("HNS_LOCAL_DATA")!;
        var dir = Directory.CreateTempSubdirectory("bozo-loopback-");
        try
        {
            const string model = "la_bike-rs.szs";
            var codec = new SzsArchiveDecoder();
            var source = Path.Combine(data, "Race", "Kart", model);
            var baseline = codec.TryDecodeU8Archive(File.ReadAllBytes(source)).Value.Files;
            string driver = baseline.Keys.Single(x => x.EndsWith("driver_model.brres"));
            string kart = baseline.Keys.Single(x => x.EndsWith("kart_model.brres"));
            var pc = Path.Combine(dir.FullName, "build-win", "hns");
            var dolphin = Path.Combine(dir.FullName, "Mod", "hns");
            var assets = Directory.CreateDirectory(Path.Combine(dir.FullName, "Assets", "DATA", "files", "Race", "Kart")).FullName;
            File.Copy(source, Path.Combine(assets, model));
            string Xml(string root) => Path.Combine(root, root == pc ? "hns.xml" : "HNS-Plus.xml");
            string Slot(string root) => Path.Combine(root, root == pc ? "My Stuff" : "HnsLauncherPatches", model);
            foreach (var root in new[] { pc, dolphin })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Slot(root))!);
                File.WriteAllText(Xml(root), "<wiidisc><patch id='hns'/></wiidisc>");
                var save = Directory.CreateDirectory(Path.Combine(root, "title/00010004/524d4350/data")).FullName;
                var bytes = new byte[4 * 0x8cc0];
                bytes[8 + 0x57] = 42;
                bytes[8 + 0x5f] = (byte)(root == pc ? 17 : 18);
                File.WriteAllBytes(Path.Combine(save, "rksys.dat"), bytes);
            }
            byte[] Replace(string root, string member, byte marker)
            {
                var files = new Dictionary<string, byte[]>(baseline);
                var body = files[member].ToArray();
                body[^1] ^= marker;
                files[member] = body;
                File.WriteAllBytes(Slot(root), U8ArchiveBuilder.BuildYaz0(files));
                return body;
            }
            async Task<Dictionary<string, byte[]>?> Play(string root)
            {
                var skins = new SharedSkins(
                    new DiscImageService(new Testably.Abstractions.RealFileSystem()),
                    new GameBaselineStore(),
                    codec
                );
                using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                {
                    BaseAddress = new Uri("http://127.0.0.1:" + int.Parse(port) + "/"),
                };
                http.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");
                await SharedSkins.Pair(http, root, Path.Combine(root, "device"), default);
                var remote = await skins.Sync(http, root, iso, Path.Combine(root, "cache"), SharedSkins.LocalCodes(root), default);
                skins.Mount(root, Xml(root), iso, "absent", remote);
                Assert.InRange(Directory.GetDirectories(root, "SharedModels-*").Length, 0, 1);
                var node = XDocument
                    .Load(Xml(root))
                    .Descendants("file")
                    .SingleOrDefault(x => x.Attribute("disc")!.Value.EndsWith("/" + model));
                if (node == null)
                    return null;
                var other = SharedSkins.LocalCodes(root == pc ? dolphin : pc).Single();
                Assert.Equal($"/hns/skins/{ulong.Parse(other):x16}/{model}", node.Attribute("disc")!.Value);
                var file = Path.Combine(root, node.Attribute("external")!.Value[5..]);
                return new(codec.TryDecodeU8Archive(File.ReadAllBytes(file)).Value.Files);
            }
            var character = Replace(pc, driver, 1);
            var vehicle = Replace(dolphin, kart, 2);
            Assert.Null(await Play(pc));
            Assert.Equal(character, (await Play(dolphin))![driver]);
            var guest = (await Play(pc))!;
            Assert.Equal(vehicle, guest[kart]);
            Assert.Equal(baseline[driver], guest[driver]);
            File.WriteAllText(Directory.GetFiles(Path.Combine(pc, "cache"), "*.pack").Single(), "damaged");
            Assert.Equal(vehicle, (await Play(pc))![kart]);
            character = Replace(pc, driver, 3);
            await Play(pc);
            Assert.Equal(character, (await Play(dolphin))![driver]);
            File.Delete(Slot(pc));
            await Play(pc);
            Assert.Equal(baseline[driver], (await Play(dolphin))![driver]);
            File.Delete(Slot(dolphin));
            Assert.Null(await Play(dolphin));
            Assert.Null(await Play(pc));
            if (Environment.GetEnvironmentVariable("HNS_TEST_MODELS") is string models)
            {
                var files = Directory.GetFiles(models, "*-rs.szs");
                Assert.Equal(12, files.Length);
                foreach (var path in files)
                {
                    string name = Path.GetFileName(path);
                    File.Copy(path, Path.Combine(pc, "My Stuff", name));
                    File.Copy(Path.Combine(data, "Race", "Kart", name), Path.Combine(assets, name), true);
                }
                var second = Environment.GetEnvironmentVariable("HNS_TEST_SECOND_MODELS");
                if (second != null)
                    foreach (var path in Directory.GetFiles(second, "*-rs.szs"))
                        File.Copy(path, Path.Combine(dolphin, "HnsLauncherPatches", Path.GetFileName(path)));
                await Play(pc);
                await Play(dolphin);
                await Play(pc);
                Verify(dolphin, models);
                if (second != null)
                    Verify(pc, second);
                if (second != null)
                {
                    Assert.Equal(model, SharedSkins.ComboName(23, 23));
                    Assert.Equal("ldf_kart-rs.szs", SharedSkins.ComboName(23, 2));
                    Assert.Equal("ma_bike-mr.szs", SharedSkins.ComboName(0, 22));
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                    string selection = "",
                        guestChoice = "";
                    int recheck = 0,
                        revoked = 0;
                    string Cache(string root) => Path.Combine(root, "demand");
                    async Task Monitor(string root)
                    {
                        string Pick() => root == dolphin ? Volatile.Read(ref guestChoice) : Volatile.Read(ref selection);
                        int done = 0,
                            total = 0;
                        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
                        {
                            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
                        };
                        http.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");
                        await SharedSkins.Pair(http, root, Path.Combine(root, "device"), stop.Token);
                        var sync = new SharedSkins(
                            new DiscImageService(new Testably.Abstractions.RealFileSystem()),
                            new GameBaselineStore(),
                            new SzsArchiveDecoder()
                        );
                        sync.PrepareLive(root, Xml(root));
                        try
                        {
                            await sync.Demand(
                                http,
                                root,
                                iso,
                                Cache(root),
                                SharedSkins.LocalCodes(root).Single(),
                                Pick,
                                _ => { },
                                stop.Token,
                                80,
                                ticket: () =>
                                    Pick() switch
                                    {
                                        "" => 0,
                                        model => 41 + Volatile.Read(ref recheck),
                                        _ => 42,
                                    },
                                ready: id =>
                                {
                                    if (id == 0 && root == pc)
                                        Interlocked.Increment(ref revoked);
                                    sync.WriteStatus(1, "", id, id, done << 8 | total);
                                },
                                progress: (_, received, expectedCount) =>
                                {
                                    done = received;
                                    total = expectedCount;
                                }
                            );
                        }
                        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                    }
                    var pair = Task.WhenAll(Monitor(pc), Monitor(dolphin));
                    try
                    {
                        await Task.Delay(350);
                        foreach (var root in new[] { pc, dolphin })
                            Assert.Empty(Directory.GetFiles(Cache(root), "*.pack"));
                        foreach (var combo in new[] { model, "lb_bike-rs.szs", model })
                        {
                            Volatile.Write(ref selection, combo);
                            Volatile.Write(ref guestChoice, combo);
                            foreach (var root in new[] { pc, dolphin })
                            {
                                string other = root == pc ? dolphin : pc;
                                var expected = codec
                                    .TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(root == pc ? second : models, combo)))
                                    .Value.Files;
                                string key = $"{ulong.Parse(SharedSkins.LocalCodes(other).Single()):x16}/{combo[..^4]}";
                                string mount = Directory.GetDirectories(root, "LiveModels-*").Single();
                                while (true)
                                {
                                    if (pair.IsCompleted)
                                        await pair;
                                    await Task.Delay(60, stop.Token);
                                    var rows = File.ReadAllBytes(Path.Combine(mount, "index.bin"));
                                    var slots = Enumerable.Range(0, 192).Where(i => rows[i * 64] != 0).ToArray();
                                    if (
                                        slots.Length != 1
                                        || System.Text.Encoding.ASCII.GetString(rows, slots[0] * 64, 64).TrimEnd((char)0) != key
                                    )
                                        continue;
                                    var voteStatus = File.ReadAllBytes(Path.Combine(mount, "status.bin"));
                                    int ticket = combo == model ? 41 : 42;
                                    if (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(voteStatus.AsSpan(88)) != ticket)
                                        continue;
                                    Assert.Equal(~ticket, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(voteStatus.AsSpan(92)));
                                    Assert.Equal(
                                        0x484e5303,
                                        System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(voteStatus.AsSpan(84))
                                    );
                                    var actual = codec
                                        .TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(mount, slots[0] + ".szs")))
                                        .Value.Files;
                                    if (
                                        new[] { driver, kart }.All(member =>
                                            actual
                                                .Single(x => x.Key.EndsWith(Path.GetFileName(member)))
                                                .Value.SequenceEqual(expected.Single(x => x.Key.EndsWith(Path.GetFileName(member))).Value)
                                        )
                                    )
                                        break;
                                }
                            }
                        }
                        // The PC has already voted. Only Dolphin changes combo.
                        int before = Volatile.Read(ref revoked);
                        Volatile.Write(ref guestChoice, "lb_bike-rs.szs");
                        string liveDir = Directory.GetDirectories(pc, "LiveModels-*").Single();
                        while (true)
                        {
                            if (pair.IsCompleted)
                                await pair;
                            await Task.Delay(60, stop.Token);
                            var lateStatus = File.ReadAllBytes(Path.Combine(liveDir, "status.bin"));
                            int ack = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(lateStatus.AsSpan(88));
                            if (Volatile.Read(ref revoked) <= before || lateStatus[83] < 4 || lateStatus[82] != lateStatus[83])
                                continue;
                            if (ack == 41)
                                Volatile.Write(ref recheck, 10);
                            if (ack == 51)
                                break;
                        }
                        foreach (var root in new[] { pc, dolphin })
                            Assert.Equal(2, Directory.GetFiles(Cache(root), "*.pack").Length);
                    }
                    finally
                    {
                        stop.Cancel();
                        await pair;
                        foreach (var root in new[] { pc, dolphin })
                            SharedSkins.ClearLive(root, Xml(root));
                    }
                }
                var live = new SharedSkins(
                    new DiscImageService(new Testably.Abstractions.RealFileSystem()),
                    new GameBaselineStore(),
                    codec
                );
                live.Mount(pc, Xml(pc), iso, "absent", []);
                live.PrepareLive(pc, Xml(pc));
                var directory = Directory.GetDirectories(pc, "LiveModels-*").Single();
                var status = Path.Combine(directory, "status.bin");
                var licensePath = Path.Combine(pc, "title/00010004/524d4350/data/hnssync.dat");
                var savePath = Path.Combine(pc, "title/00010004/524d4350/data/rksys.dat");
                var original = File.ReadAllBytes(savePath);
                var licenses = original.ToArray();
                for (int i = 1; i <= 4; i++)
                    licenses[8 + (i - 1) * 0x8cc0 + 0x5f] = (byte)(i + 16);
                File.WriteAllBytes(savePath, licenses);
                Assert.Equal(4, SharedSkins.LocalCodes(pc).Count);
                var announcement = new byte[32];
                foreach (int i in new[] { 1, 3, 4, 2, 1 })
                {
                    live.WriteStatus(i, "Uploading");
                    var line = File.ReadAllBytes(status);
                    Assert.Equal(96, line.Length);
                    Assert.Equal(i, line[11]);
                    Assert.Equal("Uploading", System.Text.Encoding.ASCII.GetString(line, 12, 9));
                    Array.Copy(line, announcement, 12);
                    File.WriteAllBytes(licensePath, announcement);
                    Assert.Equal(i, live.ActiveSlot(pc));
                    var id = SharedSkins.LocalCodes(pc, i).Single();
                    Assert.Equal((uint)(i + 16), (uint)ulong.Parse(id));
                }
                announcement[0] ^= 1;
                File.WriteAllBytes(licensePath, announcement);
                Assert.Equal(0, live.ActiveSlot(pc));
                File.WriteAllBytes(savePath, original);
                Assert.Empty(SharedSkins.LocalCodes(pc, 4));
                var messages = new List<string>();
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35)))
                using (var simulated = new HttpClient(new UploadRoom(timeout)) { BaseAddress = new Uri("http://127.0.0.1/") })
                {
                    try
                    {
                        await live.Follow(
                            simulated,
                            pc,
                            iso,
                            Path.Combine(dir.FullName, "label-cache"),
                            "123456789012",
                            msg =>
                            {
                                messages.Add(msg);
                                live.WriteStatus(1, msg);
                            },
                            timeout.Token
                        );
                    }
                    catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
                }
                Assert.Contains(messages, line => line.StartsWith("Upload complete ") && line.EndsWith(" MiB") && !line.Contains('?'));
                Assert.Equal("", messages.Last());
                Assert.Single(messages.Where(m => m == ""));
                var cleared = File.ReadAllBytes(status);
                Assert.All(cleared.Skip(12).Take(72), b => Assert.Equal(0, b));
                Assert.Equal(0x484e5303, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(cleared.AsSpan(84)));
                Assert.Equal(0, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(cleared.AsSpan(88)));
                Assert.Equal(-1, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(cleared.AsSpan(92)));
                var map = Path.Combine(directory, "index.bin");
                Assert.All(File.ReadAllBytes(map), b => Assert.Equal(0, b));
                var peer = SharedSkins.LocalCodes(dolphin).Single();
                var incoming = live.Export(dolphin, iso, default);
                if (second != null)
                {
                    live.Publish(pc, iso, [peer], new() { [peer] = incoming }, []);
                    var rows = File.ReadAllBytes(map);
                    Assert.Equal(12, Enumerable.Range(0, 192).Count(j => rows[64 * j] != 0));
                    int pos = Enumerable
                        .Range(0, 192)
                        .Single(j => System.Text.Encoding.ASCII.GetString(rows, j * 64, 64).TrimEnd((char)0).EndsWith("/la_bike-rs"));
                    var body = codec.TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(directory, pos + ".szs"))).Value.Files;
                    var expected = codec.TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(second, model))).Value.Files;
                    Assert.Equal(expected.Single(x => x.Key.EndsWith("driver_model.brres")).Value, body[driver]);
                    live.Publish(pc, iso, [], new(), []);
                    Assert.All(File.ReadAllBytes(map), b => Assert.Equal(0, b));
                }
                SharedSkins.ClearLive(pc, Xml(pc));
                Assert.False(Directory.Exists(directory));
                void Verify(string receiver, string expectedFolder)
                {
                    var mounts = XDocument.Load(Xml(receiver)).Descendants("file").ToArray();
                    Assert.Equal(files.Length, mounts.Length);
                    foreach (var entry in mounts)
                    {
                        var name = Path.GetFileName(entry.Attribute("disc")!.Value);
                        var path = Path.Combine(receiver, entry.Attribute("external")!.Value[5..]);
                        var installed = codec.TryDecodeU8Archive(File.ReadAllBytes(path)).Value.Files;
                        var baselineForSlot = codec.TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(assets, name))).Value.Files;
                        var expected = codec.TryDecodeU8Archive(File.ReadAllBytes(Path.Combine(expectedFolder, name))).Value.Files;
                        Assert.Equal(expected.Single(x => x.Key.TrimStart('.', '/') == "driver_model.brres").Value, installed[driver]);
                        Assert.Equal(
                            expected.FirstOrDefault(x => x.Key.TrimStart('.', '/') == "kart_model.brres").Value
                                ?? baselineForSlot.Single(x => x.Key.EndsWith("kart_model.brres")).Value,
                            installed[kart]
                        );
                    }
                }
            }
        }
        finally
        {
            dir.Delete(true);
        }
    }

    sealed class UploadRoom(CancellationTokenSource stop) : HttpMessageHandler
    {
        string skins = "{}";
        int polls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var response = new HttpResponseMessage();
            if (req.Method == HttpMethod.Get)
            {
                if (++polls == 3)
                    stop.Cancel();
                response.Content = new StringContent("""{"me":"123456789012","online":true,"players":[],"skins":""" + skins + "}");
            }
            else if (req.Method == HttpMethod.Put)
            {
                var hash = System.Security.Cryptography.SHA256.HashData(await req.Content!.ReadAsByteArrayAsync(ct));
                skins = "{\"123456789012\":\"" + Convert.ToHexStringLower(hash) + "\"}";
            }
            return response;
        }
    }
}
