using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Net;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Ul;
using PS2Kit.Core.Zso;

namespace PS2Kit.App.Services;

/// <summary>Real backend. The title list is the program's one <see cref="SharedTitles"/>, loaded on first use (from the cache, or downloaded).</summary>
/// <param name="libraryFolder">The library folder of the settings (read at each use, so a change is seen); null without one.</param>
/// <param name="loadLibrary">Reads the library folder (the index shared with the update screen); needed only to compare copies.</param>
/// <param name="wide">Downloads widescreen cheats; null or switched off: the cheat window has no such button.</param>
public sealed class GamesBackend(SharedTitles titles, ArtCatalog catalog, ArtCatalog ps1Catalog, ArtInstaller installer,
    Func<string?>? libraryFolder = null,
    Func<string, CancellationToken, Task<IReadOnlyList<LibraryGame>>>? loadLibrary = null,
    GameConfigStore? configStore = null, VmcStore? vmcStore = null, WideCheatClient? wide = null) : IGamesBackend
{
    private readonly VmcStore _vmcs = vmcStore ?? new VmcStore(FragmentationChecker.CountExtents);
    private readonly GameConfigStore _config = configStore ?? new GameConfigStore(vmcStore ?? new VmcStore(FragmentationChecker.CountExtents));

    private AddGamesService? _service;
    private TitleDatabase? _serviceTitles;
    private readonly StickArtFiller _filler = new(catalog, ps1Catalog, installer);

    public async Task<ITitleLookup> TitlesAsync(CancellationToken ct) => await TitleBaseAsync(ct).ConfigureAwait(false);

    private Task<TitleDatabase> TitleBaseAsync(CancellationToken ct) => titles.GetAsync(ct);

    private async Task<AddGamesService> ServiceAsync(CancellationToken ct)
    {
        var loaded = await TitleBaseAsync(ct).ConfigureAwait(false);
        // Kept only for the list it was built with: a list that came back empty (no internet) is replaced later by the real
        // one, and the service must follow. Racing callers may each build one; they are equivalent, so the last one wins.
        if (_service is { } ready && ReferenceEquals(_serviceTitles, loaded)) return ready;
        var service = new AddGamesService(loaded, catalog, installer, new GameCopier());
        if (loaded.Count > 0)
        {
            _serviceTitles = loaded;
            _service = service;
        }
        return service;
    }

    public ScanResult Scan(string root)
    {
        var scan = DriveScanner.ScanWithCleanup(root);
        var ps1 = Ps1OnStick.Scan(root).Select(g => WithTitleCfg(root, g)).ToList();
        return ps1.Count == 0 ? scan : scan with { Games = [.. scan.Games, .. ps1] };
    }

    /// <summary>The list shows the name OPL shows: the <c>title=</c> of the game's title.cfg, when there is one.</summary>
    private static InstalledGame WithTitleCfg(string root, InstalledGame game) =>
        Ps1OnStick.AppsFolder(root, game) is { } apps && Ps1Title.Read(apps) is { Length: > 0 } title ? game with { Title = title } : game;

    public void SaveList(string path, IReadOnlyList<InstalledGame> games) => GameListCsv.Save(path, games);

    public void RenamePs1(string root, InstalledGame game, string title)
    {
        if (Ps1OnStick.AppsFolder(root, game) is not { } apps) throw new StickEditException(Strings.Games_RenamePs1NoApps);
        try { Ps1Title.Write(apps, title); }
        catch (FileNotFoundException) { throw new StickEditException(Strings.Games_RenamePs1NoApps); }
        catch (ArgumentException e) { throw new StickEditException(e.Message); }
    }

    public IReadOnlyList<Leftover> FindLeftovers(string root, IReadOnlyList<InstalledGame> games) => StickLeftovers.Find(root, games);

    public IReadOnlyList<string> DeleteLeftovers(string root, IReadOnlyList<Leftover> chosen) => StickLeftovers.Delete(root, chosen);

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

    /// <summary>Disc image size of a library file; -1 when it cannot be read now (then it is not the match).</summary>
    private static long ImageSize(LibraryGame g)
    {
        if (GameSource.KindOf(g.Path) != SourceKind.Zso) return g.SizeBytes;
        try { return GameHasher.IsoLength(g.Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidZsoException) { return -1; }
    }

    public GameConfigData LoadConfig(string root, GameCode code) => _config.Load(root, code);

    public void SaveConfig(string root, GameCode code, GameSettings settings) => _config.Save(root, code, settings);

    public void RemoveConfig(string root, GameCode code) => _config.Remove(root, code);

    public Task<VmcEntry> CreateVmcAsync(string root, string name, int sizeMb, CancellationToken ct) =>
        _vmcs.CreateAsync(root, name, sizeMb, ct);

    public CheatParse LoadCheats(string root, GameCode code) => _config.LoadCheats(root, code);

    public void SaveCheats(string root, GameCode code, string title, IReadOnlyList<Cheat> cheats) =>
        _config.SaveCheats(root, code, title, cheats);

    public bool HasWideCheats => wide is { Enabled: true };

    public string WideCheatSource => wide?.SourceName ?? "";

    public Task<WideCheatAnswer> FindWideCheatAsync(InstalledGame game, CancellationToken ct) =>
        wide is null || game.Code is not { } code ? throw new InvalidOperationException("Sem fonte de cheats de tela larga.")
            : wide.FindAsync(code, () => BootElf.Of(game, ct), ct);

    public IReadOnlyList<GameCode> FindOldConfigs(string root) => _config.FindOld(root);

    public int UpgradeConfigs(string root, IReadOnlyList<GameCode> codes) => _config.UpgradeAll(root, codes);

    public int DeleteOrphanUlParts(string root) => UlCfgFile.DeleteOrphanParts(root);

    public async Task<IReadOnlyList<PendingGame>> PrepareAsync(IEnumerable<string> paths, DriveTarget target, bool oldOpl, bool zso, CancellationToken ct)
    {
        var service = await ServiceAsync(ct).ConfigureAwait(false);
        return await service.PrepareAsync(paths, target, oldOpl, ct, zso: zso).ConfigureAwait(false);
    }

    public string? WhyCannotConvert(DriveTarget target, InstalledGame game) => StickConverter.WhyCannotConvert(target, game);

    public StickConversion PlanConversion(DriveTarget target, InstalledGame game) => StickConverter.Plan(target, game);

    public Task<ConvertResult> ConvertAsync(DriveTarget target, InstalledGame game, IProgress<CopyProgress> progress,
        CancellationToken ct) => StickConverter.ConvertAsync(target, game, progress, ct);

    public async Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, ISet<ArtType> enabledArt,
        IProgress<CopyProgress> progress, CancellationToken ct)
    {
        var service = await ServiceAsync(ct).ConfigureAwait(false);
        return await service.AddAsync(game, target, ArtPickMode.Random, enabledArt, progress, ct).ConfigureAwait(false);
    }

    public void Rename(string root, InstalledGame game, string finalName) => StickGameEdits.Rename(root, game, finalName);

    public DeletePlan PlanDelete(string root, InstalledGame game, IReadOnlyList<InstalledGame> all) =>
        StickGameEdits.PlanDelete(root, game, all);

    public IReadOnlyList<string> Delete(string root, DeletePlan plan) => StickGameEdits.Delete(root, plan);

    public Task<ArtFillReport> FillArtAsync(string root, IReadOnlyList<InstalledGame> games, IProgress<ArtFillProgress>? progress,
        CancellationToken ct) => _filler.FillAsync(root, games, progress, ct);
}
