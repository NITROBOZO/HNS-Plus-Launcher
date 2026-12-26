using System.Text;
using WheelWizard.HnsPlus;

namespace WheelWizard.Test.Features.HnsPlus;

public class HnsBuildProgressReaderTests
{
    [Fact]
    public void ReadLatest_DetectsUtf16EncodingBeforeReadingTheEntireLiveLog()
    {
        string path = Path.Combine(Path.GetTempPath(), "HnsBuildProgress-" + Guid.NewGuid().ToString("N") + ".log");
        var unicode = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        var unicodeWithoutBom = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
        try
        {
            File.WriteAllText(path, "[1/1079] Building first.cpp.obj\r\n", unicode);

            Assert.Equal((1, 1079), HnsBuildProgressReader.ReadLatest(path));

            File.AppendAllText(path, "[2/1079] Building second.cpp.obj\r\n", unicodeWithoutBom);

            Assert.Equal((2, 1079), HnsBuildProgressReader.ReadLatest(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadLatest_ParsesUtf8LogsAndIgnoresNonNinjaCounters()
    {
        string path = Path.Combine(Path.GetTempPath(), "HnsBuildProgress-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            File.WriteAllText(
                path,
                "setup step [0/2]\r\n[12/1079] Building game.cpp.obj\r\n[13/1079] Linking game.exe\r\n",
                new UTF8Encoding(false)
            );

            Assert.Equal((13, 1079), HnsBuildProgressReader.ReadLatest(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
