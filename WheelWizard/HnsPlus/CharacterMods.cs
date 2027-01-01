using System.IO;
using System.Text.RegularExpressions;
using WheelWizard.Mods;

namespace WheelWizard.HnsPlus;

// Mods that change a character each get a folder of their own, so that several for the same
// character can be there at once. The game offers them with L and R on its character page,
// by the folder's name. The number before ~ is their order, it does not show it.
internal static partial class CharacterMods
{
    const string Who = "mr|bpc|wl|kp|bds|ka|bmr|lg|ko|dk|ys|wr|blg|kk|nk|ds|pc|ca|dd|kt|jr|bk|fk|rs";

    [GeneratedRegex(
        @"^(?:[sml](?:[a-e]|df)_(?:kart|bike)(?:_blue|_red)?-(?:"
            + Who
            + @")(?:-\d+)?(?:_\w+)?\.szs|(?:"
            + Who
            + @")(?:-\d+)?(?:-allkart(?:_BT)?\.szs|(?:_menu)?\.brres))$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex Model();

    [GeneratedRegex(@"^(?:" + Who + @")(?:-\d+)?(?:-css)?\.tpl$", RegexOptions.IgnoreCase)]
    private static partial Regex Picture();

    [GeneratedRegex(@"\.(?:b?rwsd|b?rbnk|b?rseq|b?rwav|revo_kart\.szs)$", RegexOptions.IgnoreCase)]
    private static partial Regex Sound();

    // What the game has no use for. It would only fill the card.
    [GeneratedRegex(
        @"\.(?:png|jpe?g|gif|bmp|webp|psd|wav|mp3|ogg|flac|mp4|zip|7z|rar|pdf|url|blend|dae|obj|fbx|txt|md|ini|docx?)$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex Useless();

    internal sealed record Folder(string Mod, string Name, IReadOnlyList<string> Files);

    internal static bool IsUseless(string path) => Useless().IsMatch(path);

    internal static bool Belongs(string path)
    {
        string name = Path.GetFileName(path);
        return Model().IsMatch(name) || Picture().IsMatch(name) || Sound().IsMatch(name);
    }

    // The game leaves the same folders out: models for the award, and what a mod says not to install.
    internal static bool IsUnused(string root, string path) =>
        (Path.GetDirectoryName(Path.GetRelativePath(root, path)) ?? "")
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(d =>
                d.Equals("Award", StringComparison.OrdinalIgnoreCase) || d.Contains("not install", StringComparison.OrdinalIgnoreCase)
            );

    internal static List<Folder> Find(IModManager manager, IModPaths paths)
    {
        var found = new List<Folder>();
        foreach (var mod in manager.Mods.Where(m => m.IsEnabled))
        {
            string root = Path.Combine(paths.RootFolderPath, mod.Title);
            if (string.IsNullOrWhiteSpace(mod.Title) || !Directory.Exists(root))
                continue;
            var files = Directory
                .EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Where(f => Belongs(f) && !IsUnused(root, f))
                .OrderBy(f => f, StringComparer.Ordinal)
                .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (files.Any(f => Model().IsMatch(Path.GetFileName(f))))
                found.Add(new(mod.Title, $"{found.Count + 1:00}~{Plain(mod.Title)}", files));
        }
        return found;
    }

    // Letters every card, Riivolution and the game's own font have.
    static string Plain(string title)
    {
        var text = string.Concat(title.Normalize(System.Text.NormalizationForm.FormKD).Where(c => c is >= ' ' and < (char)127));
        text = text.Replace('~', '-').Trim();
        text = (text.Length > 40 ? text[..40] : text).TrimEnd(' ', '.');
        return text.Length == 0 ? "Mod" : text;
    }
}
