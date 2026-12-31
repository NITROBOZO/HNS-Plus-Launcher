using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Text.RegularExpressions;
using WheelWizard.Features.Archives;

namespace WheelWizard.HnsPlus;

// Makes character models small enough to share. A Wii keeps the models of twelve players in
// memory, so the game takes no more than 448 KB from each. First goes what nobody sees:
// textures no material uses and numbers more precise than the console draws. Only then
// textures get smaller and small triangles are joined. A model that fits is left alone.
public static partial class ModelShrinker
{
    // Limits of the game, see maxPack and maxArchive in Skins.hpp of the mod, with some room.
    const int Shared = 440 * 1024,
        Unpacked = 505 * 1024,
        Menu = 120 * 1024;

    [GeneratedRegex(@"^[sml](?:[a-e]|df)_(?:kart|bike)(?:_blue|_red)?-[a-z0-9_-]+\.szs$", RegexOptions.IgnoreCase)]
    private static partial Regex RaceName();

    [GeneratedRegex(@"^[a-z]{2,3}(?:-\d+)?(?:_menu)?\.brres$", RegexOptions.IgnoreCase)]
    private static partial Regex MenuName();

    public const int Version = 1; // of the result, for the copies that are kept

    public static bool Handles(string name) => RaceName().IsMatch(name) || MenuName().IsMatch(name);

    // The smaller file, or nothing if it is small enough or cannot be changed.
    public static byte[]? Shrink(string name, byte[] file, ISzsArchiveDecoder decoder)
    {
        try
        {
            if (MenuName().IsMatch(name))
                return file.Length <= 200 * 1024 ? null : Model(file, Menu);
            var archive = decoder.TryDecodeU8Archive(file);
            if (!RaceName().IsMatch(name) || archive.IsFailure)
                return null;
            var files = new Dictionary<string, byte[]>(archive.Value.Files);
            string? Key(string member) =>
                files.Keys.SingleOrDefault(k => (k.StartsWith("./", StringComparison.Ordinal) ? k[2..] : k) == member);
            if (Key("driver_model.brres") is not { } driver || Key("kart_model.brres") is not { } kart)
                return null;
            int rest = files.Where(f => f.Key != driver && f.Key != kart).Sum(f => (f.Value.Length + 31) & ~31) + 1024;
            int allowed = Math.Min(Shared, Unpacked - rest);
            if (files[driver].Length + files[kart].Length <= allowed)
                return null;
            // The larger one gives way first.
            foreach (var key in new[] { driver, kart }.OrderByDescending(k => files[k].Length).ToArray())
            {
                int others = files[driver].Length + files[kart].Length - files[key].Length;
                files[key] = Model(files[key], Math.Max(100 * 1024, allowed - others)) ?? files[key];
            }
            if (files[driver].Length + files[kart].Length > allowed)
                return null;
            var packed = U8ArchiveBuilder.BuildYaz0(files);
            return packed.Length <= Shared ? packed : null;
        }
        // An unusual model keeps working as it is, only without being shared.
        catch (Exception ex)
            when (ex
                    is InvalidDataException
                        or ArgumentException
                        or IndexOutOfRangeException
                        or KeyNotFoundException
                        or OverflowException
                        or InvalidOperationException
            )
        {
            System.Diagnostics.Trace.TraceWarning($"{name} was not made smaller. {ex.Message}");
            return null;
        }
    }

    // The gentlest step that is small enough.
    internal static byte[]? Model(byte[] file, int size)
    {
        (double Triangles, int Texture)[] steps =
        [
            (1, 1024),
            (1, 512),
            (1, 256),
            (.9, 256),
            (.8, 256),
            (.7, 256),
            (.6, 256),
            (.55, 256),
            (.5, 256),
            (.6, 128),
            (.55, 128),
            (.5, 128),
            (.45, 128),
            (.4, 128),
            (.35, 128),
            (.3, 128),
            (.25, 128),
            (.2, 128),
            (.2, 64),
            (.15, 64),
            (.12, 64),
            (.1, 64),
            (.08, 64),
        ];
        foreach (var (triangles, texture) in steps)
        {
            var result = new Brres(file).Rebuild(triangles, texture);
            if (result.Length <= size)
                return result;
        }
        return null;
    }

