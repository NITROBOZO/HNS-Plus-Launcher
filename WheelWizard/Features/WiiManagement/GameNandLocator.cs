using WheelWizard.Dolphin.Paths;
using WheelWizard.HnsPlus;
using WheelWizard.Recomp;
using WheelWizard.Settings;

namespace WheelWizard.WiiManagement;

public enum GameNandKind
{
    /// <summary>Dolphin's own NAND, for Retro Rewind in Dolphin.</summary>
    Dolphin,

    /// <summary>WiiCompiled shares Dolphin's live NAND.</summary>
    WiiCompiledShared,

    /// <summary>WiiCompiled uses Wheel Wizard's copy of Dolphin's NAND.</summary>
    WiiCompiledCopy,

    /// <summary>WiiCompiled uses its own private NAND.</summary>
    WiiCompiledPrivate,
}

public sealed record GameNand(string FolderPath, GameNandKind Kind);

/// <summary>
/// The NAND the game reads its Wii data from (licenses, Miis, RRRating.pul, RRFriend.pul) in the active mode. In
/// WiiCompiled mode that is not Dolphin's NAND unless sharing is on, so reading Dolphin's would show stale or missing data.
/// </summary>
public interface IGameNandLocator
{
    GameNand Current { get; }
}

public sealed class GameNandLocator(
    ISettingsManager settings,
    IRecompPaths recompPaths,
    IDolphinPaths dolphinPaths,
    IRecompDolphinDataService? recompDolphinData = null
) : IGameNandLocator
{
    public GameNand Current => Resolve(settings, recompPaths, dolphinPaths, recompDolphinData);

    public static GameNand Resolve(
        ISettingsManager settings,
        IRecompPaths recompPaths,
        IDolphinPaths dolphinPaths,
        IRecompDolphinDataService? recompDolphinData
    )
    {
        if (!settings.IsRecompModeActive())
        {
            if (HnsState.IsHnsApp && string.IsNullOrWhiteSpace(dolphinPaths.UserFolderPath))
                return new(HnsState.Nand, GameNandKind.Dolphin);
            return new(dolphinPaths.WiiFolderPath, GameNandKind.Dolphin);
        }

        if (recompDolphinData?.NandFolderPath is { } selectedNand)
        {
            var kind = recompDolphinData.IsSharingEnabled ? GameNandKind.WiiCompiledShared : GameNandKind.WiiCompiledCopy;
            return new(selectedNand, kind);
        }

        return new(recompPaths.PrivateNandFolderPath, GameNandKind.WiiCompiledPrivate);
    }
}
