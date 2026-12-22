using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Packages;

namespace PS2Kit.Core.Games;

/// <summary>
/// One ISO the user may add. The UI edits <see cref="Title"/> and <see cref="Media"/> with <c>with</c>.
/// <see cref="OldOpl"/> remembers the "OPL antigo" choice so <see cref="AddGamesService.AddAsync"/> can recompute the mode.
/// </summary>
public sealed record PendingGame(
    string IsoPath, DiscInfo? Disc, string Title, DiscMedia Media, CopyMode Mode, string? Problem, GameCode? DuplicateOf,
    bool OldOpl = false, bool Zso = false)
{
    public static string BootFileMissingWarning => Texts.AddGamesService_BootFileMissingWarning;

    public static string AudioTracksWarning => Texts.AddGamesService_AudioTracksWarning;

    /// <summary>Non-blocking pt-BR warning (the game can still be added), one per line, or null.</summary>
    public string? Warning
    {
        get
        {
            var lines = new List<string>(2);
            if (Disc is { BootElfFound: false }) lines.Add(BootFileMissingWarning);
            if (Disc is { HasAudio: true }) lines.Add(AudioTracksWarning);
            return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
        }
    }
}

/// <summary>
/// What reading files and folders found: the games (good or with a problem), plus how many packages found in a folder were
/// left out quietly because they hold no PS2 disc image. The screen says that count once, as a warning, never as a game.
/// </summary>
public sealed class PreparedGames(IList<PendingGame> games, int skippedPackages)
    : System.Collections.ObjectModel.ReadOnlyCollection<PendingGame>(games)
{
    public int SkippedPackages { get; } = skippedPackages;
}

public sealed record GameAddResult(string FinalPath, ArtResult Art, string? Warning);

/// <summary>Puts one game file in the target; see <see cref="GameCopier.CopyAsync(DiscInfo, string, DriveTarget, CopyMode, IProgress{CopyProgress}?, CancellationToken)"/>.</summary>
public delegate Task<CopyResult> PlaceGame(DiscInfo disc, string title, DriveTarget target, CopyMode mode,
    IProgress<CopyProgress>? progress, CancellationToken ct);

/// <summary>What the "add games" screen calls: inspects ISOs, then copies one and installs its art.</summary>
public sealed class AddGamesService
{
    /// <summary>The door of each target (the <c>.part</c> cleanup of the scan, the OPL folders); plain acts for a pendrive.</summary>
    public Func<string, Sharing.ITargetFiles> FilesFor { get; init; } = _ => Sharing.PermanentFiles.Instance;

    public static string ChdNrgText => Texts.AddGamesService_ChdNrgText;

    private readonly TitleDatabase _titles;
    private readonly ArtCatalog _catalog;
    private readonly ArtInstaller _installer;
    private readonly GameCopier _copier;

    public AddGamesService(TitleDatabase titles, ArtCatalog catalog, ArtInstaller installer, GameCopier copier)
    {
        _titles = titles;
        _catalog = catalog;
        _installer = installer;
        _copier = copier;
    }

    /// <summary>
    /// Inspects files and folders (folders are searched recursively for the <see cref="GameSource.Extensions"/>). A bad ISO becomes a
    /// <see cref="PendingGame"/> with <see cref="PendingGame.Problem"/>; it never stops the others.
    /// It also scans the drive with <see cref="DriveScanner.Scan"/>, which deletes leftover .part files, so it
    /// must not run while an add is in progress on the same drive.
    /// </summary>
    public Task<PreparedGames> PrepareAsync(IEnumerable<string> paths, DriveTarget target, bool oldOpl, CancellationToken ct,
        IReadOnlyDictionary<string, string>? titles = null, bool zso = false) =>
        Task.Run(() => Prepare(paths, target, oldOpl, ct, titles, zso), ct);

