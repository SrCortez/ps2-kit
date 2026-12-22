using PS2Kit.Core.Snes;

namespace PS2Kit.App.Services;

/// <summary>
/// What the Super Nintendo section of the Apps tab needs from the Core (stage 14, hidden until the test on a PS2). Every call
/// that writes goes through the same rules as the other writes of the program (<see cref="WriteRules"/>): never in the network
/// library, the library proved again before a write.
/// </summary>
public interface ISnesBackend
{
    /// <summary>Size of one copy of the emulator (each game gets one).</summary>
    long EmulatorBytes { get; }

    /// <summary>The folder of the copies of the saves, in the program's own folder (created when missing).</summary>
    string SavesFolder { get; }

    /// <summary>The folder of ROMs kept in the settings, only to remember it (nothing is ever written there).</summary>
    string? LoadFolder();

    void SaveFolder(string? folder);

    /// <summary>"Olhar também as subpastas" (ticked by default), kept in the settings.</summary>
    bool LoadSubfolders();

    void SaveSubfolders(bool subfolders);

    /// <summary>The images of a folder of the computer and, with <paramref name="subfolders"/>, of the folders inside it. Only reads. Cancelling throws.</summary>
    IReadOnlyList<SnesRomInfo> Scan(string folder, bool subfolders, CancellationToken ct = default);

    /// <summary>The No-Intro list of Super Nintendo kept before; null when none. Throws <see cref="PS2Kit.Core.Redump.RedumpListException"/> when it no longer reads.</summary>
    PS2Kit.Core.Redump.RedumpList? LoadRomList();

    /// <summary>Checks the chosen list file and keeps a copy. Throws <see cref="PS2Kit.Core.Redump.RedumpListException"/> with the text to show.</summary>
    PS2Kit.Core.Redump.RedumpList ImportRomList(string path);

    /// <summary>Downloads the list from libretro-database and keeps it. Throws <see cref="HttpRequestException"/> or <see cref="PS2Kit.Core.Redump.RedumpListException"/>.</summary>
    Task<PS2Kit.Core.Redump.RedumpList> DownloadRomListAsync(CancellationToken ct);

    /// <summary>The games of this program on the stick. Only reads.</summary>
    IReadOnlyList<SnesInstalled> ReadStick(string root);

    /// <summary>
    /// Downloads (checked) the emulator, then writes each game, in order; <paramref name="progress"/> gets 0..1 of the whole job, the
    /// downloads up to <see cref="PS2Kit.Core.Apps.AppCenter.DownloadShare"/>. Only the download can be cancelled.
    /// </summary>
    Task<IReadOnlyList<SnesInstalled>> WriteAsync(string root, IReadOnlyList<SnesGame> games, IProgress<double>? progress, CancellationToken ct,
        Action<SnesInstalled>? written = null);

    /// <summary>The simple mode: installs the emulator as a plain app (when missing) and puts the ROMs in its own folder.</summary>
    Task<int> WriteSimpleAsync(string root, IReadOnlyList<SnesGame> games, bool withEmulator, IProgress<double>? progress, CancellationToken ct);

    /// <summary>Writes the cover of a game (<c>ART\&lt;ELF&gt;_COV.png</c>), converted to PNG like every other art.</summary>
    Task InstallCoverAsync(string root, string elfName, string imagePath);

    /// <summary>
    /// Looks for the cover of each game in the base of covers of other consoles (libretro-thumbnails) and writes the ones found as
    /// <c>ART\&lt;ELF&gt;_COV.png</c>, always redrawn. A game that already has a cover on the stick is left as it is. The list of names of
    /// the console is asked at most once in the call. Never undoes a game; only the person's cancellation throws.
    /// </summary>
    Task<SnesCoverReport> AutoCoversAsync(string root, IReadOnlyList<SnesCoverRequest> games, CancellationToken ct);

    /// <summary>Takes a game off the stick; the copies of its saves that were made first.</summary>
    Task<IReadOnlyList<string>> RemoveAsync(string root, SnesInstalled game, CancellationToken ct);

    Snes9xConfig ReadConfig(string root);

    void WriteConfig(string root, Snes9xConfig config);

    /// <summary>Copies the saves of the games to <see cref="SavesFolder"/>; the copies made.</summary>
    IReadOnlyList<string> BackupSaves(string root, IReadOnlyList<SnesInstalled> games);

    /// <summary>Puts a copy back as the save of a game; the copy kept of the save that was there (null when none).</summary>
    string? RestoreSave(string root, SnesInstalled game, string backupFile);

    PatchCheck CheckPatch(string patchPath, SnesRomInfo rom);

    /// <summary>
    /// The catalogue of translations (stage 15), asked on the internet at most once in a run and only when this is called (the
    /// section calls it when it has ROMs). Never throws: without internet, or while the catalogue is not published, it is empty.
    /// </summary>
    Task<TranslationList> TranslationsAsync(CancellationToken ct);

    /// <summary>The patch of a translation of the catalogue, downloaded to the program's cache and checked (only the cache is written).</summary>
    Task<PatchFile> DownloadTranslationAsync(CatalogTranslation translation, IProgress<double>? progress, CancellationToken ct);

    /// <summary>Opens the page of a translation group in the browser; only an https address is opened.</summary>
    void OpenPage(Uri page);
}

/// <summary>One game whose cover is looked for in the base of other consoles.</summary>
/// <param name="ElfName">The <c>SN_…ELF</c> of the game on the stick: the name of its cover.</param>
/// <param name="RomFileName">The file name of the ROM (the one inside the <c>.zip</c>, or the one on the stick).</param>
/// <param name="Title">The name the person gave the game.</param>
/// <param name="HeaderTitle">The title written inside the ROM; when null and <paramref name="RomOnStick"/> is given, it is read there.</param>
/// <param name="RomOnStick">The ROM on the stick, only read for its title.</param>
public sealed record SnesCoverRequest(string ElfName, string RomFileName, string Title, string? HeaderTitle = null, string? RomOnStick = null);

/// <summary>What became of the covers looked for: written, not in the base, and could not be checked (try again later).</summary>
public sealed record SnesCoverReport(int Put, int NotFound, int Failed)
{
    public static SnesCoverReport None { get; } = new(0, 0, 0);
}
