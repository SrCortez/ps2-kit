using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Services;

/// <summary>What the Games screen asks of the Core (wraps <see cref="AddGamesService"/> and <see cref="DriveScanner"/>; faked in tests).</summary>
public interface IGamesBackend
{
    /// <summary>
    /// Games on the drive (PS2, then the PS1 games of <c>POPS</c>) and orphan ul parts.
    /// Also deletes leftover .part files: never call while a copy is running.
    /// </summary>
    ScanResult Scan(string root);

    /// <summary>Deletes ul part files with no ul.cfg record (found again on the drive). Returns how many.</summary>
    int DeleteOrphanUlParts(string root);

    /// <summary>See <see cref="AddGamesService.PrepareAsync"/>: never call while a copy is running.</summary>
    Task<IReadOnlyList<PendingGame>> PrepareAsync(IEnumerable<string> paths, DriveTarget target, bool oldOpl, bool zso, CancellationToken ct);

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
}