    private PreparedGames Prepare(IEnumerable<string> paths, DriveTarget target, bool oldOpl, CancellationToken ct,
        IReadOnlyDictionary<string, string>? titleOverrides, bool zso)
    {
        var files = Expand(paths, ct, out var badPaths, out var fromFolder);
        var onDrive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var g in DriveScanner.Scan(target.Root, FilesFor(target.Root)))
                if (g.Code is { } c) onDrive.Add(c.Value);
        }
        catch (Exception e) when (e is not OperationCanceledException) { /* unreadable drive: treat as no existing games */ }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PendingGame>();
        int skippedPackages = 0;

        foreach (var (raw, why) in badPaths)
            result.Add(Bad(raw, GameFileName.SanitizeTitle(SafeStem(raw)), why));

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var fallbackTitle = GameFileName.SanitizeTitle(Path.GetFileNameWithoutExtension(file));

            var isDrive = OpticalDrives.IsDevicePath(file);
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (!isDrive && ext is (".chd" or ".nrg"))
            {
                result.Add(Bad(file, fallbackTitle, ChdNrgText));
                continue;
            }
            if (!isDrive && !GameSource.HasGameExtension(file))
            {
                result.Add(Bad(file, fallbackTitle, Texts.AddGamesService_Prepare));
                continue;
            }

            // A .cue/.bin found by scanning a folder that is not a readable PS2 image (PS1 games, extra audio tracks) is
            // skipped quietly; a file the user picked by hand still shows its problem. A package found in a folder is skipped
            // only when it holds no PS2 game (a folder of PS1 games has many .zip): two ISOs, a password or damage still show.
            var quiet = fromFolder.Contains(file);
            DiscInfo disc;
            try { disc = DiscInspector.Inspect(file, ct); }
            catch (Exception e) when (quiet && e is not OperationCanceledException && QuietInFolder(file, e))
            {
                if (GameSource.KindOf(file) == SourceKind.Package) skippedPackages++;   // said once, in the summary
                continue;
            }
            catch (Exception e) when (e is NotPs2GameException or InvalidIsoException)
            {
                result.Add(Bad(file, fallbackTitle, e.Message));
                continue;
            }
            catch (Exception e) when (isDrive && e is IOException)
            {
                result.Add(Bad(file, fallbackTitle, e.Message)); // the message already says what to do with the disc
                continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                result.Add(Bad(file, fallbackTitle,
                    Texts.AddGamesService_Prepare2));
                continue;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                result.Add(Bad(file, fallbackTitle, Texts.AddGamesService_Prepare3));
                continue;
            }

            var title = titleOverrides is not null && titleOverrides.TryGetValue(file, out var chosen)
                ? chosen
                : GameTitle.For(isDrive ? "" : file, disc.Code, _titles); // a disc has no file name: the title comes from the code
            var mode = CopyPlanner.Choose(target, disc, oldOpl, zso);
            var problem = CopyPlanner.WhyCannotCopy(target, disc, mode, title);
            GameCode? dup = onDrive.Contains(disc.Code.Value) || !seen.Add(disc.Code.Value) ? disc.Code : null;
            result.Add(new PendingGame(file, disc, title, disc.Media, mode, problem, dup, oldOpl, zso));
        }
        return new PreparedGames(result, skippedPackages);
    }

    /// <summary>
    /// Whether a file found while scanning a folder is skipped without a line when it cannot be read. A package is skipped
    /// only when it holds no PS2 disc image: no ISO, another format, an ISO that is not ISO9660 (another console) or one whose
    /// size is not of a disc. Two ISOs, a password, damage or a method .NET does not read still get a line.
    /// </summary>
    private static bool QuietInFolder(string file, Exception e) =>
        GameSource.KindOf(file) != SourceKind.Package || NoPs2ImageInside(e);

    private static bool NoPs2ImageInside(Exception e) => e switch
    {
        NotPs2GameException => true,
        InvalidIsoException { InnerException: PackageException p } =>
            p.Problem is PackageProblem.NoIso or PackageProblem.OtherFormat or PackageProblem.BadImageSize,
        InvalidIsoException { InnerException: null } => true,   // the ISO inside is not ISO9660
        _ => false,
    };

    private static PendingGame Bad(string file, string title, string problem) =>
        new(file, null, title, DiscMedia.DVD, CopyMode.WholeIso, problem, null);

    private static string SafeStem(string path)
    {
        try { return Path.GetFileNameWithoutExtension(path); }
        catch (ArgumentException) { return path; }
    }

    private static List<string> Expand(IEnumerable<string> paths, CancellationToken ct, out List<(string Path, string Problem)> bad,
        out HashSet<string> fromFolder)
    {
        var folderCueBin = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        fromFolder = folderCueBin;
        var badList = new List<(string Path, string Problem)>();
        bad = badList;
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string p) { if (seen.Add(p)) list.Add(p); }

        foreach (var raw in paths)
        {
            ct.ThrowIfCancellationRequested();
            if (OpticalDrives.IsDevicePath(raw)) { Add(raw.ToUpperInvariant()); continue; }
            string full;
            try { full = Path.GetFullPath(raw); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                badList.Add((raw, Texts.AddGamesService_Expand));
                continue;
            }
            if (Directory.Exists(full))
            {
                IEnumerable<string> found;
                try
                {
                    found = Directory.EnumerateFiles(full, "*", new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        MatchCasing = MatchCasing.CaseInsensitive,
                    }).Where(GameSource.HasGameExtension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var f in found)
                {
                    Add(f);
                    if (GameSource.KindOf(f) is SourceKind.BinCue or SourceKind.Package) folderCueBin.Add(f);
                }
            }
            else Add(full);
        }
        return DropBinsWithCue(list);
    }

    /// <summary>A .bin whose same-named .cue is also in the list is read through the .cue, so it is dropped.</summary>
    private static List<string> DropBinsWithCue(List<string> list)
    {
        var cues = new HashSet<string>(list.Where(f => f.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);
        return list.Where(f => !f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
                               || !cues.Contains(Path.ChangeExtension(f, ".cue"))).ToList();
    }

    /// <summary>
    /// Copies the game and then installs art. Art problems never fail the add (see <see cref="ArtResult.NotFound"/> and <see cref="ArtResult.Failed"/>,
    /// which together are every enabled slot that was not installed);
    /// only the user's own cancellation propagates. Throws <see cref="InvalidOperationException"/> with a pt-BR
    /// message when the game cannot be added. The mode is recomputed from the (possibly edited) disc.
    /// </summary>
    /// <param name="place">Puts the game file in the target instead of the copy (the network library gives it a second name);
    /// the copy when null.</param>
    public async Task<GameAddResult> AddAsync(PendingGame g, DriveTarget target, ArtPickMode artMode,
        ISet<ArtType> enabledArt, IProgress<CopyProgress> p, CancellationToken ct, PlaceGame? place = null)
    {
        if (g.Disc is null) throw new InvalidOperationException(g.Problem ?? Texts.AddGamesService_AddAsync);
        var title = GameFileName.SanitizeTitle(g.Title ?? "");
        if (title.Length == 0) throw new InvalidOperationException(Texts.AddGamesService_AddAsync2);
        var disc = g.Disc with { Media = g.Media };
        var mode = CopyPlanner.Choose(target, disc, g.OldOpl, g.Zso);
        var why = CopyPlanner.WhyCannotCopy(target, disc, mode, title);
        if (why is not null) throw new InvalidOperationException(why);

        OplLayout.EnsureFolders(target.Root, FilesFor(target.Root));
        var copy = await (place ?? _copier.CopyAsync)(disc, title, target, mode, p, ct).ConfigureAwait(false);

        ArtResult art;
        try
        {
            // A translation whose code the art source lacks gets the art of the same game under its original code.
            var found = await ArtByTitle.LookupAsync(_catalog, disc.Code, title, _titles, ct).ConfigureAwait(false);
            var chosen = ArtInstaller.AutoPick(found.Lookup.Options, artMode, enabledArt, Random.Shared);
            var installed = await _installer.InstallAsync(disc.Code, target.Root, chosen, ct).ConfigureAwait(false);
            art = Complete(installed, enabledArt, chosen, found.Lookup.Unreachable) with
            {
                BorrowedFrom = installed.Installed.Count > 0 && found.MadeFor is null ? found.OriginOf(installed.Installed) : null,
                MadeFor = installed.Installed.Count > 0 && found.MadeFor is not null ? found.OriginOf(installed.Installed) : null,
            };
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Timeouts (TaskCanceledException without user cancellation) and any other art failure: the game is already copied.
            art = new ArtResult([], [], Ordered(enabledArt));
        }
        return new GameAddResult(copy.FinalPath, art, copy.Warning);
    }

    /// <summary>
    /// Adds the enabled slots that were never picked: unreachable ones (the check failed) are Failed, the others
    /// are NotFound (the source has no image for them). So Missing is always enabled minus Installed.
    /// </summary>
    private static ArtResult Complete(ArtResult installed, ISet<ArtType> enabled,
        IReadOnlyDictionary<ArtType, ArtOption> chosen, IReadOnlySet<ArtType> unreachable)
    {
        var notPicked = enabled.Where(s => !chosen.ContainsKey(s)).ToList();
        var notFound = installed.NotFound.Concat(notPicked.Where(s => !unreachable.Contains(s)));
        var failed = installed.Failed.Concat(notPicked.Where(unreachable.Contains));
        return new ArtResult(installed.Installed, Ordered(notFound), Ordered(failed));
    }

    private static List<ArtType> Ordered(IEnumerable<ArtType> slots) => slots.Distinct().Order().ToList();
}
