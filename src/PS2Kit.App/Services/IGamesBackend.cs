using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Ul;

namespace PS2Kit.App.Services;

/// <summary>What the Games screen asks of the Core (wraps <see cref="AddGamesService"/> and <see cref="DriveScanner"/>; faked in tests).</summary>
public interface IGamesBackend
{
    /// <summary>
    /// Games on the drive (PS2, then the PS1 games of <c>POPS</c>) and orphan ul parts.
    /// Also deletes leftover .part files: never call while a copy is running.
    /// </summary>
    ScanResult Scan(string root);

    /// <summary>See <see cref="UlCfgFile.PlanOrphanDelete"/>: what "Apagar sobras…" would delete; whole games stay. Reads only.</summary>
    UlOrphanPlan PlanOrphanUlDelete(string root);

    /// <summary>See <see cref="UlCfgFile.DeleteOrphanParts"/>: deletes only what the plan allows, found again now. Returns how many.</summary>
    int DeleteOrphanUlParts(string root);

    /// <summary>See <see cref="AddGamesService.PrepareAsync"/>: never call while a copy is running.</summary>
    Task<PreparedGames> PrepareAsync(IEnumerable<string> paths, DriveTarget target, bool oldOpl, bool zso, CancellationToken ct);

    /// <summary>See <see cref="StickConverter.WhyCannotConvert"/>: null when the game can be converted. Reads only.</summary>
    string? WhyCannotConvert(DriveTarget target, InstalledGame game);

    /// <summary>See <see cref="StickConverter.Plan"/>: direction, space and refusal of one game. Reads only.</summary>
    StickConversion PlanConversion(DriveTarget target, InstalledGame game);

    /// <summary>
    /// See <see cref="StickConverter.ConvertAsync"/>: ISO to ZSO or back, in place. Throws <see cref="InvalidDataException"/>
    /// (the check failed), <see cref="PS2Kit.Core.Zso.ZsoTooLargeException"/>, <see cref="IOException"/>,
    /// <see cref="InvalidOperationException"/> (refused) or <see cref="OperationCanceledException"/>; the original stays in every case.
    /// </summary>
    Task<ConvertResult> ConvertAsync(DriveTarget target, InstalledGame game, IProgress<CopyProgress> progress, CancellationToken ct);

