namespace PS2Kit.Core.Settings;

/// <summary>
/// The program settings. <paramref name="CheckAppUpdates"/>: look for new versions of the apps when the Apps tab opens (on by default,
/// also for old files). <paramref name="NewestApps"/>: "Instalar" brings the newest build of OPL and wLaunchELF instead of the one
/// tested with this PS2 Kit (off by default, also for old files). <paramref name="CheckProgramUpdates"/>: when the program opens, ask
/// GitHub (at most once a day) whether there is a newer PS2 Kit (on by default, also for old files).
/// </summary>
public sealed record AppSettings(string? LibraryFolder, string? Ps1Folder = null, bool CheckAppUpdates = true, bool NewestApps = false,
    bool CheckProgramUpdates = true)
{
    /// <summary>Opening the Apps tab asks GitHub only when the newest builds are wanted: the tested ones are fixed in the program.</summary>
    public bool ChecksAppsOnOpen() => CheckAppUpdates && NewestApps;
}
