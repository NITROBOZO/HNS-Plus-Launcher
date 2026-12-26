using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WheelWizard.HnsPlus;

public static class HnsBuildProgressReader
{
    private static readonly Regex NinjaProgress = new(@"^\s*\[\s*(\d+)\s*/\s*(\d+)\s*\]", RegexOptions.Compiled);

    public static (int Completed, int Total)? ReadLatest(string path)
    {
        if (!File.Exists(path))
            return null;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        (int Completed, int Total)? latest = null;
        while (reader.ReadLine() is { } line)
        {
            var match = NinjaProgress.Match(line);
            if (
                match.Success
                && int.TryParse(match.Groups[1].Value, out int completed)
                && int.TryParse(match.Groups[2].Value, out int total)
                && total > 0
                && completed <= total
            )
                latest = (completed, total);
        }
        return latest;
    }
}
