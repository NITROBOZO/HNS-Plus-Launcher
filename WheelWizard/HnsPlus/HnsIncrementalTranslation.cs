using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WheelWizard.HnsPlus;

internal static class HnsIncrementalTranslation
{
    // Build 7 predates the optional base-translation.json in verified setup archives.
    private const string Setup7 = "237ED6F9593E80FE8DF81B716266B3A0CE215DD56905146290E1A123F795E9CD";
    private const string Manifest7 = """
{
  "build/hns/Code.pul": "DFA45BEC84EE0B3F7D26FF4581FCED97765A9F5D36FB9C2479E4E263360FDE1D",
  "resume-hns.ps1": "8621AE944B8F3CA99A38FC5C363595269E87E35A0BAE9C92A072E7F37B5B89B8",
  "generated-online/base_translation_mod_awareness.json": "FB51F5CDB1778C68C0052EB7B99B32868DAB794B6E8795CB391AA57AD06FF6DE",
  "generated-online/base_translation_output.json": "13E5E8C06F73F17FF201622B00BFE69A1FC367138176FBAC4DD84150DEBB12CD",
  "generated-online/base_translation_sources.bin": "C0978FC1E6AED35D8EF96EC65C003857E3C8FD2DF1CC6871B43431C64E8733F3",
  "build/base-online/mkwii_base_function_ranges.json": "9F5112A860947EB220C50DB6729D9CE128B134057F74035D7C163EABC9CA4B2C",
  "build/base-online/mkwii_base_main_text.bin": "5FFCA3BC3704DE765780B5052BCB2D8AFD7431B53E374E11D7E9A5A33A96E872",
  "build/base-online/mkwii_base_manifest.json": "2AC3391BE4722BDEF19BE8D23D6780C861043770E78F19DDD550F96A66FCE504",
  "build/base-online/mkwii_base_rel_text.bin": "82A48F0EADFC46C5E4FEBEF323C3E4BC86DEA6B401E68D4E185697CBC1807D1C"
}
""";

    private static readonly string[] Outputs =
    [
        "generated-online/base_translation_mod_awareness.json",
        "generated-online/base_translation_output.json",
        "generated-online/base_translation_sources.bin",
        "build/base-online/mkwii_base_function_ranges.json",
        "build/base-online/mkwii_base_main_text.bin",
        "build/base-online/mkwii_base_manifest.json",
        "build/base-online/mkwii_base_rel_text.bin",
    ];

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static bool Prepare(string live, string stage, string? setupHash, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string manifest = Path.Combine(stage, "base-translation.json");
        try
        {
            string? json =
                File.Exists(manifest) ? File.ReadAllText(manifest)
                : Setup7.Equals(setupHash, StringComparison.OrdinalIgnoreCase) ? Manifest7
                : null;
            if (json == null)
                return false;
            var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (expected == null || expected.Count != Outputs.Length + 2)
                return false;
            bool Matches(string name, string hash) =>
                expected.TryGetValue(name, out var value) && hash.Equals(value, StringComparison.OrdinalIgnoreCase);

            const string pul = "build/hns/Code.pul";
            string target = Hash(Path.Combine(stage, pul));
            string resume = Path.Combine(stage, "resume-hns.ps1");
            if (!Matches(pul, target) || !Matches("resume-hns.ps1", Hash(resume)))
                return false;
            string prior = Hash(Path.Combine(live, pul)).ToLowerInvariant();
            string script = File.ReadAllText(resume);
            string installer = File.ReadAllText(Path.Combine(stage, "Install.ps1"));
            int start = script.IndexOf("& $cli translate-recursive ", StringComparison.Ordinal);
            int end = script.IndexOf("& $cli translate-mod ", StringComparison.Ordinal);
            const string call = "& ./resume-hns.ps1";
            if (start < 0 || end <= start || !installer.Contains(call, StringComparison.Ordinal))
                return false;

            // Only reuse data that will be identical to a clean target translation.
            // Never take filenames or scripts from the prior build's metadata.
            var metadata = new Dictionary<string, byte[]>();
            foreach (string file in Outputs)
            {
                token.ThrowIfCancellationRequested();
                string src = Path.Combine(live, file);
                string dst = Path.Combine(stage, file);
                if (!File.Exists(src) || File.Exists(dst) || (File.GetAttributes(src) & FileAttributes.ReparsePoint) != 0)
                    return false;

                if (file.StartsWith("generated-online/", StringComparison.Ordinal) && file.EndsWith(".json", StringComparison.Ordinal))
                {
                    byte[] data = File.ReadAllBytes(src);
                    var oldHash = Encoding.ASCII.GetBytes(prior);
                    int offset = data.AsSpan().IndexOf(oldHash);
                    if (offset < 0)
                        return false;
                    Encoding.ASCII.GetBytes(target.ToLowerInvariant()).CopyTo(data, offset);
                    if (!Matches(file, Convert.ToHexString(SHA256.HashData(data))))
                        return false;
                    metadata.Add(file, data);
                }
                else if (!Matches(file, Hash(src)))
                    return false;
            }
            // Validate before writing so even a late miss leaves the full translator a clean directory.
            foreach (string file in Outputs)
            {
                token.ThrowIfCancellationRequested();
                string dst = Path.Combine(stage, file);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                if (metadata.TryGetValue(file, out var data))
                    File.WriteAllBytes(dst, data);
                else
                    File.Copy(Path.Combine(live, file), dst);
                if (!Matches(file, Hash(dst)))
                    throw new IOException("Translation changed during preparation.");
            }
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(stage, "generated-online/functions"));
            // Separate entry points keep the standard installer and clean retry intact.
            File.WriteAllText(
                Path.Combine(stage, "resume-cached.ps1"),
                script[..start] + "Write-Host 'Reusing verified base translation and manifest.'\n" + script[end..],
                Encoding.UTF8
            );
            File.WriteAllText(Path.Combine(stage, "Install.cached.ps1"), installer.Replace(call, "& ./resume-cached.ps1"), Encoding.UTF8);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }
}
