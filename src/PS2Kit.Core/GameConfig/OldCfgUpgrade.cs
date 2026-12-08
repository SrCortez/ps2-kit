namespace PS2Kit.Core.GameConfig;

/// <summary>
/// Brings a <c>.cfg</c> written by an old OPL (0.9.x) to the current meaning: <c>$GSMSkipVideos</c> became
/// compatibility mode 4, <c>$CallbackTimer</c> is gone, and bits 6-7 of <c>$Compatibility</c> are unused.
/// </summary>
public static class OldCfgUpgrade
{
    private const int SkipVideosBit = 0x08;
    private const int ModeMask = 0x3F;

    public static bool Needs(OplCfgFile f) =>
        f.Get("$GSMSkipVideos") is not null
        || f.Get("$CallbackTimer") is not null
        || (f.GetInt("$Compatibility") & ~ModeMask) != 0;

    /// <summary>Converts the file in place; true when something changed.</summary>
    public static bool Apply(OplCfgFile f)
    {
        if (!Needs(f)) return false;
        var compat = f.GetInt("$Compatibility");
        if (f.GetInt("$GSMSkipVideos") != 0) compat |= SkipVideosBit;
        f.Remove("$GSMSkipVideos");
        f.Remove("$CallbackTimer");
        f.SetInt("$Compatibility", compat & ModeMask);
        return true;
    }
}
