using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace WheelWizard.HnsPlus;

public static class HnsTrophyTheme
{
    // The game reads fixed offsets from this particular release.
    const string Expected = "55C4574BF42DF219CEB7D064EEF92B6A52177E93CDDD3696945F7CD4489211AD";
    const string Disc = "/hns/rr426.szs";
    const string External = "/hns/HnsLocalTheme.szs";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern bool CreateHardLinkW(string link, string source, IntPtr reserved);

    static bool Compatible(string path)
    {
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: 549393 })
                return false;
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)) == Expected;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static IEnumerable<string> Candidates(string iso, string dolphin, string load)
    {
        yield return Path.Combine(HnsState.Data, "UIAssets.szs");
        foreach (var dir in new[] { Path.GetDirectoryName(iso), Path.GetDirectoryName(dolphin), load })
        {
            if (string.IsNullOrWhiteSpace(dir))
                continue;
            foreach (var sub in new[] { "mods", "User/Load/Riivolution", "Riivolution", "" })
                yield return Path.Combine(dir, sub, "RetroRewind6", "Assets", "UIAssets.szs");
        }
    }

    public static void Mount(string root, string xml, IEnumerable<string> candidates)
    {
        var doc = XDocument.Load(xml);
        var patch = doc.Root?.Elements("patch").FirstOrDefault(p => (string?)p.Attribute("id") == "hns");
        if (patch == null)
            return;
        var mapping = patch.Elements("file").FirstOrDefault(e => (string?)e.Attribute("disc") == Disc);
        if (mapping != null && (string?)mapping.Attribute("external") != External)
            return;
        string link = Path.Combine(root, "HnsLocalTheme.szs");
        bool valid = Compatible(link);
        if (!valid && !File.Exists(link))
        {
            foreach (string source in candidates.Where(Compatible))
            {
                if (OperatingSystem.IsWindows() && CreateHardLinkW(link, source, IntPtr.Zero))
                {
                    valid = true;
                    break;
                }
                try
                {
                    File.CreateSymbolicLink(link, Path.GetFullPath(source));
                    valid = true;
                    break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
            }
        }
        if (valid == (mapping != null))
            return;
        if (valid)
            patch.Add(
                new XElement("file", new XAttribute("disc", Disc), new XAttribute("external", External), new XAttribute("create", "true"))
            );
        else
            mapping!.Remove();
        string temp = xml + "." + Guid.NewGuid().ToString("N");
        try
        {
            doc.Save(temp);
            File.Move(temp, xml, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
