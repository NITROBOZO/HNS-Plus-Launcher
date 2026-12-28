using System.IO.Compression;

namespace WheelWizard.HnsPlus;

public sealed record HnsArchiveExtractionProgress(long BytesExtracted, long TotalBytes)
{
    public double Percentage => TotalBytes <= 0 ? 100 : Math.Clamp(BytesExtracted * 100d / TotalBytes, 0, 100);
}

public static class HnsArchiveExtractor
{
    public static async Task ExtractAsync(
        string archivePath,
        string destinationDirectory,
        IProgress<HnsArchiveExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default,
        bool reuseTools = false
    )
    {
        string destination = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(destination);
        string destinationPrefix = Path.EndsInDirectorySeparator(destination) ? destination : destination + Path.DirectorySeparatorChar;
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        await using var archiveStream = new FileStream(
            archivePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan
        );
        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read);
        var entries = archive
            .Entries.Where(entry =>
                !reuseTools || !entry.FullName.Replace('\\', '/').StartsWith(HnsToolCache.Tools + "/", StringComparison.OrdinalIgnoreCase)
            )
            .ToArray();
        long lastUpdate = Environment.TickCount64;
        long totalBytes = entries.Aggregate(0L, static (total, entry) => checked(total + entry.Length));
        long extractedBytes = 0;
        var buffer = new byte[81920];

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.FullName))
                continue;

            string relativePath = entry.FullName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string targetPath = Path.GetFullPath(Path.Combine(destination, relativePath));
            if (!targetPath.StartsWith(destinationPrefix, pathComparison) && !string.Equals(targetPath, destination, pathComparison))
                throw new InvalidDataException($"Archive entry '{entry.FullName}' escapes the extraction directory.");

            if (entry.Name.Length == 0)
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            string? parent = Path.GetDirectoryName(targetPath);
            if (parent is not null)
                Directory.CreateDirectory(parent);

            await using var source = entry.Open();
            await using var target = new FileStream(
                targetPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan
            );
            while (true)
            {
                int count = await source.ReadAsync(buffer.AsMemory(), cancellationToken);
                if (count == 0)
                    break;
                await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                extractedBytes += count;
                if (Environment.TickCount64 - lastUpdate >= 150)
                {
                    lastUpdate = Environment.TickCount64;
                    progress?.Report(new HnsArchiveExtractionProgress(extractedBytes, totalBytes));
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new HnsArchiveExtractionProgress(totalBytes, totalBytes));
    }
}