    /// <summary>Copies one game and installs the automatic pick of <paramref name="enabledArt"/>.</summary>
    Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, ISet<ArtType> enabledArt,
        IProgress<CopyProgress> progress, CancellationToken ct);

    /// <summary>
    /// Same, saying whether the person agreed to a copy in the network library (the disk cannot give the game a second
    /// name). Without that yes such a game is refused there. On a pendrive the flag changes nothing.
    /// </summary>
    Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, ISet<ArtType> enabledArt,
        IProgress<CopyProgress> progress, CancellationToken ct, bool copyAllowed) => AddAsync(game, target, enabledArt, progress, ct);

    /// <summary>True when the target is the network library and this game would have to be copied there (other disk, not NTFS).</summary>
    bool MustCopyToLibrary(PendingGame game, DriveTarget target) => false;

    /// <summary>Where the other names of a game of the network library are; null on a pendrive or for a game in parts.</summary>
    PS2Kit.Core.Sharing.LinkState? LinkStateOf(string root, InstalledGame game) => null;

    /// <summary>The title base (from the cache, or downloaded), loaded once and shared with the copy.</summary>
    Task<ITitleLookup> TitlesAsync(CancellationToken ct);

    /// <summary>See <see cref="StickGameEdits.Rename"/>: throws <see cref="StickEditException"/> for a refusal.</summary>
    void Rename(string root, InstalledGame game, string finalName);

    /// <summary>Writes the game list as a CSV file (see <see cref="GameListCsv.Save"/>).</summary>
    void SaveList(string path, IReadOnlyList<InstalledGame> games);

    /// <summary>Changes the title.cfg of a PS1 game: throws <see cref="StickEditException"/> when it has no folder in APPS.</summary>
    void RenamePs1(string root, InstalledGame game, string title);

    /// <summary>See <see cref="StickLeftovers.Find"/>: reads only. <paramref name="games"/> must come from a fresh <see cref="Scan"/>.</summary>
    IReadOnlyList<Leftover> FindLeftovers(string root, IReadOnlyList<InstalledGame> games);

    /// <summary>See <see cref="StickLeftovers.Delete"/>: returns one pt-BR line per item it could not delete.</summary>
    IReadOnlyList<string> DeleteLeftovers(string root, IReadOnlyList<Leftover> chosen);

    /// <summary>
    /// MD5 of the game on the drive (lowercase hex; progress 0..1). Throws <see cref="StickEditException"/> when parts of
    /// a ul game are missing, <see cref="NotSupportedException"/> for PS1.
    /// </summary>
    Task<string> HashAsync(string root, InstalledGame game, IProgress<double>? progress, CancellationToken ct);

    /// <summary>
    /// The path of the library file (ISO or ZSO) of <paramref name="game"/>: same code and same disc image size (the ISO
    /// inside a ZSO counts on both sides), or null (no library folder set, no code, or no such game). Throws
    /// <see cref="StickEditException"/> when the folder is missing or unreadable.
    /// </summary>
    Task<string?> FindInLibraryAsync(string root, InstalledGame game, CancellationToken ct);

    /// <summary>MD5 of one file (the library ISO), the same way as <see cref="HashAsync"/>.</summary>
    Task<string> HashFileAsync(string path, IProgress<double>? progress, CancellationToken ct);

    /// <summary>
    /// The Redump list the person chose before (kept in the program's data folder); null when none was chosen. Throws
    /// <see cref="PS2Kit.Core.Redump.RedumpListException"/> when the kept copy no longer reads.
    /// </summary>
    Task<PS2Kit.Core.Redump.RedumpList?> LoadRedumpAsync(CancellationToken ct);

    /// <summary>
    /// Checks the file the person chose (.dat, .xml or a .zip with one of them) and keeps a copy of it in place of the old
    /// list. Throws <see cref="PS2Kit.Core.Redump.RedumpListException"/> (with the text to show) when it is not the PS2 list;
    /// then the old list stays. Nothing is downloaded.
    /// </summary>
    Task<PS2Kit.Core.Redump.RedumpList> ImportRedumpAsync(string path, CancellationToken ct);

    /// <summary>
    /// Downloads the PS2 list from libretro-database (only when the person clicks for it) and keeps it, as <see cref="ImportRedumpAsync"/>.
    /// Throws <see cref="HttpRequestException"/> or <see cref="PS2Kit.Core.Redump.RedumpListException"/>.
    /// </summary>
    Task<PS2Kit.Core.Redump.RedumpList> DownloadRedumpAsync(CancellationToken ct);

    /// <summary>Size of the disc image of the game on the drive (the ISO inside a ZSO counts); its file size when that cannot be read.</summary>
    long ImageBytes(string root, InstalledGame game);

    /// <summary>See <see cref="StickGameEdits.PlanDelete"/>: reads only.</summary>
    DeletePlan PlanDelete(string root, InstalledGame game, IReadOnlyList<InstalledGame> all);

    /// <summary>See <see cref="StickGameEdits.Delete"/>: returns one pt-BR line per item it could not delete.</summary>
    IReadOnlyList<string> Delete(string root, DeletePlan plan);

    /// <summary>See <see cref="GameConfigStore.Load"/>: throws <see cref="StickEditException"/> when the stick cannot be read.</summary>
    GameConfigData LoadConfig(string root, GameCode code);

    /// <summary>See <see cref="GameConfigStore.Save"/>: throws <see cref="StickEditException"/> (message ready to show).</summary>
    void SaveConfig(string root, GameCode code, GameSettings settings);

    /// <summary>See <see cref="GameConfigStore.Remove"/>: deletes the game's .cfg only.</summary>
    void RemoveConfig(string root, GameCode code);

    /// <summary>See <see cref="Ps1CheatsStore.Load"/>: the <c>CHEATS.TXT</c> of a PS1 game; throws <see cref="StickEditException"/>.</summary>
    Ps1Config LoadPs1Config(string root, InstalledGame game);

    /// <summary>See <see cref="Ps1CheatsStore.Save"/>: writes it in the folder of every disc; throws <see cref="StickEditException"/> (message ready to show).</summary>
    void SavePs1Config(string root, InstalledGame game, Ps1Settings settings);

    /// <summary>The folder of the PS1 fix pack chosen before (stage 16); null when none.</summary>
    string? LoadPs1FixesFolder();

    /// <summary>Remembers the folder of the PS1 fix pack.</summary>
    void SavePs1FixesFolder(string? folder);

    /// <summary>See <see cref="Ps1FixPackReader.Read"/>: reads the pack, never writes in it; throws <see cref="StickEditException"/>.</summary>
    Ps1FixPack ReadPs1FixPack(string folder, CancellationToken ct);

    /// <summary>See <see cref="Ps1FixMatcher.Match"/>, with the table inside the program.</summary>
    Ps1FixMatches MatchPs1Fixes(Ps1FixPack pack, InstalledGame game);

    /// <summary>See <see cref="Ps1FixStore.Status"/>: reads the stick; throws <see cref="StickEditException"/>.</summary>
    Ps1FixStatus Ps1FixStatus(string root, InstalledGame game);

    /// <summary>See <see cref="Ps1FixStore.Plan"/>: reads the stick; throws <see cref="StickEditException"/>.</summary>
    Ps1FixPlan PlanPs1Fix(string root, InstalledGame game, Ps1FixMatch match);

    /// <summary>See <see cref="Ps1FixStore.Apply"/>: throws <see cref="StickEditException"/> (message ready to show).</summary>
    void ApplyPs1Fix(string root, InstalledGame game, Ps1FixPlan plan, CancellationToken ct);

    /// <summary>See <see cref="Ps1FixStore.Undo"/>: one line per thing that stayed; throws <see cref="StickEditException"/>.</summary>
    IReadOnlyList<string> UndoPs1Fix(string root, InstalledGame game);

    /// <summary>See <see cref="VmcStore.CreateAsync"/>: throws <see cref="StickEditException"/>, <see cref="ArgumentException"/> or <see cref="InvalidOperationException"/> with a message ready to show.</summary>
    Task<VmcEntry> CreateVmcAsync(string root, string name, int sizeMb, CancellationToken ct);

    /// <summary>See <see cref="GameConfigStore.LoadCheats"/>.</summary>
    CheatParse LoadCheats(string root, GameCode code);

    /// <summary>See <see cref="GameConfigStore.SaveCheats"/>: no cheats deletes the file.</summary>
    void SaveCheats(string root, GameCode code, string title, IReadOnlyList<Cheat> cheats);

    /// <summary>The collection of widescreen cheats is registered and switched on.</summary>
    bool HasWideCheats { get; }

    /// <summary>Where they come from ("github.com/owner/repo"); empty without one.</summary>
    string WideCheatSource { get; }

    /// <summary>
    /// Looks for the widescreen cheat of one game (see <see cref="WideCheatClient.FindAsync"/>). Reads the game on the drive, to
    /// compare its edition, and the internet; writes nothing on the drive.
    /// </summary>
    Task<WideCheatAnswer> FindWideCheatAsync(InstalledGame game, CancellationToken ct);

    /// <summary>Codes of the .cfg files written by an old OPL (see <see cref="GameConfigStore.FindOld"/>).</summary>
    IReadOnlyList<GameCode> FindOldConfigs(string root);

    /// <summary>Converts those files to the format of the current OPL; returns how many changed.</summary>
    int UpgradeConfigs(string root, IReadOnlyList<GameCode> codes);

    /// <summary>See <see cref="StickArtFiller.FillAsync"/>: only the cancellation throws.</summary>
    Task<ArtFillReport> FillArtAsync(string root, IReadOnlyList<InstalledGame> games, IProgress<ArtFillProgress>? progress,
        CancellationToken ct);

    /// <summary>
    /// See <see cref="UlRepair.Examine"/>: reads the split games and builds the repair lines. Reads only. A title base that fails to load
    /// counts as no base (the names come from the parts). Throws <see cref="StickEditException"/> when ul.cfg cannot be read.
    /// </summary>
    Task<UlRepairPlan> ExamineUlAsync(string root, CancellationToken ct);

    /// <summary>See <see cref="UlRepair.Apply"/>: writes the chosen lines with a kept copy. Throws <see cref="StickEditException"/>.</summary>
    Task<UlRepairResult> RepairUlAsync(UlRepairPlan plan, IReadOnlyList<UlChoice> choices, CancellationToken ct);

    /// <summary>See <see cref="UlRepairUndo.Latest"/>: the repair that "Devolver o ul.cfg antigo…" would undo, or null. Reads only.</summary>
    UlUndoInfo? LatestUlRepair(string root);

    /// <summary>See <see cref="UlRepairUndo.Undo"/>. Throws <see cref="StickEditException"/>.</summary>
    UlUndoResult UndoUlRepair(string root, UlUndoInfo info);
}
