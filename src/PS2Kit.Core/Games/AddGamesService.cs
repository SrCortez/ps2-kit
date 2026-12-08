using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Iso;

namespace PS2Kit.Core.Games;

/// <summary>
/// One ISO the user may add. The UI edits <see cref="Title"/> and <see cref="Media"/> with <c>with</c>.
/// <see cref="OldOpl"/> remembers the "OPL antigo" choice so <see cref="AddGamesService.AddAsync"/> can recompute the mode.
/// </summary>
public sealed record PendingGame(
    string IsoPath, DiscInfo? Disc, string Title, DiscMedia Media, CopyMode Mode, string? Problem, GameCode? DuplicateOf,
    bool OldOpl = false, bool Zso = false)
{
    public const string BootFileMissingWarning =
        "O arquivo de inicialização do jogo não foi encontrado na ISO; ela pode estar corrompida.";

    public const string AudioTracksWarning =
        "As trilhas de música deste jogo não vão para o pendrive (o OPL não toca).";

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

public sealed record GameAddResult(string FinalPath, ArtResult Art, string? Warning);

/// <summary>What the "add games" screen calls: inspects ISOs, then copies one and installs its art.</summary>
public sealed class AddGamesService
{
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
    /// Inspects files and folders (folders are searched recursively for .iso, .zso, .cue and .bin). A bad ISO becomes a
    /// <see cref="PendingGame"/> with <see cref="PendingGame.Problem"/>; it never stops the others.
    /// It also scans the drive with <see cref="DriveScanner.Scan"/>, which deletes leftover .part files, so it
    /// must not run while an add is in progress on the same drive.
    /// </summary>
    public Task<IReadOnlyList<PendingGame>> PrepareAsync(IEnumerable<string> paths, DriveTarget target, bool oldOpl, CancellationToken ct,
        IReadOnlyDictionary<string, string>? titles = null, bool zso = false) =>
        Task.Run<IReadOnlyList<PendingGame>>(() => Prepare(paths, target, oldOpl, ct, titles, zso), ct);

    private IReadOnlyList<PendingGame> Prepare(IEnumerable<string> paths, DriveTarget target, bool oldOpl, CancellationToken ct,
        IReadOnlyDictionary<string, string>? titleOverrides, bool zso)
    {
        var files = Expand(paths, ct, out var badPaths, out var fromFolder);
        var onDrive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var g in DriveScanner.Scan(target.Root))
                if (g.Code is { } c) onDrive.Add(c.Value);
        }
        catch (Exception e) when (e is not OperationCanceledException) { /* unreadable drive: treat as no existing games */ }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PendingGame>();

        foreach (var (raw, why) in badPaths)
            result.Add(Bad(raw, GameFileName.SanitizeTitle(SafeStem(raw)), why));

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var fallbackTitle = GameFileName.SanitizeTitle(Path.GetFileNameWithoutExtension(file));

            var isDrive = OpticalDrives.IsDevicePath(file);
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (!isDrive && ext is not (".iso" or ".zso" or ".bin" or ".cue"))
            {
                result.Add(Bad(file, fallbackTitle, "Este arquivo não é uma ISO."));
                continue;
            }

            // A .cue/.bin found by scanning a folder that is not a readable PS2 image (PS1 games, extra audio tracks) is
            // skipped quietly; a file the user picked by hand still shows its problem.
            var quiet = fromFolder.Contains(file);
            DiscInfo disc;
            try { disc = DiscInspector.Inspect(file); }
            catch (Exception e) when (quiet && e is not OperationCanceledException)
            {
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
                    "Não consegui ler esta ISO. Confira se o arquivo não está aberto em outro programa e se você tem acesso a ele."));
                continue;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                result.Add(Bad(file, fallbackTitle, "Não consegui ler esta ISO."));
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
        return result;
    }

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
                badList.Add((raw, "O caminho deste arquivo não é válido. Confira o nome e tente de novo."));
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
                    }).Where(f => f.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)
                               || f.EndsWith(".zso", StringComparison.OrdinalIgnoreCase)
                               || f.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)
                               || f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var f in found)
                {
                    Add(f);
                    if (f.EndsWith(".cue", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                        folderCueBin.Add(f);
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
    public async Task<GameAddResult> AddAsync(PendingGame g, DriveTarget target, ArtPickMode artMode,
        ISet<ArtType> enabledArt, IProgress<CopyProgress> p, CancellationToken ct)
    {
        if (g.Disc is null) throw new InvalidOperationException(g.Problem ?? "Esta ISO não pode ser adicionada.");
        var title = GameFileName.SanitizeTitle(g.Title ?? "");
        if (title.Length == 0) throw new InvalidOperationException("Dê um nome ao jogo antes de copiar.");
        var disc = g.Disc with { Media = g.Media };
        var mode = CopyPlanner.Choose(target, disc, g.OldOpl, g.Zso);
        var why = CopyPlanner.WhyCannotCopy(target, disc, mode, title);
        if (why is not null) throw new InvalidOperationException(why);

        OplLayout.EnsureFolders(target.Root);
        var copy = await _copier.CopyAsync(disc, title, target, mode, p, ct).ConfigureAwait(false);

        ArtResult art;
        try
        {
            var lookup = await _catalog.LookupAsync(disc.Code, ct).ConfigureAwait(false);
            var chosen = ArtInstaller.AutoPick(lookup.Options, artMode, enabledArt, Random.Shared);
            var installed = await _installer.InstallAsync(disc.Code, target.Root, chosen, ct).ConfigureAwait(false);
            art = Complete(installed, enabledArt, chosen, lookup.Unreachable);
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
