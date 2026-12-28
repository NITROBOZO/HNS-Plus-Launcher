namespace WheelWizard.Features.Patches;

public static class LooseBrsarPatchFileName
{
    private static readonly System.IO.Abstractions.IPath NativePath = new Testably.Abstractions.RealFileSystem().Path;

    public static bool TryGetNormalizedFileName(string fileName, out string normalizedFileName)
    {
        normalizedFileName = string.Empty;

        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        var extension = NativePath.GetExtension(fileName).ToLowerInvariant();
        if (extension is not (".brwsd" or ".brbnk" or ".brseq"))
            return false;

        var stem = fileName.AsSpan(0, fileName.Length - extension.Length);
        // Preserve archive group names until the user's sound bank is available.
        if (
            stem.StartsWith("GRP_", StringComparison.OrdinalIgnoreCase)
            && stem.Length > 4
            && stem.IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_".AsSpan()) < 0
        )
        {
            normalizedFileName = stem.ToString().ToUpperInvariant() + extension;
            return true;
        }

        bool bracket = !stem.IsEmpty && stem[0] == '[';
        if (bracket)
            stem = stem[1..];
        int n = 0;
        while (n < stem.Length && char.IsAsciiDigit(stem[n]))
            n++;
        if (n == 0 || !int.TryParse(stem[..n], out int fileId))
            return false;
        if (
            bracket
                ? n == stem.Length || stem[n] != ']'
                : n < stem.Length && !char.IsWhiteSpace(stem[n]) && stem[n] is not ('_' or '-' or '.')
        )
            return false;

        normalizedFileName = $"{fileId}{extension}";
        return true;
    }
}
