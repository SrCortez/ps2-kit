using PS2Kit.App.Elevation;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Settings;

namespace PS2Kit.App.Services;

/// <summary>
/// The real <see cref="IClientBackend"/>: settings, library index, job and backup list in <c>dados</c>
/// (<paramref name="paths"/>), the job runner over <paramref name="ports"/>, and the formatting pieces (disk catalog,
/// protected paths, <see cref="IFormatClient"/>) unchanged. <paramref name="formatClient"/> must be the very instance the
/// Formatar screen uses. Readings and lists run off the UI thread. The job runs on the caller's thread: the screen starts
/// it off the UI thread and brings only the format step (which asks Windows for permission) and the progress back.
/// </summary>
/// <param name="driveType">What Windows says of a letter (<c>G:\</c>), for <see cref="DiskChoice"/>.</param>
/// <param name="driveRoots">Roots of the drives that may hold a backup (see <see cref="LocalBackupRoots"/>).</param>
/// <param name="titles">The title base, loaded when a reading needs it.</param>
/// <param name="recycleBin">Where "Converter ZSO para ISO" sends files; the Windows Recycle Bin when null.</param>
public sealed class ClientBackend(
    ClientDataPaths paths,
    ClientPorts ports,
    IDiskCatalog catalog,
    Func<ProtectedPaths> protectedPaths,
    Func<string, DriveType> driveType,
    Func<IReadOnlyList<string>> driveRoots,
    IFormatClient formatClient,
    Func<CancellationToken, Task<ITitleLookup>> titles,
    IRecycleBin? recycleBin = null,
    RomLists? romLists = null) : IClientBackend
{
    private readonly RomLists _lists = romLists ?? new RomLists(Path.Combine(paths.DataDir, "redump"), null);
    private readonly SettingsStore _settings = new(paths.Settings);
    private LibraryIndex? _libraryIndex;
    private LibraryRenamer? _libraryRenamer;
    private LibraryZsoConverter? _zsoConverter;
    private Ps1Library? _ps1Index;
    private LibraryIndex _library => _libraryIndex ??= new(paths.LibraryIndex) { Skip = Skipped, TopFolderOnly = LibraryTopFolderOnly };
    private LibraryRenamer _renamer => _libraryRenamer ??= new(paths.LibraryRenames) { Skip = Skipped };
    private LibraryZsoConverter _zso => _zsoConverter ??= new(paths.LibraryConversions, FreeBytesOf, recycleBin ?? new RecycleBin())
        { Skip = Skipped, TopFolderOnly = LibraryTopFolderOnly };

    private bool LibraryTopFolderOnly() => _settings.Load().LibraryTopFolderOnly;
    private Ps1Library _ps1Library => _ps1Index ??= new(paths.Ps1LibraryIndex) { Skip = Skipped };

    /// <summary>
    /// The network library kept in the settings (with its switch on or off) is never listed, organized nor converted as part
    /// of a games folder: an old settings file may have left one inside the other.
    /// </summary>
    private IReadOnlyList<string> Skipped(string gamesFolder) =>
        Core.Sharing.SkippedFolders.In(gamesFolder, _settings.Load().NetworkFolder?.Path, new Core.Sharing.WindowsFolderFacts(catalog).RealPathOf);
    private readonly BackupRegistry _registry = new(paths.Backups);
    private readonly ClientJobRunner _runner = new(new JobStore(paths.Job), new BackupRegistry(paths.Backups), ports);

    public AppSettings LoadSettings() => _settings.Load();

    public void SaveSettings(AppSettings s) => _settings.Save(s);

    public Task<StickReading> ReadAsync(string root, CancellationToken ct) => Task.Run(async () =>
    {
        var lookup = await titles(ct).ConfigureAwait(false);
        return StickReader.Read(root, ports.Volumes, lookup, ports.CountExtents, ct);
    }, ct);

    public Task<ITitleLookup> TitlesAsync(CancellationToken ct) => titles(ct);

    public Task<IReadOnlyList<LibraryGame>> LoadLibraryAsync(string folder, IProgress<(int Done, int Total)> p, CancellationToken ct) =>
        _library.LoadAsync(folder, p, ct);

    public async Task<LibraryNamePlan> PlanLibraryNamesAsync(string folder, CancellationToken ct)
    {
        var games = await _library.LoadAsync(folder, new Progress<(int Done, int Total)>(), ct).ConfigureAwait(false);
        ITitleLookup? lookup = null;
        try
        {
            lookup = await titles(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // No title base (no network): the plan goes on with the names the files already have.
        }
        return await Task.Run(() => LibraryNames.Plan(folder, games, lookup, File.Exists), ct).ConfigureAwait(false);
    }

    public Task<LibraryRenameReport> RenameLibraryAsync(string folder, IReadOnlyList<LibraryRename> chosen, CancellationToken ct) => Task.Run(() =>
    {
        var report = _renamer.Apply(folder, chosen);
        _library.MovePaths(folder, report.Moved);
        return report;
    }, ct);

    public int LibraryUndoCount(string folder) => _renamer.UndoCount(folder);

    public bool LibraryHasOtherUndo(string folder) => _renamer.HasOtherRecord(folder);

    public Task<LibraryRenameReport> UndoLibraryRenamesAsync(string folder, CancellationToken ct) => Task.Run(() =>
    {
        var report = _renamer.Undo(folder);
        // Undo already lists each move in the direction the file went (new name to old name).
        _library.MovePaths(folder, report.Moved);
        return report;
    }, ct);

    public int LibraryZsoCount(string folder) => _zso.Count(folder);

    private LibraryCopyCheck? _copyCheck;
    private LibraryCopyCheck _copies => _copyCheck ??= new(paths.LibraryCopies);

    public async Task<LibraryCopyReport> CheckLibraryCopiesAsync(string folder, IProgress<LibraryCopyProgress>? progress, CancellationToken ct)
    {
        IReadOnlyList<LibraryGame> games;
        try { games = await _library.LoadAsync(folder, null, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new LibraryCopyReport([], 0, [], true); }
        return await _copies.RunAsync(games, progress, ct).ConfigureAwait(false);
    }

    public IReadOnlyList<LibraryCopySum> KnownLibraryCopies(IReadOnlyList<LibraryGame> games) => _copies.Known(games);

    public async Task<LibraryCopyReport> CheckPs1CopiesAsync(string folder, IProgress<LibraryCopyProgress>? progress, CancellationToken ct)
    {
        IReadOnlyList<CopyTarget> targets;
        try
        {
            var games = await LoadPs1LibraryAsync(folder, new Progress<(int, int)>(), ct).ConfigureAwait(false);
            targets = await Task.Run(() => games.SelectMany(CopyTarget.DataTracks).ToList(), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new LibraryCopyReport([], 0, [], true); }
        return await _copies.RunAsync(targets, progress, ct).ConfigureAwait(false);
    }

    public IReadOnlyList<Ps1CopyState> KnownPs1Copies(IReadOnlyList<Ps1Game> games) =>
        games.Select(g =>
        {
            var targets = CopyTarget.DataTracks(g);
            return new Ps1CopyState(g.Key, targets.Count, targets.Count == 0 ? [] : _copies.Known(targets));
        }).ToList();

    public Core.Redump.RedumpList? LoadRomList(Core.Redump.RomListKind kind) => _lists.Load(kind);

    public Core.Redump.RedumpList ImportRomList(Core.Redump.RomListKind kind, string path) => _lists.Import(kind, path);

    public Task<Core.Redump.RedumpList> DownloadRomListAsync(Core.Redump.RomListKind kind, CancellationToken ct) => _lists.DownloadAsync(kind, ct);

    public long LibraryFreeBytes(string folder)
    {
        try
        {
            return FreeBytesOf(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return -1;
        }
    }

    /// <summary>Free bytes of the drive of <paramref name="path"/>; throws when Windows cannot tell (a network path, a drive pulled out).</summary>
    private static long FreeBytesOf(string path) =>
        new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path)) ?? throw new ArgumentException(null, nameof(path))).AvailableFreeSpace;

    public Task<IReadOnlyList<LibraryZso>> PlanLibraryZsosAsync(string folder, CancellationToken ct) =>
        Task.Run(() => _zso.Plan(folder), ct);

    // The library index finds the new ISOs by itself at its next reading (LibraryRenamed makes the screens read it).
    public Task<ZsoConvertReport> ConvertLibraryZsosAsync(string folder, IReadOnlyList<LibraryZso> chosen, IProgress<ZsoConvertProgress> p, CancellationToken ct) =>
        _zso.ConvertAsync(folder, chosen, p, ct);

    public IReadOnlyList<string> RecycleLibraryZsos(string folder, IReadOnlyList<ZsoConversion> done) => _zso.Recycle(folder, done);

    public int LibraryZsoUndoCount(string folder) => _zso.UndoCount(folder);

    public bool LibraryZsoHasOtherUndo(string folder) => _zso.HasOtherRecord(folder);

    public Task<ZsoUndoReport> UndoLibraryZsosAsync(string folder, CancellationToken ct) => Task.Run(() => _zso.Undo(folder), ct);

    public IReadOnlyList<string> LibraryZsoLeftovers(string folder) => _zso.Leftovers(folder);

    public int DeleteLibraryZsoLeftovers(string folder) => _zso.DeleteLeftovers(folder);

    public Task<IReadOnlyList<Ps1Game>> LoadPs1LibraryAsync(string folder, IProgress<(int Done, int Total)> p, CancellationToken ct) =>
        _ps1Library.LoadAsync(folder, p, ct);

    public Task<IReadOnlyList<BackupDrive>> ListBackupDrivesAsync(string stickRoot, long neededBytes, long largestFileBytes) => Task.Run<IReadOnlyList<BackupDrive>>(() =>
    {
        var list = new List<BackupDrive>();
        foreach (var root in driveRoots())
        {
            StickFacts facts;
            try
            {
                facts = ports.Volumes.Read(root);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;   // pulled out or not ready while listing: simply not offered
            }
            var why = BackupDrivePolicy.WhyNot(root, stickRoot, ports.Disks)
                      ?? BackupDrivePolicy.WhyNotFileSystem(facts.FileSystem, largestFileBytes)
                      ?? BackupDrivePolicy.WhyNotEnough(root, facts.FreeBytes, neededBytes);
            list.Add(new BackupDrive(root, facts.Label, facts.FreeBytes, why) { IsSystem = IsSystemRoot(root) });
        }
        return list;
    });

    public Task<StickDisk> FindStickDiskAsync(string stickRoot) => Task.Run(() =>
    {
        if (LetterOf(stickRoot) is not { } letter) return new StickDisk(null, Strings.Client_TestFolderCannotFormat);

        IReadOnlyList<DiskInfo> disks;
        try
        {
            disks = catalog.List();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new StickDisk(null, Strings.Client_StickDiskUnreadable);
        }

        // As in DriveService: the same letter on two disks is a contradiction, so it is never offered.
        var owners = disks.Where(d => d.Volumes.Any(v => Holds(v, letter))).ToList();
        if (owners.Count != 1) return new StickDisk(null, Strings.Client_StickDiskNotFound);
        var disk = owners[0];
        if (DiskPolicy.WhyNot(disk, protectedPaths()) is { } why) return new StickDisk(null, why);
        return new StickDisk(new DiskChoice(disk, driveType), null);
    });

    public IFormatStep FormatStep(DiskChoice disk, ProfileId profile) => new ClientFormatStep(formatClient, disk.Disk.Identity, profile);

    public JobState? PendingJob() => _runner.Pending;

    public UnreadableJob? UnreadableJob() => _runner.Unreadable();

    public Task<JobOutcome> StartAsync(ClientPlan plan, string? backupRoot, IFormatStep? format, IProgress<JobProgress> p, CancellationToken ct) =>
        _runner.StartAsync(plan, backupRoot, format, p, ct);

    public Task<JobOutcome> ResumeAsync(string stickRoot, IFormatStep? format, IProgress<JobProgress> p, CancellationToken ct) =>
        _runner.ResumeAsync(stickRoot, format, p, ct);

    public void Discard() => _runner.Discard();

    public IReadOnlyList<BackupEntry> BackupsForCleanup() => _registry.ReadyForCleanup(ports.UtcNow(), _runner.Pending?.Id);

    public BackupCleanupResult DeleteBackups(IReadOnlyList<BackupEntry> chosen) => _registry.Delete(chosen, ports.UtcNow());

    /// <summary>
    /// Fixed and removable drives that are ready (no CD, network or RAM drive), for <c>driveRoots</c>. Reads this PC,
    /// so only the program calls it, never a test.
    /// </summary>
    public static IReadOnlyList<string> LocalBackupRoots()
    {
        var roots = new List<string>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady) roots.Add(d.RootDirectory.FullName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Pulled out while listing: simply not offered.
            }
        }
        return roots;
    }

    /// <summary>
    /// <c>G:\</c> for a drive root (<c>g:</c>, <c>G:\</c>); null for a test folder, which is a root that is not its own
    /// <see cref="Path.GetPathRoot(string)"/> (ruling F2). Does not touch the disk.
    /// </summary>
    private static string? LetterOf(string root)
    {
        var trimmed = root.Trim();
        var pathRoot = Path.GetPathRoot(trimmed);
        if (string.IsNullOrEmpty(pathRoot)) return null;
        if (!string.Equals(trimmed.TrimEnd('\\', '/'), pathRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return null;
        return pathRoot.TrimEnd('\\', '/') + @"\";
    }

    /// <summary>True when <paramref name="root"/> is the drive Windows runs from (compares names only).</summary>
    private static bool IsSystemRoot(string root)
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory);
        return !string.IsNullOrEmpty(system)
            && string.Equals(root.Trim().TrimEnd('\\', '/'), system.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    private static bool Holds(VolumeInfo volume, string root) =>
        volume.AccessPaths.Prepend(volume.Root).Any(p => string.Equals(p, root, StringComparison.OrdinalIgnoreCase));
}
