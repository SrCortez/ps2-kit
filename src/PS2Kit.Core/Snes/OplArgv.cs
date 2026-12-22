using PS2Kit.Core.Apps;

namespace PS2Kit.Core.Snes;

/// <summary>
/// <c>Ready</c>: the stick has the OPL this program installs (the tested build or a newer one), which reads <c>argv1</c> from
/// <c>title.cfg</c>. <c>OplMissing</c>: no OPL in <c>APPS</c>. <c>OplUnknown</c>: an OPL whose version is unknown or older.
/// </summary>
public enum OplArgvState { Ready, OplMissing, OplUnknown }

/// <summary>
/// Whether the OPL of the stick opens a Super Nintendo game straight away. OPL 1.1.0 (2021) has no <c>argv1</c>: there the item
/// would open the emulator's own list. The program never switches to the simple mode by itself; it says so and the person chooses.
/// </summary>
public static class OplArgv
{
    public static string MissingText => Texts.OplArgv_Missing;
    public static string UnknownText => Texts.OplArgv_Unknown;

    public static OplArgvState Check(IReadOnlyList<StickApp> onStick)
    {
        var opl = onStick.Where(a => "opl".Equals(a.AppId, StringComparison.OrdinalIgnoreCase)).ToList();
        if (opl.Any(a => a.State is AppState.UpToDate or AppState.NewerThanTested)) return OplArgvState.Ready;
        return opl.Count > 0 || onStick.Any(LooksLikeOpl) ? OplArgvState.OplUnknown : OplArgvState.OplMissing;
    }

    /// <summary>The text of a state; null when ready.</summary>
    public static string? TextOf(OplArgvState state) => state switch
    {
        OplArgvState.OplMissing => MissingText,
        OplArgvState.OplUnknown => UnknownText,
        _ => null,
    };

    /// <summary>An OPL the person installed by hand (another folder or name): its version is unknown.</summary>
    private static bool LooksLikeOpl(StickApp app) =>
        app.Boot.Contains("OPNPS2LD", StringComparison.OrdinalIgnoreCase) || app.Title.Contains("Open PS2 Loader", StringComparison.OrdinalIgnoreCase)
        || app.Title.Equals("OPL", StringComparison.OrdinalIgnoreCase);
}
