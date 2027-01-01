using System.IO;
using System.Xml.Linq;
using WheelWizard.DiscImages;
using WheelWizard.Features.Archives;
using WheelWizard.Features.Patches;
using WheelWizard.Mods;

namespace WheelWizard.HnsPlus;

// HNS uses Riivolution on both runtimes. Resolve Pulsar's per-member overrides
// before boot, using the player's own disc and the installed HNS overlay.
public sealed class HnsPatches(
    IModsLaunchService mods,
    IDiscImageService disc,
    IGameBaselineStore index,
    ISzsArchiveDecoder decoder,
    IModManager manager,
    IModPaths paths
)
{
    static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    public static string Manual => Path.Combine(HnsState.Data, "Patches");
    public string AudioNotice { get; private set; } = "";

    static bool LooseSound(string path) => Path.GetExtension(path).ToLowerInvariant() is ".brwsd" or ".brbnk" or ".brseq";

    static bool BadSound(Exception ex) =>
        ex
            is InvalidDataException
                or ArgumentException
                or IndexOutOfRangeException
                or OverflowException
                or FormatException
                or KeyNotFoundException;

    internal const string Generated = "HnsLauncherPatches";
    static readonly string[] GameFolders = ["race", "scene", "sound", "demo", "contents", "thp", "boot", "hbm"];

    public async Task Prepare(string root, string xml, string iso, string manual)
    {
        string work = Directory.CreateTempSubdirectory("HnsPatches-").FullName;
        try
        {
            bool pulsar = Path.GetFileName(xml) == "HNSPulsar.xml";
            // An older game does not look into folders. It gets one mod for each character.
            var folders = pulsar && HnsPulsar.ReadsModFolders(root) ? await Task.Run(() => CharacterMods.Find(manager, paths)) : [];
            var apart = folders.Select(f => f.Mod).ToHashSet(Names);
            var result = await mods.PrepareModsForLaunch(
                work,
                include: (mod, file) =>
                    !pulsar
                    || !CharacterMods.IsUseless(file)
                        && !(
                            apart.Contains(mod.Title)
                            && (CharacterMods.Belongs(file) || CharacterMods.IsUnused(Path.Combine(paths.RootFolderPath, mod.Title), file))
                        )
            );
            if (result.IsFailure)
                throw new IOException(result.Error.Message);
            await Task.Run(() => Apply(root, xml, iso, manual, work, folders));
        }
        finally
        {
            Directory.Delete(work, true);
        }
    }

    static IEnumerable<string> Files(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories) : [];

    static int Priority(string path)
    {
        var name = Path.GetFileName(path);
        int dot = name.IndexOf('.');
        if (dot <= 0)
            return 1000;
        int result = 0;
        foreach (var ch in name.AsSpan(0, dot))
        {
            if (!char.IsAsciiDigit(ch))
                return 1000;
            result = Math.Min(1000, result * 10 + ch - '0');
        }
        return result;
    }

    // The drive, from any folder on it that somebody may take for the right one.
    public static string? DriveRoot(string chosen)
    {
        for (var at = new DirectoryInfo(chosen); at != null; at = at.Parent)
            if (HnsPulsar.Complete(at.FullName))
                return at.FullName;
        for (var at = new DirectoryInfo(chosen); at != null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, "riivolution", "HNS-Plus.xml")))
                return at.FullName;
        return null;
    }

    public Task Export(string destination, string iso, string manual)
    {
        // The game itself reads the loose files on the drive, this adds the launcher's.
        if (HnsPulsar.Complete(destination))
            return Prepare(HnsPulsar.Hns(destination), HnsPulsar.Xml(destination), iso, manual);
        string xml = Path.Combine(destination, "riivolution", "HNS-Plus.xml");
        if (
            !File.Exists(xml)
            || !XDocument
                .Load(xml)
                .Descendants("folder")
                .Any(f => (string?)f.Attribute("disc") == "/hns/built" && (string?)f.Attribute("external") == "/hns/" + Generated)
        )
            throw new InvalidDataException("Choose the drive or folder that has HNSPulsar and riivolution in it.");
        return Prepare(Path.Combine(destination, "hns"), xml, iso, manual);
    }

    void Apply(string root, string xml, string iso, string manual, string work, List<CharacterMods.Folder> folders)
    {
        var document = XDocument.Load(xml);
        var built = document.Descendants("folder").FirstOrDefault(f => (string?)f.Attribute("disc") == "/hns/built");
        bool standalone = built != null;
        bool pulsar = (string?)built?.Attribute("external") == HnsPulsar.Files + Generated;
        var patch = standalone
            ? new XElement("patch")
            : document.Root!.Elements("patch").SingleOrDefault(e => (string?)e.Attribute("id") == "mystuffhns")
                ?? throw new InvalidDataException("This HNS Plus installation has no My Stuff patch.");
        var existing = patch.Elements("folder").Where(e => (string?)e.Attribute("external") == "/hns/" + Generated).ToList();
        string output = Path.Combine(root, Generated);
        string staging = output + "-" + Guid.NewGuid().ToString("N");
        string temporary = xml + "." + Guid.NewGuid().ToString("N");
        string previous = staging + ".old";
        Directory.CreateDirectory(staging);
        try
        {
            var sources = (pulsar ? [] : Files(Path.Combine(root, "Patches"))) // the game does its own
                .Concat(Files(manual))
                .OrderBy(p => p, StringComparer.Ordinal)
                .Concat(Files(work).OrderBy(p => p, StringComparer.Ordinal))
                .OrderByDescending(Priority);
            Build(root, iso, staging, sources, manual, standalone, pulsar, folders);
            ValidateCourses(root, iso, staging, Path.Combine(root, pulsar ? "../Tracks" : "Courses"));
            bool active = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Any();
            if (!active && existing.Count == 0 && !File.Exists(Path.Combine(output, ".hns-owned")))
                return;
            existing.Remove();
            if (active)
                patch.Add(new XElement("folder", new XAttribute("external", "/hns/" + Generated), new XAttribute("recursive", "false")));
            if (!standalone)
                document.Save(temporary);
            // A new Pulsar pack has it empty.
            if (Directory.Exists(output) && !Directory.EnumerateFileSystemEntries(output).Any())
                Directory.Delete(output);
            if (Directory.Exists(output))
            {
                if (
                    new DirectoryInfo(output).LinkTarget != null
                    || !File.Exists(Path.Combine(output, ".hns-owned"))
                    || File.ReadAllText(Path.Combine(output, ".hns-owned")) != "Regenerated on Play"
                )
                    throw new IOException("Reserved patch directory already exists. Move it before launching: " + output);
                Directory.Move(output, previous);
            }
            try
            {
                if (active)
                {
                    File.WriteAllText(Path.Combine(staging, ".hns-owned"), "Regenerated on Play");
                    Directory.Move(staging, output);
                }
                if (!standalone)
                    File.Move(temporary, xml, true);
            }
            catch
            {
                if (Directory.Exists(output) && File.Exists(Path.Combine(output, ".hns-owned")))
                    Directory.Delete(output, true);
                if (Directory.Exists(previous))
                    Directory.Move(previous, output);
                throw;
            }
            if (Directory.Exists(previous))
                Directory.Delete(previous, true);
        }
        finally
        {
            File.Delete(temporary);
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
        }
    }

    Dictionary<string, byte[]> Decode(byte[] bytes, string name)
    {
        if (
            bytes.Length >= 8
            && bytes.AsSpan().StartsWith("Yaz0"u8)
            && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(4)) > 64 * 1024 * 1024
        )
            throw new InvalidDataException(name + " exceeds the 64 MiB archive expansion limit.");
        var archive = decoder.TryDecodeU8Archive(bytes);
        if (archive.IsFailure)
            throw new InvalidDataException(name + ": " + archive.Error.Message);
        return new(archive.Value.Files, Names);
    }

    // Compare against a clean source, never Base(), which includes the user's overrides.
    // Validate before committing the generated overlay or starting either runtime.
    void ValidateCourses(string root, string iso, string staging, string originals)
    {
        var courses = Files(originals).Where(p => Names.Equals(Path.GetExtension(p), ".szs")).ToDictionary(p => Path.GetFileName(p), Names);
        foreach (var path in Files(Path.Combine(root, "MyStuff")).Concat(Files(Path.Combine(root, "My Stuff"))).Concat(Files(staging)))
        {
            string name = Path.GetFileName(path);
            if (!Names.Equals(Path.GetExtension(name), ".szs"))
                continue;
            try
            {
                byte[] original;
                if (courses.TryGetValue(name, out var course))
                    original = File.ReadAllBytes(course);
                else
                {
                    var candidate = index
                        .FindCandidates(name, "szs")
                        .FirstOrDefault(c => c.RelativePath.StartsWith("Race/Course/", StringComparison.OrdinalIgnoreCase));
                    if (candidate == null)
                        continue;
                    if (HnsPulsar.Extracted(root, candidate.RelativePath) is { } extracted)
                        original = File.ReadAllBytes(extracted);
                    else
                    {
                        var read = disc.ReadFile(iso, candidate.RelativePath);
                        if (read.IsFailure)
                            throw new InvalidDataException("Cannot read the original course from the game dump.");
                        original = read.Value;
                    }
                }
                var baseline = Physics(original, name);
                if (new FileInfo(path).Length > 32 * 1024 * 1024)
                    throw new InvalidDataException("Course replacement exceeds 32 MiB.");
                var actual = Physics(File.ReadAllBytes(path), name);
                foreach (string key in baseline.Keys.Union(actual.Keys, StringComparer.Ordinal))
                    if (
                        !baseline.TryGetValue(key, out var expected)
                        || !actual.TryGetValue(key, out var data)
                        || !expected.AsSpan().SequenceEqual(data)
                    )
                        throw new InvalidDataException($"Changed, missing or added course data ({key}).");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
            {
                throw new InvalidDataException(
                    $"Cannot launch with {name}. {ex.Message} Remove its My Stuff replacement or disable its patch.",
                    ex
                );
            }
        }
    }

    Dictionary<string, byte[]> Physics(byte[] archive, string name)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (member, bytes) in Decode(archive, name))
        {
            if (!Names.Equals(Path.GetExtension(member), ".kcl") && !Names.Equals(Path.GetExtension(member), ".kmp"))
                continue;
            string key = member.StartsWith("./", StringComparison.Ordinal) ? member[2..] : member;
            if (!result.TryAdd(key, bytes))
                throw new InvalidDataException($"Duplicate course data ({key}).");
        }
        if (!result.ContainsKey("course.kcl") || !result.ContainsKey("course.kmp"))
            throw new InvalidDataException("Missing course.kcl or course.kmp.");
        return result;
    }

    internal static string SmallModels = Path.Combine(HnsState.Data, "SmallModels");

    // The mod's own file is never changed. Each one is made smaller once and kept by its content.
    string? Smaller(string path)
    {
        string name = Path.GetFileName(path);
        if (!ModelShrinker.Handles(name) || new FileInfo(path).Length is < 100 * 1024 or > 16 * 1024 * 1024)
            return null;
        var data = File.ReadAllBytes(path);
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
        string kept = Path.Combine(SmallModels, $"{ModelShrinker.Version}-{hash}{Path.GetExtension(name)}");
        // An empty file says that this one is fine as it is, or cannot be made smaller.
        if (!File.Exists(kept))
        {
            Directory.CreateDirectory(SmallModels);
            string temporary = kept + "." + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(temporary, ModelShrinker.Shrink(name, data, decoder) ?? []);
            File.Move(temporary, kept, true);
        }
        return new FileInfo(kept).Length > 0 ? kept : null;
    }

    void Build(
        string root,
        string iso,
        string staging,
        IEnumerable<string> files,
        string manual,
        bool standalone,
        bool pulsar,
        List<CharacterMods.Folder> folders
    )
    {
        var changes = new Dictionary<string, List<KeyValuePair<string, byte[]>>>(Names);
        var sounds = new List<(string Name, byte[] Bytes)>();
        var skipped = new List<string>();
        AudioNotice = "";
        var whole = new Dictionary<string, string>(Names);
        var local = new Dictionary<string, string>(Names);
        foreach (var folder in new[] { "Courses", "UI", "MyStuff", "My Stuff" })
        foreach (var path in Files(Path.Combine(root, folder)))
            local[Path.GetFileName(path)] = path;

        // The managed XML already mounts "My Stuff". Stage the compact spelling
        // only when there is no corresponding file in that higher-priority folder.
        if (!standalone)
        {
            foreach (var (name, path) in local)
            {
                if (Path.GetExtension(name).ToLowerInvariant() is not (".szs" or ".brstm" or ".brsar"))
                    continue;
                if (path.StartsWith(Path.Combine(root, "MyStuff") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    whole[name] = path;
            }
        }

        void Add(string tag, string member, byte[] bytes)
        {
            if (Names.Equals(tag, "revo_kart"))
            {
                sounds.Add((Path.GetFileName(member), bytes));
                return;
            }
            if (!changes.TryGetValue(tag, out var list))
                changes[tag] = list = [];
            list.Add(new(member, bytes));
        }

        foreach (
            var path in (pulsar ? [] : Files(Path.Combine(root, "MyStuff")).Concat(Files(Path.Combine(root, "My Stuff"))))
                .Where(LooseSound)
                .OrderBy(x => x, StringComparer.Ordinal)
                .Concat(files)
        )
        {
            var name = Path.GetFileName(path);
            if (Names.Equals(name, "Award.szs"))
                throw new InvalidDataException("Convert Award.szs to patches before launching.");
            string[] parts = name.Split('.');
            string ext = parts[^1].ToLowerInvariant();
            // The game puts sounds in place while it plays, no new sound bank is needed.
            if (pulsar && (LooseSound(path) || name.EndsWith(".revo_kart.szs", StringComparison.OrdinalIgnoreCase)))
                whole[name] = path;
            else if (LooseSound(path))
            {
                try
                {
                    Add("revo_kart", name, File.ReadAllBytes(path));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped.Add(name + " - " + ex.Message);
                }
            }
            else if (parts.Length >= 3 && ext == "szs")
            {
                foreach (var (member, bytes) in Decode(File.ReadAllBytes(path), name))
                    Add(parts[^2], member, bytes);
            }
            else if (
                parts.Length >= 3
                && (index.FindCandidates(parts[^1] + ".szs", "szs").Count > 0 || local.ContainsKey(parts[^1] + ".szs"))
            )
            {
                string member = name[..name.LastIndexOf('.')];
                var decoded = new System.Text.StringBuilder();
                while (member.StartsWith('[') && member.IndexOf(']') is int end && end > 1)
                {
                    decoded.Append(member.AsSpan(1, end - 1)).Append('/');
                    member = member[(end + 1)..];
                }
                member = decoded.Append(member).ToString();
                string relative = Path.GetRelativePath(manual, path);
                if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                    relative = Path.GetRelativePath(Path.Combine(root, "Patches"), path);
                if (
                    !Path.IsPathRooted(relative)
                    && !relative.StartsWith("..", StringComparison.Ordinal)
                    && Path.GetDirectoryName(relative) is { Length: > 0 } prefix
                )
                    member = prefix.Replace(Path.DirectorySeparatorChar, '/') + "/" + member;
                Add(parts[^1], member, File.ReadAllBytes(path));
            }
            else if (ext is not ("txt" or "ini" or "md" or "exe" or "dll" or "bat" or "cmd" or "ps1"))
                whole[name] = path;
        }

        byte[] Base(string name)
        {
            if (whole.TryGetValue(name, out var path) || local.TryGetValue(name, out path))
                return File.ReadAllBytes(path);
            foreach (var candidate in index.FindCandidates(name).Select(c => c.RelativePath).Distinct())
            {
                // Managed WiiCompiled builds already extracted the game partition.
                if (HnsPulsar.Extracted(root, candidate) is { } extracted)
                    return File.ReadAllBytes(extracted);
                var read = disc.ReadFile(iso, candidate);
                if (read.IsSuccess)
                    return read.Value;
            }
            throw new InvalidDataException(
                $"Cannot find {name} in HNS Plus or your selected game dump. Check the dump or disable this patch."
            );
        }

        // A large model goes in as it is, with a smaller copy in a folder of its own. The game's
        // setting Smaller Models decides which of the two it loads. It reads My Stuff by itself.
        string small = Path.Combine(staging, "small"),
            mine = Path.Combine(staging, "mine");
        if (pulsar)
        {
            Directory.CreateDirectory(small);
            Directory.CreateDirectory(mine);
            // The game offers the setting when this folder has something in it.
            File.WriteAllText(Path.Combine(small, "about.txt"), "Smaller copies of large models, made by the launcher.");
            foreach (var folder in new[] { "MyStuff", "My Stuff" })
            {
                string top = Path.Combine(root, folder);
                foreach (var path in Files(top))
                {
                    if (CharacterMods.IsUnused(top, path) || Smaller(path) is not { } smaller)
                        continue;
                    // A mod with a folder of its own has its copies in one of the same name.
                    string[] steps = Path.GetRelativePath(top, path).Split(Path.DirectorySeparatorChar);
                    string to =
                        steps.Length > 1 && !(steps.Length > 2 && GameFolders.Contains(steps[0], Names))
                            ? Path.Combine(mine, steps[0])
                            : mine;
                    Directory.CreateDirectory(to);
                    File.Copy(smaller, Path.Combine(to, Path.GetFileName(path)), true);
                }
            }
            foreach (var folder in folders)
            {
                Directory.CreateDirectory(Path.Combine(staging, folder.Name));
                Directory.CreateDirectory(Path.Combine(small, folder.Name));
            }
            Parallel.ForEach(
                folders.SelectMany(f => f.Files, (f, path) => (f.Name, path)),
                file =>
                {
                    // The game compares these in small letters.
                    string name = Path.GetFileName(file.path);
                    if (!LooseSound(name) && !name.EndsWith(".revo_kart.szs", StringComparison.OrdinalIgnoreCase))
                        name = name.ToLowerInvariant().Replace("_bt.", "_BT.");
                    File.Copy(file.path, Path.Combine(staging, file.Name, name), true);
                    if (Smaller(file.path) is { } smaller)
                        File.Copy(smaller, Path.Combine(small, file.Name, name), true);
                }
            );
        }
        Parallel.ForEach(
            whole,
            file =>
            {
                File.Copy(file.Value, Path.Combine(staging, file.Key), true);
                if (pulsar && Smaller(file.Value) is { } smaller)
                    File.Copy(smaller, Path.Combine(small, file.Key), true);
            }
        );
        foreach (var (tag, list) in changes)
        {
            string target = tag + ".szs";
            var original = Base(target);
            var members = Decode(original, target);
            bool dotRoot = members.Count > 0 && members.Keys.All(k => k.StartsWith("./", StringComparison.Ordinal));
            foreach (var (key, bytes) in list)
            {
                bool delete = key.EndsWith(".delete", StringComparison.OrdinalIgnoreCase);
                string member = delete ? key[..^7] : key;
                if (member.StartsWith("./", StringComparison.Ordinal))
                    member = member[2..];
                var matches = members
                    .Keys.Where(k =>
                        Names.Equals(k.StartsWith("./", StringComparison.Ordinal) ? k[2..] : k, member)
                        || (!member.Contains('/') && Names.Equals(Path.GetFileName(k), member))
                    )
                    .ToArray();
                foreach (var match in matches)
                    if (delete)
                        members.Remove(match);
                    else
                        members[match] = bytes;
                if (!delete && matches.Length == 0)
                    members[dotRoot ? "./" + member : member] = bytes;
            }
            var packed = original.AsSpan().StartsWith("Yaz0"u8) ? U8ArchiveBuilder.BuildYaz0(members) : U8ArchiveBuilder.Build(members);
            File.WriteAllBytes(Path.Combine(staging, target), packed);
        }
        if (sounds.Count > 0)
        {
            try
            {
                var bank = Base("revo_kart.brsar");
                var ids = BrsarPatchConverter.ResolveFiles(bank, sounds, skipped.Add);
                if (ids.Count > 0)
                    File.WriteAllBytes(Path.Combine(staging, "revo_kart.brsar"), BrsarPatchConverter.ApplyFiles(bank, ids));
            }
            catch (Exception ex) when (BadSound(ex) || ex is IOException or UnauthorizedAccessException)
            {
                skipped.Add("revo_kart.brsar - " + ex.Message);
            }
        }
        if (skipped.Count > 0)
        {
            AudioNotice = $" Audio warnings ({skipped.Count}). {skipped[0]}";
            foreach (var warning in skipped)
                System.Diagnostics.Trace.TraceWarning(warning);
        }
    }
}