    static uint U32(byte[] d, int at) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at));

    static int I32(byte[] d, int at) => BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(at));

    static int U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at));

    static float Real(byte[] d, int at) => BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(at));

    static void Put32(byte[] d, int at, int v) => BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(at), v);

    static void Put16(byte[] d, int at, int v) => BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(at), checked((ushort)v));

    static bool Is(byte[] d, int at, string tag) => at >= 0 && at + 4 <= d.Length && tag.Select((c, i) => d[at + i] == c).All(x => x);

    // A model file is full of distances. Pieces of it are replaced by shorter ones, the rest
    // stays byte for byte, and every distance between two pieces is written again.
    sealed class Brres
    {
        readonly byte[] file;
        readonly SortedDictionary<int, (int End, byte[] Data)> replaced = [];
        readonly List<(int Field, int Base, int Target, bool End)> links = [];
        readonly List<(string Kind, string Name, int At, int Size)> parts = [];

        public Brres(byte[] source)
        {
            file = (byte[])source.Clone();
            if (!Is(file, 0, "bres") || U16(file, 4) != 0xfeff || U32(file, 8) != file.Length)
                throw new InvalidDataException("Not a model file.");
            int root = U16(file, 12);
            if (!Is(file, root, "root"))
                throw new InvalidDataException("No list of contents.");
            foreach (var (_, folder) in Group(root + 8))
            foreach (var (name, at) in Group(folder))
                parts.Add((System.Text.Encoding.ASCII.GetString(file, at, 4), name, at, I32(file, at + 4)));
        }

        void Link(int field, int from, bool optional = false)
        {
            int distance = I32(file, field);
            if (distance == 0 && optional)
                return;
            int target = from + distance;
            if (target < 0 || target > file.Length)
                throw new InvalidDataException("A distance leaves the file.");
            links.Add((field, from, target, false));
        }

        // Sizes are the distance to an end, which moves with the byte before it.
        void Size(int field, int from) => links.Add((field, from, from + I32(file, field), true));

        string Text(int at)
        {
            int length = I32(file, at - 4);
            if (length is < 0 or > 1000)
                throw new InvalidDataException("A name is damaged.");
            return System.Text.Encoding.Latin1.GetString(file, at, length);
        }

        List<(string Name, int At)> Group(int at)
        {
            int count = I32(file, at + 4);
            if (count is < 0 or > 4096)
                throw new InvalidDataException("A list is damaged.");
            var result = new List<(string, int)>();
            for (int i = 1; i <= count; i++)
            {
                int entry = at + 8 + 16 * i;
                Link(entry + 8, at);
                Link(entry + 12, at);
                result.Add((Text(at + I32(file, entry + 8)), at + I32(file, entry + 12)));
            }
            return result;
        }

        public byte[] Rebuild(double triangles, int texture)
        {
            var used = new HashSet<string>();
            foreach (var p in parts.Where(p => p.Kind == "MDL0"))
                Model(p.At, triangles, used);
            // A texture can also be named by an animation that swaps them. Those keep their names as text.
            foreach (var p in parts.Where(p => p.Kind == "PAT0"))
                used.UnionWith(Swapped(p.At));
            foreach (var p in parts.Where(p => p.Kind == "TEX0"))
                Texture(p.At, used.Contains(p.Name) ? texture : 8);
            links.Add((8, 0, file.Length, true));
            return Assemble();
        }

        IEnumerable<string> Swapped(int at)
        {
            // Version 4: lists of texture names at 0x14, their number in the info behind the name.
            if (I32(file, at + 8) != 4)
                return parts.Where(p => p.Kind == "TEX0").Select(p => p.Name).ToArray();
            int list = at + I32(file, at + 0x14),
                count = U16(file, at + 0x34);
            return Enumerable.Range(0, count).Select(i => Text(list + I32(file, list + 4 * i))).ToArray();
        }

        void Texture(int at, int most)
        {
            Link(at + 12, at);
            Link(at + 20, at);
            Size(at + 4, at);
            int data = at + I32(file, at + 16),
                width = U16(file, at + 0x1c),
                height = U16(file, at + 0x1e),
                format = I32(file, at + 0x20),
                end = at + I32(file, at + 4);
            int w = width,
                h = height;
            while (Math.Max(w, h) > most && Math.Min(w, h) > 8)
            {
                w = (w / 2 + 7) & ~7;
                h = (h / 2 + 7) & ~7;
                if (w <= 8 && h <= 8)
                    break;
            }
            if ((w == width && h == height) || !GxTexture.Known(format))
                return;
            var smaller = GxTexture.Encode(
                format,
                GxTexture.Resize(GxTexture.Decode(file, data, format, width, height), width, height, w, h),
                w,
                h
            );
            if (smaller.Length >= end - data)
                return;
            Put16(file, at + 0x1c, w);
            Put16(file, at + 0x1e, h);
            Put32(file, at + 0x24, 1); // one size only
            Put32(file, at + 0x28, 0);
            Put32(file, at + 0x2c, 0);
            replaced[data] = (end, smaller);
        }

        sealed class Part
        {
            public int At,
                Node,
                Data,
                End,
                Low,
                High;
            public int[] Table = [];
            public bool Normals,
                Textures;
            public byte[] Fixed = []; // matrices of a part that does not bend
            public required ModelMesh Mesh;
        }

        sealed class Values
        {
            public int At,
                Data,
                End,
                Format,
                Divisor,
                Stride,
                Count,
                Components;
            public string Kind = "";
            public readonly List<(Part Part, int Attribute)> Users = [];
        }

        void Model(int at, double keep, HashSet<string> used)
        {
            int version = I32(file, at + 8);
            if (version is < 8 or > 11)
                throw new InvalidDataException($"Unknown model version {version}.");
            int sections = version >= 10 ? 14 : 11;
            Link(at + 12, at);
            Size(at + 4, at);
            for (int i = 0; i < sections; i++)
                Link(at + 0x10 + 4 * i, at, true);
            int props = at + 0x14 + 4 * sections;
            Link(at + 0x10 + 4 * sections, at);
            Link(props + 4, props);
            Link(props + 0x18, props, true);
            Link(props + 0x24, props, true);
            List<(string Name, int At)> Section(int i) => I32(file, at + 0x10 + 4 * i) is var offset and not 0 ? Group(at + offset) : [];

            Section(0); // how to draw, without distances
            var bones = Section(1);
            foreach (var (_, b) in bones)
            {
                Link(b + 4, b);
                Link(b + 8, b);
                if (I32(file, b + 0x6c) != 0)
                    throw new InvalidDataException("A bone has data of its own.");
            }
            int material = version >= 10 ? 8 : 6;
            if (version >= 10 && (I32(file, at + 0x10 + 24) != 0 || I32(file, at + 0x10 + 28) != 0 || I32(file, at + 0x10 + 52) != 0))
                throw new InvalidDataException("The model has fur or data of its own.");
            var values = new List<Values>();
            foreach (var (section, kind) in new[] { (2, "position"), (3, "normal"), (5, "texture") })
            foreach (var (_, v) in Section(section))
            {
                Size(v, v);
                Link(v + 4, v);
                Link(v + 12, v);
                values.Add(
                    new()
                    {
                        At = v,
                        Kind = kind,
                        Data = v + I32(file, v + 8),
                        End = v + I32(file, v),
                        Format = I32(file, v + 0x18),
                        Divisor = file[v + 0x1c],
                        Stride = file[v + 0x1d],
                        Count = U16(file, v + 0x1e),
                        Components =
                            kind == "position" ? 2 + (I32(file, v + 0x14) & 1)
                            : kind == "normal" ? (I32(file, v + 0x14) == 0 ? 3 : 0)
                            : 1 + (I32(file, v + 0x14) & 1),
                    }
                );
            }
            foreach (var (_, c) in Section(4))
            {
                Size(c, c);
                Link(c + 4, c);
                Link(c + 12, c);
            }
            foreach (var (_, m) in Section(material))
            {
                Size(m, m);
                Link(m + 4, m);
                Link(m + 8, m);
                Link(m + 0x28, m, true);
                int layer = m + I32(file, m + 0x30);
                for (int i = 0; i < I32(file, m + 0x2c); i++, layer += 0x34)
                {
                    Link(layer, layer);
                    Link(layer + 4, layer, true);
                    used.Add(Text(layer + I32(file, layer)));
                }
            }
            foreach (var (_, s) in Section(material + 1).DistinctBy(s => s.At))
                Link(s + 4, s);
            foreach (int section in new[] { material + 3, material + 4 })
            foreach (var (_, t) in Section(section))
                for (int i = 0; i < I32(file, t); i++)
                {
                    Link(t + 4 + 8 * i, t);
                    Link(t + 8 + 8 * i, t);
                }

            // Where each matrix of a corner is in the resting model.
            var home = new Dictionary<int, Matrix4x4>();
            foreach (var (_, b) in bones)
            {
                float M(int row, int column) => Real(file, b + 0x70 + 16 * row + 4 * column);
                home[I32(file, b + 16)] = new(
                    M(0, 0),
                    M(1, 0),
                    M(2, 0),
                    0,
                    M(0, 1),
                    M(1, 1),
                    M(2, 1),
                    0,
                    M(0, 2),
                    M(1, 2),
                    M(2, 2),
                    0,
                    M(0, 3),
                    M(1, 3),
                    M(2, 3),
                    1
                );
            }
            int points = 0,
                faces = 0;
            foreach (var (_, o) in Section(material + 2))
            {
                Size(o, o);
                Link(o + 4, o);
                Link(o + 0x38, o);
                Link(o + (version >= 10 ? 0x64 : 0x60), o, true);
                var part = Read(o, version, values, home);
                var mesh = part.Mesh;
                int before = mesh.Triangles.Count / 3;
                if (keep < 1 && before > 200)
                    mesh.Reduce(Math.Max(150, (int)(before * keep)));
                points += I32(file, o + 0x40);
                faces += I32(file, o + 0x44);
                Parts.Add(part);
            }
            foreach (var list in values)
                Compact(list);
            foreach (var part in Parts)
            {
                var data = Write(part, out int corners);
                points += corners - I32(file, part.At + 0x40);
                faces += part.Mesh.Triangles.Count / 3 - I32(file, part.At + 0x44);
                Put32(file, part.At + 0x24, data.Length);
                Put32(file, part.At + 0x28, data.Length);
                Put32(file, part.At + 0x40, corners);
                Put32(file, part.At + 0x44, part.Mesh.Triangles.Count / 3);
                replaced[part.Data] = (part.End, data);
            }
            Put32(file, props + 0x10, points);
            Put32(file, props + 0x14, faces);
            Parts.Clear();
        }

        readonly List<Part> Parts = [];

        static int Kind(Part part, int attribute) =>
            attribute switch
            {
                0 => part.Low & 1,
                <= 8 => part.Low >> attribute & 1,
                <= 12 => part.Low >> (9 + 2 * (attribute - 9)) & 3,
                _ => part.High >> (2 * (attribute - 13)) & 3,
            };

        Part Read(int at, int version, List<Values> values, Dictionary<int, Matrix4x4> home)
        {
            int data = at + 0x24 + I32(file, at + 0x2c),
                size = I32(file, at + 0x28);
            Values? positions = null;
            var part = new Part
            {
                At = at,
                Node = I32(file, at + 8),
                Data = data,
                End = data + I32(file, at + 0x24),
                Low = I32(file, at + 12),
                High = I32(file, at + 16),
                Mesh = null!,
            };
            void Use(int attribute, int field, string kind)
            {
                if (Kind(part, attribute) == 0)
                    return;
                if (Kind(part, attribute) == 1)
                    throw new InvalidDataException("Values inside of the drawing list are not supported.");
                int index = BinaryPrimitives.ReadInt16BigEndian(file.AsSpan(field));
                if (kind.Length == 0)
                    return;
                var list = values.Where(v => v.Kind == kind).Single(v => I32(file, v.At + 16) == index);
                list.Users.Add((part, attribute));
                if (kind == "position")
                    positions = list;
            }
            Use(9, at + 0x48, "position");
            Use(10, at + 0x4a, "normal");
            Use(11, at + 0x4c, "");
            Use(12, at + 0x4e, "");
            for (int i = 0; i < 8; i++)
                Use(13 + i, at + 0x50 + 2 * i, "texture");
            var place = positions ?? throw new InvalidDataException("A part without positions.");
            var mesh = new ModelMesh
            {
                Place = c =>
                {
                    var p = Vector(place, c[ModelMesh.Position]);
                    int node = part.Node >= 0 ? part.Node : c[0];
                    return part.Node < 0 && home.TryGetValue(node, out var matrix) ? Vector3.Transform(p, matrix) : p;
                },
            };
            part = new Part
            {
                At = part.At,
                Node = part.Node,
                Data = part.Data,
                End = part.End,
                Low = part.Low,
                High = part.High,
                Mesh = mesh,
            };
            foreach (var list in values)
                for (int i = 0; i < list.Users.Count; i++)
                    if (list.Users[i].Part.At == at)
                        list.Users[i] = (part, list.Users[i].Attribute);

            // The drawing list: which matrices to use, then strips of corners.
            int pos = data,
                end = data + size;
            var node = new int[10];
            Array.Fill(node, -1);
            while (pos < end)
            {
                int command = file[pos];
                if (command == 0)
                {
                    pos++;
                    continue;
                }
                if (command is 0x20 or 0x28 or 0x30)
                {
                    int target = U16(file, pos + 3) & 0xfff;
                    if (Kind(part, 0) == 0)
                    {
                        if (mesh.Corners.Count > 0)
                            throw new InvalidDataException("A part changes its matrices.");
                        part.Fixed = [.. part.Fixed, .. file.AsSpan(pos, 5)];
                    }
                    if (command == 0x20)
                        node[target / 12] = U16(file, pos + 1);
                    part.Normals |= command == 0x28;
                    part.Textures |= command == 0x30;
                    pos += 5;
                    continue;
                }
                int count = U16(file, pos + 1);
                pos += 3;
                var row = new int[count];
                for (int i = 0; i < count; i++)
                {
                    var c = new int[ModelMesh.Attributes];
                    Array.Fill(c, -1);
                    for (int a = 0; a < c.Length; a++)
                    {
                        int kind = Kind(part, a);
                        if (kind == 0)
                            continue;
                        bool wide = a > 8 && kind == 3;
                        c[a] = wide ? U16(file, pos) : file[pos];
                        pos += wide ? 2 : 1;
                    }
                    if (Kind(part, 0) != 0)
                    {
                        int slot = c[0] / 3;
                        for (int a = 1; a <= 8; a++)
                            if (c[a] >= 30 && c[a] < 60)
                            {
                                if ((c[a] - 30) / 3 != slot)
                                    throw new InvalidDataException("A texture moves with another bone.");
                                c[a] = 30; // with the corner's own matrix
                            }
                        c[0] = node[slot];
                        if (c[0] < 0)
                            throw new InvalidDataException("A matrix was never loaded.");
                    }
                    row[i] = mesh.Corner(c);
                }
                void Add(int a, int b, int c)
                {
                    if (row[a] != row[b] && row[b] != row[c] && row[c] != row[a])
                        mesh.Triangles.AddRange([row[a], row[b], row[c]]);
                }
                switch (command & 0xf8)
                {
                    case 0x80:
                        for (int i = 0; i + 3 < count; i += 4)
                        {
                            Add(i, i + 1, i + 2);
                            Add(i, i + 2, i + 3);
                        }
                        break;
                    case 0x90:
                        for (int i = 0; i + 2 < count; i += 3)
                            Add(i, i + 1, i + 2);
                        break;
                    case 0x98:
                        for (int i = 0; i + 2 < count; i++)
                            if (i % 2 == 0)
                                Add(i, i + 1, i + 2);
                            else
                                Add(i + 1, i, i + 2);
                        break;
                    case 0xa0:
                        for (int i = 1; i + 1 < count; i++)
                            Add(0, i, i + 1);
                        break;
                    default:
                        throw new InvalidDataException($"Unknown drawing command {command:x}.");
                }
            }
            if (pos != end)
                throw new InvalidDataException("A drawing list is damaged.");
            return part;
        }

        float Component(Values v, int index, int component)
        {
            int size = v.Format switch
            {
                0 or 1 => 1,
                2 or 3 => 2,
                4 => 4,
                _ => throw new InvalidDataException("Unknown number format."),
            };
            int at = v.Data + index * v.Stride + component * size;
            if (at + size > v.End)
                throw new InvalidDataException("A corner names a value that is not there.");
            float scale = 1f / (1 << v.Divisor);
            return v.Format switch
            {
                0 => file[at] * scale,
                1 => (sbyte)file[at] * scale,
                2 => U16(file, at) * scale,
                3 => (short)U16(file, at) * scale,
                _ => Real(file, at),
            };
        }

        Vector3 Vector(Values v, int i) => new(Component(v, i, 0), Component(v, i, 1), v.Components > 2 ? Component(v, i, 2) : 0);

        // Keeps the values that are still in use, once each, as 16 bit numbers, normals as 8.
        void Compact(Values v)
        {
            var corners = v
                .Users.SelectMany(u => u.Part.Mesh.Triangles.Distinct().Select(c => (Corner: u.Part.Mesh.Corners[c], u.Attribute)))
                .ToArray();
            if (corners.Length == 0 || v.Components == 0)
                return;
            bool normal = v.Kind == "normal",
                convert = v.Format == 4 || (normal && v.Format == 3);
            int format = v.Format,
                divisor = v.Divisor,
                unit = v.Format == 4 ? 4
                : v.Format >= 2 ? 2
                : 1;
            float round = 0;
            var indexes = corners.Select(c => c.Corner[c.Attribute]).Distinct().Order().ToArray();
            if (convert)
            {
                float largest = indexes.Max(i => Enumerable.Range(0, v.Components).Max(k => Math.Abs(Component(v, i, k))));
                if (!float.IsFinite(largest) || largest > 32000)
                    return;
                // Some tools scale normals with the model. Those only fit into whole numbers, so
                // they keep their format and are just rounded as much.
                round = normal && largest > 1.99f ? largest : 0;
                if (round > 0)
                    convert = false;
                else
                {
                    (format, unit) = normal ? (1, 1) : (3, 2);
                    divisor = normal ? 6 : Math.Clamp((int)Math.Floor(Math.Log2(32700 / Math.Max(largest, 1e-3))), 0, 14);
                }
            }
            var rows = new Dictionary<string, int>();
            var data = new List<byte>();
            var moved = new Dictionary<int, int>();
            foreach (int i in indexes)
            {
                byte[] row = new byte[unit * v.Components];
                for (int k = 0; k < v.Components; k++)
                    if (round > 0)
                        BinaryPrimitives.WriteSingleBigEndian(row.AsSpan(4 * k), MathF.Round(Component(v, i, k) / round * 64) / 64 * round);
                    else if (!convert)
                        Array.Copy(file, v.Data + i * v.Stride + k * unit, row, k * unit, unit);
                    else if (normal)
                        row[k] = (byte)(sbyte)Math.Clamp(Math.Round(Component(v, i, k) * 64), -128, 127);
                    else
                        BinaryPrimitives.WriteInt16BigEndian(row.AsSpan(2 * k), (short)Math.Round(Component(v, i, k) * (1 << divisor)));
                string key = Convert.ToHexString(row);
                if (!rows.TryGetValue(key, out int index))
                {
                    rows[key] = index = rows.Count;
                    data.AddRange(row);
                }
                moved[i] = index;
            }
            // Two corners of a part can share their values in memory, so only once each.
            foreach (var (corner, attribute) in corners.DistinctBy(c => (c.Corner, c.Attribute)))
                corner[attribute] = moved[corner[attribute]];
            while (data.Count % 32 != 0)
                data.Add(0);
            Put32(file, v.At + 0x18, format);
            file[v.At + 0x1c] = (byte)divisor;
            file[v.At + 0x1d] = (byte)(unit * v.Components);
            Put16(file, v.At + 0x1e, rows.Count);
            if (convert)
                foreach (var (part, attribute) in v.Users)
                    Describe(part.At, attribute, format, divisor);
            replaced[v.Data] = (v.End, data.ToArray());
        }

        // Tells the graphics chip how the numbers of an attribute are stored now.
        void Describe(int at, int attribute, int format, int divisor)
        {
            int pos = at + 0x18 + I32(file, at + 0x20),
                end = pos + I32(file, at + 0x1c);
            // Register, place of the format's three bits and of the divisor's five.
            var (register, bits, shift) = attribute switch
            {
                9 => (0x70, 1, 4),
                10 => (0x70, 10, -1),
                13 => (0x70, 22, 25),
                14 => (0x80, 1, 4),
                15 => (0x80, 10, 13),
                16 => (0x80, 19, 22),
                17 => (0x80, 28, -2), // its divisor is in the next register
                18 => (0x90, 6, 9),
                19 => (0x90, 15, 18),
                20 => (0x90, 24, 27),
                _ => throw new InvalidDataException("Unknown attribute."),
            };
            bool found = false;
            void Set(int field, int from, int count, int value)
            {
                uint mask = ((1u << count) - 1) << from;
                Put32(file, field, (int)((U32(file, field) & ~mask) | (uint)value << from));
            }
            while (pos < end)
            {
                int command = file[pos];
                if (command == 0)
                    pos++;
                else if (command == 8)
                {
                    if ((file[pos + 1] & 0xf8) == register)
                    {
                        Set(pos + 2, bits, 3, format);
                        if (shift >= 0)
                            Set(pos + 2, shift, 5, divisor);
                        if (register == 0x70)
                            Set(pos + 2, 30, 1, 1); // divide 8 bit numbers too
                        found = true;
                    }
                    else if (shift == -2 && (file[pos + 1] & 0xf8) == 0x90)
                        Set(pos + 2, 0, 5, divisor);
                    pos += 6;
                }
                else if (command == 0x10)
                    pos += 5 + 4 * (U16(file, pos + 1) + 1);
                else if (command == 0x61)
                    pos += 5;
                else
                    throw new InvalidDataException("Unknown setting in a part of the model.");
            }
            if (!found)
                throw new InvalidDataException("The number format of a part is not set.");
        }

        // At most ten matrices are loaded at once. Strips that need others start a new round.
        byte[] Write(Part part, out int corners)
        {
            var mesh = part.Mesh;
            // Corners can have become equal.
            var same = new Dictionary<string, int>();
            var first = mesh.Corners.Select((c, i) => same.TryAdd(string.Join(',', c), i) ? i : same[string.Join(',', c)]).ToArray();
            var triangles = new List<int>();
            for (int i = 0; i < mesh.Triangles.Count; i += 3)
            {
                int a = first[mesh.Triangles[i]],
                    b = first[mesh.Triangles[i + 1]],
                    c = first[mesh.Triangles[i + 2]];
                if (a != b && b != c && c != a)
                    triangles.AddRange([a, b, c]);
            }
            mesh.Triangles = triangles;
            var strips = mesh.Strips(out var single);
            bool moving = Kind(part, 0) != 0;
            int NodeOf(int corner) => moving ? mesh.Corners[corner][0] : 0;
            var pieces = new Queue<(int Command, List<int> Row)>();
            foreach (var strip in strips)
            {
                // A strip over many bones is cut, starting again two corners back.
                int start = 0;
                while (start < strip.Count - 2)
                {
                    var nodes = new HashSet<int>();
                    int end = start;
                    while (end < strip.Count && (nodes.Contains(NodeOf(strip[end])) || nodes.Count < 10))
                        nodes.Add(NodeOf(strip[end++]));
                    if (end < strip.Count && (end - start) % 2 == 1)
                        end--; // so that the next part is wound the same way
                    if (end - start < 3)
                        throw new InvalidDataException("A triangle uses too many bones.");
                    pieces.Enqueue((0x98, strip.GetRange(start, end - start)));
                    if (end == strip.Count)
                        break;
                    start = end - 2;
                }
            }
            for (int i = 0; i < single.Count; i += 3)
                pieces.Enqueue((0x90, single.GetRange(i, 3)));

            var data = new List<byte>();
            void Half(int v)
            {
                data.Add((byte)(v >> 8));
                data.Add((byte)v);
            }
            data.AddRange(part.Fixed);
            corners = 0;
            while (pieces.Count > 0)
            {
                var slots = new Dictionary<int, int>();
                var round = new List<(int Command, List<int> Row)>();
                for (int i = pieces.Count; i > 0; i--)
                {
                    var piece = pieces.Dequeue();
                    var needed = piece.Row.Select(NodeOf).Where(n => !slots.ContainsKey(n)).Distinct().ToArray();
                    if (slots.Count + needed.Length > 10)
                    {
                        pieces.Enqueue(piece);
                        continue;
                    }
                    foreach (int n in needed)
                        slots[n] = slots.Count;
                    if (piece.Command == 0x90 && round.FindIndex(r => r.Command == 0x90 && r.Row.Count < 60000) is >= 0 and var old)
                        round[old].Row.AddRange(piece.Row);
                    else
                        round.Add(piece);
                }
                if (moving)
                    foreach (
                        var (command, address, length, wanted) in new[]
                        {
                            (0x20, 0, 12, true),
                            (0x28, 0x400, 9, part.Normals),
                            (0x30, 0x78, 12, part.Textures),
                        }
                    )
                        if (wanted)
                            foreach (var (n, slot) in slots)
                            {
                                data.Add((byte)command);
                                Half(n);
                                Half(length - 1 << 12 | address + slot * length);
                            }
                foreach (var (command, row) in round)
                {
                    data.Add((byte)command);
                    Half(row.Count);
                    corners += row.Count;
                    foreach (int index in row)
                    {
                        var c = mesh.Corners[index];
                        for (int a = 0; a < c.Length; a++)
                        {
                            int kind = Kind(part, a);
                            if (kind == 0)
                                continue;
                            int value =
                                a == 0 ? 3 * slots[c[0]]
                                : a <= 8 && c[a] == 30 && moving ? 30 + 3 * slots[c[0]]
                                : c[a];
                            if (a > 8 && kind == 3)
                                Half(value);
                            else
                                data.Add(checked((byte)value));
                        }
                    }
                }
            }
            while (data.Count % 32 != 0)
                data.Add(0);
            return data.ToArray();
        }

        byte[] Assemble()
        {
            // Models and textures go first. What is behind them stays together with the names
            // at the end, so that nothing in there has to be known.
            var movable = parts.Where(p => p.Kind is "MDL0" or "TEX0").OrderBy(p => p.At).ToArray();
            int free = movable.Length == 0 ? file.Length : movable.Min(p => p.At),
                last = movable.Length == 0 ? 0 : movable.Max(p => p.At + p.Size);
            if (parts.Any(p => p.Kind is not ("MDL0" or "TEX0") && p.At < last))
                throw new InvalidDataException("The model's animations are between its textures.");
            foreach (var p in parts.Where(p => p.Kind is not ("MDL0" or "TEX0")))
                Link(p.At + 12, p.At);
            var output = new MemoryStream(file.Length);
            var pieces = new List<(int Old, int End, int New, bool Changed)>();
            void Keep(int from, int to)
            {
                if (from >= to)
                    return;
                while (output.Length % 32 != from % 32)
                    output.WriteByte(0);
                pieces.Add((from, to, (int)output.Length, false));
                output.Write(file, from, to - from);
            }
            int at = 0;
            foreach (var (start, (end, data)) in replaced)
            {
                if (start < at || end < start || end > file.Length || start < free)
                    throw new InvalidDataException("Parts of the model overlap.");
                Keep(at, start);
                while (output.Length % 32 != start % 32)
                    output.WriteByte(0);
                pieces.Add((start, end, (int)output.Length, true));
                output.Write(data);
                at = end;
            }
            Keep(at, file.Length);
            var result = output.ToArray();
            int Moved(int old, bool end)
            {
                if (end)
                    old--;
                int low = 0,
                    high = pieces.Count - 1;
                while (low < high)
                {
                    int middle = (low + high + 1) / 2;
                    if (pieces[middle].Old <= old)
                        low = middle;
                    else
                        high = middle - 1;
                }
                var p = pieces[low];
                if (!p.Changed)
                    return p.New + old - p.Old + (end ? 1 : 0);
                if (end)
                    return low + 1 < pieces.Count ? pieces[low + 1].New : result.Length;
                if (old != p.Old)
                    throw new InvalidDataException("Something points into a changed part.");
                return p.New;
            }
            foreach (var (field, from, target, end) in links)
                Put32(result, Moved(field, false), Moved(target, end) - Moved(from, false));
            return result;
        }
    }
}
