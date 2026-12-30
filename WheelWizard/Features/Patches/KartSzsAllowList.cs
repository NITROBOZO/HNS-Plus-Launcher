using System.Reflection;
using System.Text.Json;

namespace WheelWizard.Features.Patches;

public static class KartSzsAllowList
{
    private static readonly Lazy<HashSet<string>> s_allowedNames = new(LoadAllowedNames);

    public static bool IsAllowedFullCharacterOrKart(string fileName) => s_allowedNames.Value.Contains(fileName);

    // Retro Rewind's character slots: ma_bike-pc-6.szs, pc-6-allkart.szs. No disc has
    // them, and HNS Plus uses them whole in place of the character's own files.
    private static readonly System.Text.RegularExpressions.Regex s_characterSlot = new(
        @"^([sml](df|[a-e])_(kart|bike)(_red|_blue)?-)?(mr|bpc|wl|kp|bds|ka|bmr|lg|ko|dk|ys|wr|blg|kk|nk|ds|pc|ca|dd|kt|jr|bk|fk|rs)-[0-9]{1,3}(-allkart)?(_[24]|_BT)?[.]szs$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant
    );

    public static bool IsCharacterSlot(string fileName) => s_characterSlot.IsMatch(fileName);

    private static HashSet<string> LoadAllowedNames()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName =
            assembly
                .GetManifestResourceNames()
                .FirstOrDefault(name => name.EndsWith("allowed-kart-szs.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException("Embedded kart SZS allow-list was not found.");
        using var stream =
            assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException("Embedded kart SZS allow-list was not found.");
        var names = JsonSerializer.Deserialize<string[]>(stream) ?? [];
        return new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
    }
}
