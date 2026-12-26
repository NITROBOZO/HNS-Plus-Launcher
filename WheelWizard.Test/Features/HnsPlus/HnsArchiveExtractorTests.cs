using System.IO.Compression;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsArchiveExtractorTests
{
    [Fact]
    public async Task ExtractAsync_ReportsMeasuredMonotonicProgress()
    {
        string root = Path.Combine(Path.GetTempPath(), "HnsArchive-" + Guid.NewGuid().ToString("N"));
        string archivePath = Path.Combine(root, "tools.zip");
        string outputDirectory = Path.Combine(root, "extracted");
        byte[] contents = Enumerable.Range(0, 250_000).Select(static value => (byte)(value % 251)).ToArray();
        Directory.CreateDirectory(root);
        try
        {
            using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            await using (var stream = archive.CreateEntry("tools/compiler.bin").Open())
                await stream.WriteAsync(contents);

            var reports = new List<HnsArchiveExtractionProgress>();
            await HnsArchiveExtractor.ExtractAsync(
                archivePath,
                outputDirectory,
                new InlineProgress<HnsArchiveExtractionProgress>(reports.Add)
            );

            Assert.Equal(contents, await File.ReadAllBytesAsync(Path.Combine(outputDirectory, "tools", "compiler.bin")));
            Assert.NotEmpty(reports);
            Assert.Equal(contents.Length, reports[^1].BytesExtracted);
            Assert.Equal(contents.Length, reports[^1].TotalBytes);
            Assert.Equal(100, reports[^1].Percentage);
            Assert.True(
                reports
                    .Zip(reports.Skip(1), static (previous, next) => next.BytesExtracted >= previous.BytesExtracted)
                    .All(static value => value)
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExtractAsync_RejectsEntriesOutsideDestination()
    {
        string root = Path.Combine(Path.GetTempPath(), "HnsArchive-" + Guid.NewGuid().ToString("N"));
        string archivePath = Path.Combine(root, "unsafe.zip");
        string outputDirectory = Path.Combine(root, "extracted");
        Directory.CreateDirectory(root);
        try
        {
            using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("../escaped.txt").Open()))
                writer.Write("not allowed");

            await Assert.ThrowsAsync<InvalidDataException>(() => HnsArchiveExtractor.ExtractAsync(archivePath, outputDirectory));
            Assert.False(File.Exists(Path.Combine(root, "escaped.txt")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
