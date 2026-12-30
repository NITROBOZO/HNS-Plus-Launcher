using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using WheelWizard.DiscImages;
using WheelWizard.Features.Archives;
using WheelWizard.Features.Patches;

namespace WheelWizard.HnsPlus;

public sealed partial class SharedSkins(IDiscImageService disc, IGameBaselineStore index, ISzsArchiveDecoder decoder)
{
    public static string Installed => Path.Combine(HnsState.Data, "SharedSkins.zip");
    const string Prefix = "/hns/skins/";
    const int Limit = 8 * 1024 * 1024;

    public void Install(string source)
    {
        Directory.CreateDirectory(HnsState.Data);
        string temporary = Installed + "." + Guid.NewGuid().ToString("N");
        try
        {
            if (new FileInfo(source).Length > 256L * 1024 * 1024)
                throw new InvalidDataException("Skin pack exceeds 256 MiB.");
            File.Copy(source, temporary);
            Read(temporary, null);
            File.Move(temporary, Installed, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    void Read(string file, Action<string, string, Dictionary<string, byte[]>>? apply)
    {
        using var zip = ZipFile.OpenRead(file);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            if (entry.Name.Length == 0)
                continue;
            var parts = entry.FullName.Split('/');
            string code = parts[0].Replace("-", "");
            if (parts.Length != 2 || code.Length != 12 || !code.All(char.IsAsciiDigit) || !ulong.TryParse(code, out var fc) || fc == 0)
                throw new InvalidDataException("Use one folder per friend code, for example 1234-5678-9012/ma_bike-mr.szs.");
            string name = parts[1].ToLowerInvariant();
            if (
                !name.EndsWith(".szs", StringComparison.Ordinal)
                || !index
                    .FindCandidates(name, "szs")
                    .Any(c => string.Equals(c.RelativePath, "Race/Kart/" + name, StringComparison.OrdinalIgnoreCase))
            )
                throw new InvalidDataException("Unknown race model archive " + name);
            string key = $"{fc:x16}/{name}";
            if (!seen.Add(key) || seen.Count > 1024 || entry.Length > Limit || (total += entry.Length) > 256L * 1024 * 1024)
                throw new InvalidDataException("Duplicate or oversized skin pack entry " + name);
            byte[] data = new byte[entry.Length];
            using (var stream = entry.Open())
                stream.ReadExactly(data);
            if (
                data.Length < 16
                || (
                    data.AsSpan().StartsWith("Yaz0"u8) && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4)) > Limit
                )
            )
                throw new InvalidDataException("Invalid model size in " + name);
            var decoded = decoder.TryDecodeU8Archive(data);
            if (decoded.IsFailure)
                throw new InvalidDataException("Invalid model archive " + name);
            var models = new Dictionary<string, byte[]>();
            foreach (var (member, bytes) in decoded.Value.Files)
            {
                var id = member.StartsWith("./", StringComparison.Ordinal) ? member[2..] : member;
                if (id is not ("driver_model.brres" or "kart_model.brres"))
                    continue;
                if (
                    bytes.Length < 16
                    || !bytes.AsSpan().StartsWith("bres"u8)
                    || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(8)) != bytes.Length
                )
                    throw new InvalidDataException("Invalid model header in " + name);
                models.Add(id, bytes);
            }
            if (models.Count == 0)
                throw new InvalidDataException("No driver or vehicle model in " + name);
            apply?.Invoke(key, name, models);
        }
        if (seen.Count == 0)
            throw new InvalidDataException("Empty skin pack.");
    }

    public void Mount(string root, string xml, string iso, string file, List<(string Fc, string Path)>? remote = null)
    {
        var doc = XDocument.Load(xml);
        var patch = doc.Root!.Elements("patch").SingleOrDefault(x => (string?)x.Attribute("id") is "hns" or HnsPulsar.PatchId);
        if (patch == null)
            return;
        string external = (string?)patch.Attribute("id") == HnsPulsar.PatchId ? HnsPulsar.Files : "/hns/";
        var old = patch
            .Elements("file")
            .Where(x => ((string?)x.Attribute("disc"))?.StartsWith(Prefix, StringComparison.Ordinal) == true)
            .ToList();
        bool enabled = remote == null ? File.Exists(file) : remote.Count > 0 || (OwnModels.Count > 0 && OtherPlayers.Length > 0);
        if (!enabled && old.Count == 0)
            return;
        var id = "SharedModels-" + Guid.NewGuid().ToString("N");
        var dir = Path.Combine(root, id);
        var temp = xml + "." + id;
        var previous = old.Select(x => ((string?)x.Attribute("external"))?.Split('/').ElementAtOrDefault(^3)).Distinct().ToArray();
        old.Remove();
        bool committed = false;
        try
        {
            if (enabled)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, ".hns-owned"), "Shared race models");
                var added = new HashSet<string>();
                long mounted = 0;
                void Apply(string key, string name, Dictionary<string, byte[]> models)
                {
                    if (!added.Add(key))
                        return;
                    var files = Clean(root, iso, name);
                    foreach (var (member, bytes) in models)
                    {
                        var target = files.ContainsKey("./" + member) ? "./" + member : member;
                        if (!files.ContainsKey(target))
                            throw new InvalidDataException("Model does not match " + name);
                        files[target] = bytes;
                    }
                    string output = Path.Combine(dir, key);
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    var result = U8ArchiveBuilder.BuildYaz0(files);
                    if (result.Length > Limit || (mounted += result.Length) > 256L * 1024 * 1024)
                        throw new InvalidDataException("Too many shared models.");
                    File.WriteAllBytes(output, result);
                    patch.Add(
                        new XElement(
                            "file",
                            new XAttribute("disc", Prefix + key),
                            new XAttribute("external", external + id + "/" + key),
                            new XAttribute("create", "true")
                        )
                    );
                }
                if (remote != null)
                    foreach (var (fc, path) in remote)
                        Parse(File.ReadAllBytes(path), fc, Apply);
                if (remote == null)
                    Read(file, Apply);
                else
                    foreach (var name in OwnModels)
                    {
                        // A local My Stuff skin would otherwise replace a guest using the stock combo.
                        string relative = "stock/" + name;
                        var output = Path.Combine(dir, relative);
                        foreach (var player in OtherPlayers)
                        {
                            var key = player + "/" + name;
                            if (!added.Add(key))
                                continue;
                            if (!File.Exists(output))
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                                var result = U8ArchiveBuilder.BuildYaz0(Clean(root, iso, name));
                                if (result.Length > Limit || (mounted += result.Length) > 256L * 1024 * 1024)
                                    throw new InvalidDataException("Too many shared models.");
                                File.WriteAllBytes(output, result);
                            }
                            patch.Add(
                                new XElement(
                                    "file",
                                    new XAttribute("disc", Prefix + key),
                                    new XAttribute("external", external + id + "/" + relative),
                                    new XAttribute("create", "true")
                                )
                            );
                        }
                    }
            }
            doc.Save(temp);
            File.Move(temp, xml, true);
            committed = true;
            foreach (var prior in previous)
                if (
                    prior != null
                    && prior.StartsWith("SharedModels-", StringComparison.Ordinal)
                    && Guid.TryParseExact(prior[13..], "N", out _)
                    && File.Exists(Path.Combine(root, prior, ".hns-owned"))
                )
                    Directory.Delete(Path.Combine(root, prior), true);
        }
        finally
        {
            File.Delete(temp);
            if (!committed && Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
