using PS2Kit.App.Errors;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Settings;
using PS2Kit.Core.Sharing;
using PS2Kit.Core.Snes;

namespace PS2Kit.App.Services;

/// <summary>
/// Real backend of the Super Nintendo section: the <see cref="AppCenter"/> (download of the emulator), the Core's
/// <see cref="SnesInstaller"/> and the program's <see cref="ArtInstaller"/>. Each write asks <paramref name="rules"/> first.
/// </summary>
/// <param name="dataDir">The program's own <c>dados</c> folder (<see cref="PS2Kit.Core.Cache.AppPaths.DataDir"/>).</param>
/// <param name="translations">The catalogue of translations (stage 15); null: none (the section stays with "Tradução…" from a file).</param>
/// <param name="openPage">Opens an https page in the browser.</param>
/// <param name="covers">The base of covers of other consoles (stage 17, part 3); null: no automatic cover.</param>
public sealed class SnesBackend(AppCenter center, ArtInstaller art, WriteRules? rules, Func<AppSettings> load, Action<AppSettings> save,
    string dataDir, Translations? translations = null, Action<string>? openPage = null, OtherConsoleCovers? covers = null,
    RomLists? romLists = null) : ISnesBackend
{
    private readonly RomLists _lists = romLists ?? new RomLists(Path.Combine(dataDir, "redump"), null);

    private readonly Lock _listLock = new();
    private Task<TranslationList>? _list;

    private static string ElfFile => "snes9x-ps2-r9.elf";

    private AppRecipe Recipe => AppRecipeSet.LoadDefault().Get(SnesEmulator.RecipeId);

    public long EmulatorBytes => Recipe.Size ?? 0;

    public string SavesFolder
    {
        get
        {
            var dir = SnesSaves.BackupDir(dataDir);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public string? LoadFolder() => load().SnesFolder;

    public void SaveFolder(string? folder) => save(load() with { SnesFolder = folder });

    public bool LoadSubfolders() => !load().SnesTopFolderOnly;

    public void SaveSubfolders(bool subfolders) => save(load() with { SnesTopFolderOnly = !subfolders });

    /// <summary>What each ROM file holds, kept between runs: a big folder is read whole only the first time.</summary>
    private readonly SnesRomCache _roms = new(Path.Combine(dataDir, "snes-roms.json"));

    public IReadOnlyList<SnesRomInfo> Scan(string folder, bool subfolders, CancellationToken ct = default) =>
        SnesRom.Scan(folder, subfolders, ct, _roms);

    public PS2Kit.Core.Redump.RedumpList? LoadRomList() => _lists.Load(PS2Kit.Core.Redump.RomListKind.Snes);

    public PS2Kit.Core.Redump.RedumpList ImportRomList(string path) => _lists.Import(PS2Kit.Core.Redump.RomListKind.Snes, path);

    public Task<PS2Kit.Core.Redump.RedumpList> DownloadRomListAsync(CancellationToken ct) => _lists.DownloadAsync(PS2Kit.Core.Redump.RomListKind.Snes, ct);

    public IReadOnlyList<SnesInstalled> ReadStick(string root) => SnesOnStick.Read(root, center.SnesEmulatorSha256);

    /// <summary>Refuses the network library (the screen never offers it: this is the second lock) and proves it again otherwise.</summary>
    private void Guard(string root)
    {
        if (rules?.WhyNot(root, TargetAction.SuperNintendo) is { } why) throw new NetworkLibraryException(why);
        rules?.Require(root);
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);
    }

    public async Task<IReadOnlyList<SnesInstalled>> WriteAsync(string root, IReadOnlyList<SnesGame> games, IProgress<double>? progress,
        CancellationToken ct, Action<SnesInstalled>? written = null)
    {
        Guard(root);
        var elf = await center.GetFileAsync(SnesEmulator.RecipeId, ElfFile, ct, Slice(progress, 0, AppCenter.DownloadShare)).ConfigureAwait(false);
        var known = center.SnesEmulatorSha256;
        var done = new List<SnesInstalled>();
        for (var i = 0; i < games.Count; i++)
        {
            progress?.Report(AppCenter.DownloadShare + (1 - AppCenter.DownloadShare) * i / games.Count);
            Guard(root);
            try
            {
                // From here on the stick is written: never cancelled halfway.
                var game = await SnesInstaller.InstallAsync(games[i], root, elf, null, CancellationToken.None, known).ConfigureAwait(false);
                done.Add(game);
                written?.Invoke(game);
            }
            catch (Exception e) when (i > 0 && e is IOException or UnauthorizedAccessException or StickEditException or InvalidOperationException)
            {
                // The games before it are on the stick: the text says how many, then what stopped this one and what to do.
                throw new StickEditException(string.Format(Format.Culture, Strings.Snes_PartlyWritten, i, games.Count) + " " + ErrorReporter.DoText(e), e);
            }
        }
        progress?.Report(1);
        return done;
    }

    public async Task<int> WriteSimpleAsync(string root, IReadOnlyList<SnesGame> games, bool withEmulator, IProgress<double>? progress,
        CancellationToken ct)
    {
        Guard(root);
        if (withEmulator)
            await center.InstallAsync(root, SnesEmulator.RecipeId, false, ct, Slice(progress, 0, AppCenter.DownloadShare)).ConfigureAwait(false);
        for (var i = 0; i < games.Count; i++)
        {
            progress?.Report(AppCenter.DownloadShare + (1 - AppCenter.DownloadShare) * i / games.Count);
            Guard(root);
            await SnesInstaller.InstallSimpleAsync(games[i], root, CancellationToken.None).ConfigureAwait(false);
        }
        progress?.Report(1);
        return games.Count;
    }

    public async Task InstallCoverAsync(string root, string elfName, string imagePath)
    {
        Guard(root);
        if (!SnesNames.IsOurElfName(elfName)) throw new StickEditException(Strings.Snes_CoverNotOurs);
        await art.InstallLocalAsync(elfName, root, ArtType.COV, imagePath).ConfigureAwait(false);
    }

    public async Task<SnesCoverReport> AutoCoversAsync(string root, IReadOnlyList<SnesCoverRequest> games, CancellationToken ct)
    {
        if (covers is null || games.Count == 0) return SnesCoverReport.None;
        Guard(root);
        var finder = new OtherConsoleCoverFinder(covers, OtherConsoleCovers.SuperNintendo);
        int put = 0, notFound = 0, failed = 0;
        for (var i = 0; i < games.Count; i++)
        {
            var game = games[i];
            // Never over a cover already on the stick, and only for a game of this program.
            if (!SnesNames.IsOurElfName(game.ElfName) || HasCover(root, game.ElfName)) continue;
            try
            {
                if (await OneCoverAsync(game) is { } outcome)
                {
                    if (outcome == CoverFetch.Ok) put++;
                    else if (outcome == CoverFetch.NotFound) notFound++;
                    else failed++;
                }
            }
            catch (Exception e) when (e is OperationCanceledException or StickEditException)
            {
                // Stopped by the person or the stick went away: what already went in is told, the rest can be tried again.
                failed += games.Skip(i).Count(g => SnesNames.IsOurElfName(g.ElfName) && !HasCover(root, g.ElfName));
                break;
            }
        }
        return new SnesCoverReport(put, notFound, failed);

        async Task<CoverFetch?> OneCoverAsync(SnesCoverRequest game)
        {
            ct.ThrowIfCancellationRequested();
            var header = game.HeaderTitle ?? (game.RomOnStick is { } rom ? await Task.Run(() => HeaderOf(rom), ct).ConfigureAwait(false) : null);
            var found = await finder.FindAsync(game.RomFileName, game.Title, header, ct).ConfigureAwait(false);
            if (found.Outcome == CoverFetch.NotFound) return CoverFetch.NotFound;
            if (found is not { Outcome: CoverFetch.Ok, CachePath: { } image }) return CoverFetch.Failed;
            Guard(root);
            try
            {
                await art.InstallLocalAsync(game.ElfName, root, ArtType.COV, image, redraw: true).ConfigureAwait(false);
                return CoverFetch.Ok;
            }
            catch (ArtConvertException)
            {
                OtherConsoleCovers.Forget(image);   // it started as a PNG and could not be drawn: the next try downloads it again
                return CoverFetch.Failed;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return CoverFetch.Failed; }
        }
    }

    private static bool HasCover(string root, string elfName) =>
        File.Exists(Path.Combine(root, "ART", elfName + "_COV.png")) || File.Exists(Path.Combine(root, "ART", elfName + "_COV.jpg"));

    /// <summary>The title inside a ROM of the stick; null when it cannot be read.</summary>
    private static string? HeaderOf(string romPath)
    {
        try { return SnesRom.Read(romPath).HeaderTitle; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public Task<IReadOnlyList<string>> RemoveAsync(string root, SnesInstalled game, CancellationToken ct)
    {
        Guard(root);
        return SnesInstaller.RemoveAsync(game, root, SavesFolder, center.SnesEmulatorSha256, ct);
    }

    public Snes9xConfig ReadConfig(string root) => Snes9xConfig.Read(root);

    public void WriteConfig(string root, Snes9xConfig config)
    {
        Guard(root);
        config.Write(root);
    }

    public IReadOnlyList<string> BackupSaves(string root, IReadOnlyList<SnesInstalled> games) => SnesSaves.Backup(games, SavesFolder);

    public string? RestoreSave(string root, SnesInstalled game, string backupFile)
    {
        Guard(root);
        // Only a game this program wrote, read again now: the save goes beside a ROM it knows.
        var current = SnesOnStick.ReadFolder(root, game.AppsFolder, center.SnesEmulatorSha256)
            ?? throw new StickEditException(PS2Kit.Core.Texts.SnesInstaller_NotOurs);
        return SnesSaves.Restore(backupFile, current, SavesFolder);
    }

    public PatchCheck CheckPatch(string patchPath, SnesRomInfo rom) => RomPatch.Check(patchPath, rom);

    /// <summary>For tests: the clock of <see cref="TranslationsAsync"/>.</summary>
    internal Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;

    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);
    private DateTimeOffset _listAskedAt;

    /// <summary>
    /// One download per run. A failure (no internet, the catalogue not published yet) is kept for five minutes and then
    /// asked again, so the catalogue shows up when the internet comes back, without restarting the program and without
    /// a request at each reading of the folder.
    /// </summary>
    public Task<TranslationList> TranslationsAsync(CancellationToken ct)
    {
        if (translations is null) return Task.FromResult(TranslationList.Unavailable);
        lock (_listLock)
        {
            bool failed = _list is { IsCompleted: true } done
                && (!done.IsCompletedSuccessfully || done.Result.State == TranslationListState.Unavailable);
            if (failed && Now() - _listAskedAt >= RetryAfter) _list = null;
            if (_list is null)
            {
                _listAskedAt = Now();
                _list = Task.Run(() => translations.ListAsync(CancellationToken.None));
            }
            return _list;
        }
    }

    public Task<PatchFile> DownloadTranslationAsync(CatalogTranslation translation, IProgress<double>? progress, CancellationToken ct) =>
        translations is null
            ? Task.FromException<PatchFile>(new TranslationException(PS2Kit.Core.Texts.Translations_Offline))
            : Task.Run(() => translations.DownloadAsync(translation, progress, ct), ct);

    public void OpenPage(Uri page)
    {
        if (page is { IsAbsoluteUri: true, Scheme: "https" } && page.UserInfo.Length == 0) openPage?.Invoke(page.AbsoluteUri);
    }

    private static IProgress<double>? Slice(IProgress<double>? whole, double from, double to) =>
        whole is null ? null : new Progress(v => whole.Report(from + (to - from) * Math.Clamp(v, 0, 1)));

    private sealed class Progress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
