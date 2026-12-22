using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Cso;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Net;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Redump;
using PS2Kit.Core.Sharing;
using PS2Kit.Core.Ul;
using PS2Kit.Core.Zso;

namespace PS2Kit.App.Services;

/// <summary>Real backend. The title list is the program's one <see cref="SharedTitles"/>, loaded on first use (from the cache, or downloaded).</summary>
/// <param name="libraryFolder">The library folder of the settings (read at each use, so a change is seen); null without one.</param>
/// <param name="loadLibrary">Reads the library folder (the index shared with the update screen); needed only to compare copies.</param>
/// <param name="wide">Downloads widescreen cheats; null or switched off: the cheat window has no such button.</param>
/// <param name="rules">The network library rule: what is closed there, and the proof before each write. Null: no library
/// (every target is a pendrive, as before stage 12); the program always gives it.</param>
/// <param name="fixesFolder">Reads and keeps the folder of the PS1 fix pack (stage 16) in the settings; nothing kept when null.</param>
/// <param name="fixStore">Applies and undoes PS1 fixes; the default store when null.</param>
/// <param name="fixTable">Our table of a fix pack; the one inside the program when null.</param>
public sealed class GamesBackend(SharedTitles titles, ArtCatalog catalog, ArtCatalog ps1Catalog, ArtInstaller installer,
    Func<string?>? libraryFolder = null,
    Func<string, CancellationToken, Task<IReadOnlyList<LibraryGame>>>? loadLibrary = null,
    GameConfigStore? configStore = null, VmcStore? vmcStore = null, WideCheatClient? wide = null,
    RomLists? romLists = null, WriteRules? rules = null,
    (Func<string?> Load, Action<string?> Save)? fixesFolder = null, Ps1FixStore? fixStore = null, Ps1FixTable? fixTable = null) : IGamesBackend
{
    /// <summary>Proves the network library again right before a write; nothing for a pendrive.</summary>
    private void Require(string root) => rules?.Require(root);

    /// <summary>Refuses, in the network library, what is closed there (the screen already hides it: this is the second lock).</summary>
    private void Closed(string root, TargetAction action)
    {
        if (rules?.WhyNot(root, action) is { } why) throw new NetworkLibraryException(why);
    }

    /// <summary>A game in parts (ul.cfg) is only listed in the network library.</summary>
    private void NotUl(string root, InstalledGame game)
    {
        if (game.Storage == GameStorage.Ul && rules?.IsLibrary(root) == true) throw new NetworkLibraryException(Strings.Net_UlOnlyListed);
        if (game.Storage == GameStorage.Ps1) Closed(root, TargetAction.Ps1);
    }

    private ITargetFiles FilesFor(string root) => rules?.FilesFor(root) ?? PermanentFiles.Instance;

    // The list the person chose, kept in the data folder; read once and kept while the program runs.
    private readonly RomLists _lists = romLists ?? new RomLists(Path.Combine(PS2Kit.Core.Cache.AppPaths.DataDir, "redump"), null);
    private readonly VmcStore _vmcs = vmcStore ?? new VmcStore(FragmentationChecker.CountExtents);
    private readonly GameConfigStore _config = configStore ?? new GameConfigStore(vmcStore ?? new VmcStore(FragmentationChecker.CountExtents));

    private AddGamesService? _service;
    private TitleDatabase? _serviceTitles;
    // The title list lets a translation whose code the art source lacks borrow the art of the original code.
    private readonly StickArtFiller _filler = new(catalog, ps1Catalog, installer, async ct => await titles.GetAsync(ct).ConfigureAwait(false));

    public async Task<ITitleLookup> TitlesAsync(CancellationToken ct) => await TitleBaseAsync(ct).ConfigureAwait(false);

    private Task<TitleDatabase> TitleBaseAsync(CancellationToken ct) => titles.GetAsync(ct);

    private async Task<AddGamesService> ServiceAsync(CancellationToken ct)
    {
        var loaded = await TitleBaseAsync(ct).ConfigureAwait(false);
        // Kept only for the list it was built with: a list that came back empty (no internet) is replaced later by the real
        // one, and the service must follow. Racing callers may each build one; they are equivalent, so the last one wins.
        if (_service is { } ready && ReferenceEquals(_serviceTitles, loaded)) return ready;
        var service = new AddGamesService(loaded, catalog, installer, new GameCopier { FilesFor = FilesFor }) { FilesFor = FilesFor };
        if (loaded.Count > 0)
        {
            _serviceTitles = loaded;
            _service = service;
        }
        return service;
    }

    public ScanResult Scan(string root)
    {
        Require(root);   // the scan removes the program's own .part files: nothing is read nor removed if the rule refuses
        var scan = DriveScanner.ScanWithCleanup(root, FilesFor(root));
        var ps1 = Ps1OnStick.Scan(root).Select(g => WithTitleCfg(root, g)).ToList();
        return ps1.Count == 0 ? scan : scan with { Games = [.. scan.Games, .. ps1] };
    }

    /// <summary>The list shows the name OPL shows: the <c>title=</c> of the game's title.cfg, when there is one.</summary>
    private static InstalledGame WithTitleCfg(string root, InstalledGame game) =>
        Ps1OnStick.AppsFolder(root, game) is { } apps && Ps1Title.Read(apps) is { Length: > 0 } title ? game with { Title = title } : game;

    public async Task<UlRepairPlan> ExamineUlAsync(string root, CancellationToken ct)
    {
        var known = await UlTitlesAsync(ct).ConfigureAwait(false);
        return await Task.Run(() => UlRepair.Examine(root, known, null, ct), ct).ConfigureAwait(false);
    }

    public async Task<UlRepairResult> RepairUlAsync(UlRepairPlan plan, IReadOnlyList<UlChoice> choices, CancellationToken ct)
    {
        Closed(plan.Root, TargetAction.SplitForOldOpl);
        var known = await UlTitlesAsync(ct).ConfigureAwait(false);
        return await Task.Run(() => UlRepair.Apply(plan, choices, known), ct).ConfigureAwait(false);
    }

    /// <summary>The title base only helps to find a name: without internet the repair goes on without it.</summary>
    private async Task<ITitleLookup?> UlTitlesAsync(CancellationToken ct)
    {
        try
        {
            return await TitleBaseAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                                   or System.Text.Json.JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    public UlUndoInfo? LatestUlRepair(string root) => UlRepairUndo.Latest(root);

    public UlUndoResult UndoUlRepair(string root, UlUndoInfo info)
    {
        Closed(root, TargetAction.SplitForOldOpl);
        return UlRepairUndo.Undo(root, info);
    }

    public void SaveList(string path, IReadOnlyList<InstalledGame> games) => GameListCsv.Save(path, games);

    public void RenamePs1(string root, InstalledGame game, string title)
    {
        Closed(root, TargetAction.Ps1);
        if (Ps1OnStick.AppsFolder(root, game) is not { } apps) throw new StickEditException(Strings.Games_RenamePs1NoApps);
        try { Ps1Title.Write(apps, title); }
        catch (FileNotFoundException) { throw new StickEditException(Strings.Games_RenamePs1NoApps); }
        catch (ArgumentException e) { throw new StickEditException(e.Message); }
    }

    public IReadOnlyList<Leftover> FindLeftovers(string root, IReadOnlyList<InstalledGame> games) => StickLeftovers.Find(root, games);

    public IReadOnlyList<string> DeleteLeftovers(string root, IReadOnlyList<Leftover> chosen)
    {
        Require(root);
        return StickLeftovers.Delete(root, chosen, FilesFor(root));
    }

    public async Task<string> HashAsync(string root, InstalledGame game, IProgress<double>? progress, CancellationToken ct)
    {
        var files = await Task.Run(() => GameHasher.FilesOf(root, game), ct).ConfigureAwait(false);
        return await GameHasher.Md5Async(files, progress, ct).ConfigureAwait(false);
    }

    public Task<string> HashFileAsync(string path, IProgress<double>? progress, CancellationToken ct) =>
        GameHasher.Md5Async([path], progress, ct);

    public async Task<string?> FindInLibraryAsync(string root, InstalledGame game, CancellationToken ct)
    {
        if (game.Code is not { } code || libraryFolder?.Invoke() is not { Length: > 0 } folder || loadLibrary is null) return null;
        if (!Directory.Exists(folder)) throw new StickEditException(Strings.Hash_LibraryMissing);
        IReadOnlyList<LibraryGame> games;
        try
        {
            games = await loadLibrary(folder, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            // Whatever went wrong reading the library (drive gone, broken index, no access): say so in the window.
            throw new StickEditException(Strings.Hash_LibraryReadFailed);
        }
        var sameCode = games.Where(g => g.Problem is null && g.Code is { } c
            && string.Equals(c.Value, code.Value, StringComparison.OrdinalIgnoreCase)).ToList();
        if (sameCode.Count == 0) return null;
        // Achado no teste real de 06/12/2026: um ZSO de um lado e a ISO do outro nunca tinham o mesmo tamanho de arquivo.
        // Compara-se o tamanho da imagem do disco; o MD5 também é o da ISO de dentro do ZSO.
        return await Task.Run(() =>
        {
            var size = GameHasher.IsoLength(root, game);
            return sameCode.FirstOrDefault(g => ImageSize(g) == size)?.Path;
        }, ct).ConfigureAwait(false);
    }

    // The lists are shared with the other screens: one downloaded or chosen there is the one used here (read again only when its file changed).
    public Task<RedumpList?> LoadRedumpAsync(CancellationToken ct) => Task.Run(() => _lists.Load(RomListKind.Ps2, ct), ct);

    public Task<RedumpList> ImportRedumpAsync(string path, CancellationToken ct) => Task.Run(() => _lists.Import(RomListKind.Ps2, path, ct), ct);

    public Task<RedumpList> DownloadRedumpAsync(CancellationToken ct) => _lists.DownloadAsync(RomListKind.Ps2, ct);

    public long ImageBytes(string root, InstalledGame game)
    {
        try { return GameHasher.IsoLength(root, game); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidZsoException or InvalidCsoException
                                      or StickEditException or NotSupportedException) { return game.SizeBytes; }
    }

    /// <summary>Disc image size of a library file; -1 when it cannot be read now (then it is not the match).</summary>
    private static long ImageSize(LibraryGame g)
    {
        if (!GameSource.IsWrapped(GameSource.KindOf(g.Path))) return g.SizeBytes;
        try { return GameHasher.IsoLength(g.Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidZsoException or InvalidCsoException) { return -1; }
    }

    public GameConfigData LoadConfig(string root, GameCode code) => _config.Load(root, code);

    public void SaveConfig(string root, GameCode code, GameSettings settings)
    {
        Require(root);
        _config.Save(root, code, settings);
    }

    public void RemoveConfig(string root, GameCode code)
    {
        Require(root);
        _config.Remove(root, code);
    }

    public Ps1Config LoadPs1Config(string root, InstalledGame game) => Ps1CheatsStore.Load(root, game);

    public void SavePs1Config(string root, InstalledGame game, Ps1Settings settings)
    {
        Closed(root, TargetAction.Ps1);
        Ps1CheatsStore.Save(root, game, settings);
    }

    // ---- Correções prontas de PS1 (stage 16): closed in the network library, like everything of PS1.

    private readonly Ps1FixStore _fixes = fixStore ?? new Ps1FixStore();
    private readonly Lazy<Ps1FixTable> _fixTable = new(() => fixTable ?? Ps1FixTable.Load());

    public string? LoadPs1FixesFolder() => fixesFolder?.Load();

    public void SavePs1FixesFolder(string? folder) => fixesFolder?.Save(folder);

    public Ps1FixPack ReadPs1FixPack(string folder, CancellationToken ct) => new Ps1FixPackReader().Read(folder, ct);

    public Ps1FixMatches MatchPs1Fixes(Ps1FixPack pack, InstalledGame game) => Ps1FixMatcher.Match(pack, game.Code, game.Title, _fixTable.Value);

    public Ps1FixStatus Ps1FixStatus(string root, InstalledGame game)
    {
        Closed(root, TargetAction.Ps1);
        return _fixes.Status(root, game);
    }

    public Ps1FixPlan PlanPs1Fix(string root, InstalledGame game, Ps1FixMatch match)
    {
        Closed(root, TargetAction.Ps1);
        return _fixes.Plan(root, game, match);
    }

    public void ApplyPs1Fix(string root, InstalledGame game, Ps1FixPlan plan, CancellationToken ct)
    {
        Closed(root, TargetAction.Ps1);
        _fixes.Apply(root, game, plan, ct);
    }

    public IReadOnlyList<string> UndoPs1Fix(string root, InstalledGame game)
    {
        Closed(root, TargetAction.Ps1);
        return _fixes.Undo(root, game);
    }

    public Task<VmcEntry> CreateVmcAsync(string root, string name, int sizeMb, CancellationToken ct)
    {
        Require(root);
        return _vmcs.CreateAsync(root, name, sizeMb, ct, FilesFor(root));
    }

    public CheatParse LoadCheats(string root, GameCode code) => _config.LoadCheats(root, code);

    public void SaveCheats(string root, GameCode code, string title, IReadOnlyList<Cheat> cheats)
    {
        Require(root);
        _config.SaveCheats(root, code, title, cheats);
    }

    public bool HasWideCheats => wide is { Enabled: true };

    public string WideCheatSource => wide?.SourceName ?? "";

    public Task<WideCheatAnswer> FindWideCheatAsync(InstalledGame game, CancellationToken ct) =>
        wide is null || game.Code is not { } code ? throw new InvalidOperationException(Strings.Games_NoWideSource)
            : wide.FindAsync(code, () => BootElf.Of(game, ct), ct);

    public IReadOnlyList<GameCode> FindOldConfigs(string root) => _config.FindOld(root);

    public int UpgradeConfigs(string root, IReadOnlyList<GameCode> codes)
    {
        Require(root);
        return _config.UpgradeAll(root, codes);
    }

    public UlOrphanPlan PlanOrphanUlDelete(string root) => UlCfgFile.PlanOrphanDelete(root);

    public int DeleteOrphanUlParts(string root)
    {
        Closed(root, TargetAction.SplitForOldOpl);
        return UlCfgFile.DeleteOrphanParts(root);
    }

    public async Task<PreparedGames> PrepareAsync(IEnumerable<string> paths, DriveTarget target, bool oldOpl, bool zso, CancellationToken ct)
    {
        if (oldOpl) Closed(target.Root, TargetAction.SplitForOldOpl);
        if (zso) Closed(target.Root, TargetAction.Convert);
        Require(target.Root);   // the scan of the target removes the program's own .part files
        var service = await ServiceAsync(ct).ConfigureAwait(false);
        return await service.PrepareAsync(paths, target, oldOpl, ct, zso: zso).ConfigureAwait(false);
    }

    public string? WhyCannotConvert(DriveTarget target, InstalledGame game) => StickConverter.WhyCannotConvert(target, game);

    public StickConversion PlanConversion(DriveTarget target, InstalledGame game) => StickConverter.Plan(target, game);

    public Task<ConvertResult> ConvertAsync(DriveTarget target, InstalledGame game, IProgress<CopyProgress> progress,
        CancellationToken ct)
    {
        Closed(target.Root, TargetAction.Convert);
        return StickConverter.ConvertAsync(target, game, progress, ct);
    }

    public Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, ISet<ArtType> enabledArt,
        IProgress<CopyProgress> progress, CancellationToken ct) => AddAsync(game, target, enabledArt, progress, ct, copyAllowed: false);

    public async Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, ISet<ArtType> enabledArt,
        IProgress<CopyProgress> progress, CancellationToken ct, bool copyAllowed)
    {
        var service = await ServiceAsync(ct).ConfigureAwait(false);
        if (rules?.IsLibrary(target.Root) != true)
            return await service.AddAsync(game, target, ArtPickMode.Random, enabledArt, progress, ct).ConfigureAwait(false);

        if (game.OldOpl) Closed(target.Root, TargetAction.SplitForOldOpl);
        if (WhyNotInLibrary(game) is { } why) throw new NetworkLibraryException(why);
        Require(target.Root);
        // A .zso stays .zso and an .iso stays .iso: nothing is converted on the way.
        var asIs = game with { OldOpl = false, Zso = game.Disc!.Source == SourceKind.Zso };
        var link = WriteRules.CanLink(game.Disc.IsoPath, target.Root);
        if (!link && !copyAllowed) throw new NetworkLibraryException(Strings.Net_CopyNotAllowed);
        // A second name takes no space: the space check of the copy does not apply to it.
        var to = link ? target with { FreeBytes = long.MaxValue } : DriveTarget.FromRoot(target.Root) with { Naming = target.Naming };
        return await service.AddAsync(asIs, to, ArtPickMode.Random, enabledArt, progress, ct,
            link ? PlaceLinkAsync : null).ConfigureAwait(false);
    }

    /// <summary>Why a game cannot enter the network library as it is (pt-BR); null when it can.</summary>
    private static string? WhyNotInLibrary(PendingGame game) =>
        game.Disc is not { } disc || disc.Source is not (SourceKind.Iso or SourceKind.Zso) || OpticalDrives.IsDevicePath(disc.IsoPath)
            ? WriteRules.ClosedText(TargetAction.OtherSource) : null;

    public bool MustCopyToLibrary(PendingGame game, DriveTarget target) =>
        rules?.IsLibrary(target.Root) == true && game.Disc is { } disc && WhyNotInLibrary(game) is null
        && !WriteRules.CanLink(disc.IsoPath, target.Root);

    /// <summary>The game enters the network library as a second name of its file: nothing is copied or written into it.</summary>
    private Task<CopyResult> PlaceLinkAsync(DiscInfo disc, string title, DriveTarget target, CopyMode mode,
        IProgress<CopyProgress>? progress, CancellationToken ct) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        Require(target.Root);
        var final = rules!.Rule.RequireInside(rules.Library!, target.GamePath(disc, title, mode));
        GameLink.Create(disc.IsoPath, final);
        return new CopyResult(final, null);
    }, ct);

    public void Rename(string root, InstalledGame game, string finalName)
    {
        NotUl(root, game);
        Require(root);
        StickGameEdits.Rename(root, game, finalName, FilesFor(root));
    }

    public DeletePlan PlanDelete(string root, InstalledGame game, IReadOnlyList<InstalledGame> all) =>
        StickGameEdits.PlanDelete(root, game, all);

    public IReadOnlyList<string> Delete(string root, DeletePlan plan)
    {
        NotUl(root, plan.Game);
        Require(root);
        return StickGameEdits.Delete(root, plan, FilesFor(root));
    }

    public LinkState? LinkStateOf(string root, InstalledGame game) =>
        rules?.IsLibrary(root) == true && game.Storage is GameStorage.IsoDvd or GameStorage.IsoCd
            ? GameLink.StateOf(game.Path, rules.GamesFolders()) : null;

    public Task<ArtFillReport> FillArtAsync(string root, IReadOnlyList<InstalledGame> games, IProgress<ArtFillProgress>? progress,
        CancellationToken ct)
    {
        Require(root);
        return _filler.FillAsync(root, games, progress, ct);
    }
}
