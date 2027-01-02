using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace WheelWizard.HnsPlus;

/// <summary>
/// Downloads a release ZIP by taking every file that an earlier ZIP already has from there, and only the
/// rest from the server. From one version to the next that is about 1 of 205 MB.
/// The result has to have the published SHA-256, so it is byte for byte the same file as a full download. Whenever
/// something does not fit, nothing is written and the caller downloads all of it.
/// </summary>
internal static class HnsZipDelta
{
    private const int HeaderSize = 30;
    private const int CentralSize = 46;
    private const int EndSize = 22;
    private const int Near = 32 * 1024; // what lies between two parts is fetched with them
    private const int TailSize = 256 * 1024;

    internal sealed record Entry(
        string Name,
        byte[] NameBytes,
        ushort Version,
        ushort Flags,
        ushort Method,
        uint DosTime,
        uint Crc,
        uint Packed,
        uint Size,
        long Header
    );

    private sealed record Piece(long Start, long Length, string? File, long From, byte[]? Before);

    internal delegate Task<(byte[] Data, long Total)> Fetch(long from, long length, CancellationToken token);

    internal static Fetch FromServer(HttpClient http, Uri uri) =>
        async (from, length, token) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new RangeHeaderValue(from, from + length - 1);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.Length is not { } total)
                throw new InvalidDataException("The server does not send parts.");
            byte[] data = await response.Content.ReadAsByteArrayAsync(token);
            if (data.Length != Math.Min(length, total - from))
                throw new InvalidDataException("A part of the download is incomplete.");
            return (data, total);
        };

    internal static async Task<bool> TryAsync(
        Fetch fetch,
        string sha256,
        IEnumerable<string> earlier,
        string target,
        IProgress<HnsDownloadProgress>? progress,
        CancellationToken token
    )
    {
        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            var known = new Dictionary<(string, uint, uint, uint, ushort), (string File, Entry Entry)>();
            foreach (string file in earlier.Where(File.Exists))
            {
                try
                {
                    foreach (var entry in ReadLocal(file))
                        known.TryAdd((entry.Name, entry.Crc, entry.Packed, entry.Size, entry.Method), (file, entry));
                }
                catch (Exception e) when (e is IOException or InvalidDataException)
                {
                    // An interrupted download of an earlier launcher.
                }
            }
            if (known.Count == 0)
                return false;

            // GitHub's storage does not know "the last bytes", so ask for the size first.
            long total = (await fetch(0, 1, token)).Total;
            long tailStart = Math.Max(0, total - TailSize);
            byte[] tail = (await fetch(tailStart, total - tailStart, token)).Data;
            var (directory, directorySize) = FindDirectory(tail, total);
            byte[] end =
                directory >= total - tail.Length
                    ? tail[(int)(directory - (total - tail.Length))..]
                    : (await fetch(directory, total - directory, token)).Data;
            var entries = ReadEntries(end.AsSpan(0, checked((int)directorySize))).OrderBy(e => e.Header).ToList();

            var pieces = Plan(entries, directory, known);
            long missing = pieces.Where(p => p.File is null).Sum(p => p.Length);
            if (missing > total / 2)
                return false;
            long received = total - directory;
            progress?.Report(new(received, missing + received));

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                var open = new Dictionary<string, FileStream>();
                try
                {
                    foreach (var piece in pieces)
                    {
                        token.ThrowIfCancellationRequested();
                        if (output.Position != piece.Start)
                            throw new InvalidDataException("The parts do not fit together.");
                        if (piece.File is null)
                        {
                            await output.WriteAsync((await fetch(piece.Start, piece.Length, token)).Data, token);
                            received += piece.Length;
                            progress?.Report(new(received, missing + total - directory));
                            continue;
                        }
                        if (!open.TryGetValue(piece.File, out var source))
                            open[piece.File] = source = File.OpenRead(piece.File);
                        await output.WriteAsync(piece.Before!, token);
                        await CopyAsync(source, piece.From, piece.Length - piece.Before!.Length, output, token);
                    }
                }
                finally
                {
                    foreach (var source in open.Values)
                        source.Dispose();
                }
                await output.WriteAsync(end, token);
                output.Position = 0;
                if (!Convert.ToHexString(await SHA256.HashDataAsync(output, token)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            File.Move(temporary, target, true);
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or HttpRequestException or OverflowException)
        {
            return false;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static List<Piece> Plan(
        List<Entry> entries,
        long directory,
        Dictionary<(string, uint, uint, uint, ushort), (string File, Entry Entry)> known
    )
    {
        var pieces = new List<Piece>();
        void Add(Piece piece)
        {
            if (piece.Length == 0)
                return;
            if (piece.File is null && pieces.Count > 0 && pieces[^1] is { File: null } last)
                pieces[^1] = last with { Length = last.Length + piece.Length };
            else if (piece.File is null && pieces.Count > 1 && pieces[^1].Length <= Near && pieces[^2] is { File: null } before)
            {
                pieces.RemoveAt(pieces.Count - 1); // not worth a request of its own
                pieces[^1] = before with { Length = piece.Start + piece.Length - before.Start };
            }
            else
                pieces.Add(piece);
        }
        if (entries.Count == 0 || entries[0].Header != 0)
            throw new InvalidDataException("The ZIP does not start with a file.");
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            long length = (i + 1 < entries.Count ? entries[i + 1].Header : directory) - entry.Header;
            int header = HeaderSize + entry.NameBytes.Length;
            // Our ZIPs have nothing between two files, so the header follows from the directory.
            bool simple = length == header + (long)entry.Packed && (entry.Flags & 8) == 0;
            if (
                simple
                && known.TryGetValue((entry.Name, entry.Crc, entry.Packed, entry.Size, entry.Method), out var old)
                && DataOffset(old.File, old.Entry) is { } from
            )
                Add(new(entry.Header, length, old.File, from, MakeHeader(entry)));
            else
                Add(new(entry.Header, length, null, 0, null));
        }
        return pieces;
    }

    private static byte[] MakeHeader(Entry entry)
    {
        byte[] header = new byte[HeaderSize + entry.NameBytes.Length];
        var at = header.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(at, 0x04034b50);
        BinaryPrimitives.WriteUInt16LittleEndian(at[4..], entry.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(at[6..], entry.Flags);
        BinaryPrimitives.WriteUInt16LittleEndian(at[8..], entry.Method);
        BinaryPrimitives.WriteUInt32LittleEndian(at[10..], entry.DosTime);
        BinaryPrimitives.WriteUInt32LittleEndian(at[14..], entry.Crc);
        BinaryPrimitives.WriteUInt32LittleEndian(at[18..], entry.Packed);
        BinaryPrimitives.WriteUInt32LittleEndian(at[22..], entry.Size);
        BinaryPrimitives.WriteUInt16LittleEndian(at[26..], (ushort)entry.NameBytes.Length);
        entry.NameBytes.CopyTo(at[HeaderSize..]);
        return header;
    }

    private static long? DataOffset(string file, Entry entry)
    {
        using var source = File.OpenRead(file);
        Span<byte> header = stackalloc byte[HeaderSize];
        source.Position = entry.Header;
        source.ReadExactly(header);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x04034b50)
            return null;
        return entry.Header
            + HeaderSize
            + BinaryPrimitives.ReadUInt16LittleEndian(header[26..])
            + BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
    }

    private static async Task CopyAsync(FileStream source, long from, long length, Stream output, CancellationToken token)
    {
        source.Position = from;
        byte[] buffer = new byte[1 << 20];
        while (length > 0)
        {
            int count = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length)), token);
            if (count == 0)
                throw new InvalidDataException("The earlier ZIP is too short.");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            length -= count;
        }
    }

    internal static List<Entry> ReadLocal(string file)
    {
        using var source = File.OpenRead(file);
        byte[] tail = new byte[Math.Min(TailSize, source.Length)];
        source.Position = source.Length - tail.Length;
        source.ReadExactly(tail);
        var (directory, size) = FindDirectory(tail, source.Length);
        byte[] data = new byte[size];
        source.Position = directory;
        source.ReadExactly(data);
        return ReadEntries(data);
    }

    private static (long Offset, long Size) FindDirectory(ReadOnlySpan<byte> tail, long total)
    {
        for (int i = tail.Length - EndSize; i >= 0; i--)
        {
            var at = tail[i..];
            if (BinaryPrimitives.ReadUInt32LittleEndian(at) != 0x06054b50)
                continue;
            long size = BinaryPrimitives.ReadUInt32LittleEndian(at[12..]),
                offset = BinaryPrimitives.ReadUInt32LittleEndian(at[16..]);
            if (offset != uint.MaxValue && offset + size == total - tail.Length + i)
                return (offset, size);
        }
        throw new InvalidDataException("This is no ZIP we can read in parts.");
    }

    private static List<Entry> ReadEntries(ReadOnlySpan<byte> data)
    {
        var entries = new List<Entry>();
        while (data.Length > 0)
        {
            if (data.Length < CentralSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x02014b50)
                throw new InvalidDataException("The ZIP's list of files is damaged.");
            int name = BinaryPrimitives.ReadUInt16LittleEndian(data[28..]);
            int whole =
                CentralSize
                + name
                + BinaryPrimitives.ReadUInt16LittleEndian(data[30..])
                + BinaryPrimitives.ReadUInt16LittleEndian(data[32..]);
            if (whole > data.Length)
                throw new InvalidDataException("The ZIP's list of files is damaged.");
            byte[] bytes = data.Slice(CentralSize, name).ToArray();
            entries.Add(
                new(
                    Encoding.UTF8.GetString(bytes),
                    bytes,
                    BinaryPrimitives.ReadUInt16LittleEndian(data[6..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(data[8..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(data[10..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[12..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[16..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[20..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[24..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[42..])
                )
            );
            data = data[whole..];
        }
        return entries;
    }
}
