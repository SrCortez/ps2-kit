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
    /// <summary>
    /// The network library (stage 12), as accepted by <see cref="Sharing.NetworkLibrary.Accept"/>. Kept and protected from
    /// formatting even while the function is hidden; only the switch decides whether the program uses it.
    /// </summary>
    public Sharing.NetworkFolder? NetworkFolder { get; init; }

    /// <summary>
    /// The folder of the person's Super Nintendo ROMs (stage 14), only to remember it between runs: nothing is ever written there.
    /// </summary>
    public string? SnesFolder { get; init; }

    /// <summary>
    /// "Olhar também as subpastas" unticked for the Super Nintendo folder: only the folder itself is read. False (also for old
    /// files) reads the subfolders too, as the owner asked on 18/12/2026.
    /// </summary>
    public bool SnesTopFolderOnly { get; init; }

    /// <summary>
    /// "Olhar também as subpastas" unticked for the games folder (the library): only the folder itself is listed and converted.
    /// False (also for old files) reads the subfolders too, as before.
    /// </summary>
    public bool LibraryTopFolderOnly { get; init; }

    /// <summary>
    /// The folder of the PS1 fix pack the person chose (stage 16), only to remember it between runs: the program only reads
    /// there, and never writes.
    /// </summary>
    public string? Ps1FixesFolder { get; init; }

    /// <summary>
    /// "Conferir o que foi gravado no pendrive" unticked: what is written is not read back from the device (faster, and a
    /// drive that keeps a file wrong goes unnoticed). False (also for old files) keeps the check, as the owner decided on 28/12/2026.
    /// </summary>
    public bool SkipWriteCheck { get; init; }

    /// <summary>"pt", "en" or "es" chosen in the About section; null (also for old files) follows Windows. See PS2Kit.App.Language.</summary>
    public string? Language { get; init; }

    /// <summary>Opening the Apps tab asks GitHub only when the newest builds are wanted: the tested ones are fixed in the program.</summary>
    public bool ChecksAppsOnOpen() => CheckAppUpdates && NewestApps;
}
