using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Progress;
using PS2Kit.App.Services;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;
using PS2Kit.Core.Zso;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Jogos" screen: games on the drive, the list of ISOs to add, the copy queue and the art picker entry points.
/// Never scans or prepares while a copy runs (both clean .part files on the drive).
/// </summary>
public sealed partial class GamesViewModel : ObservableObject
{
    private readonly IGamesBackend _backend;
    private readonly IArtService _art;
    private readonly IArtService _ps1Art;
    private readonly IDriveService _drives;
    private readonly IDialogService _dialogs;
    private readonly IOpticalDriveService _optical;
    private readonly ITaskbarProgress _taskbar;

    /// <param name="taskbar">The taskbar button that shows the work in course; defaults to none.</param>
    /// <param name="ps1Art">Art of the PS1 games (its own catalog); defaults to <paramref name="art"/>.</param>
    /// <param name="optical">The CD/DVD readers; defaults to none (the real list is handed over by the app).</param>
    public GamesViewModel(IGamesBackend backend, IArtService art, IDriveService drives, IDialogService dialogs,
        IArtService? ps1Art = null, IOpticalDriveService? optical = null, ITaskbarProgress? taskbar = null)
    {
        _taskbar = taskbar ?? NullTaskbarProgress.Instance;
        _optical = optical ?? new NoOpticalDrives();
        _backend = backend;
        _art = art;
        _ps1Art = ps1Art ?? art;
        _drives = drives;
        _dialogs = dialogs;
        Pending.CollectionChanged += OnPendingChanged;
        WatchReasons();
        // No line "Escolha o pendrive…" here: the empty list of the stick already says it (one orientation per screen).
    }

    public ObservableCollection<InstalledGameViewModel> Installed { get; } = new();
    public ObservableCollection<PendingGameViewModel> Pending { get; } = new();

    /// <summary>The rows of "No pendrive": <see cref="Installed"/> in the same order, filtered by <see cref="Filter"/>.</summary>
    public ObservableCollection<InstalledGameViewModel> Shown { get; } = new();

    /// <summary>"Mostrar:" the games of the list that pass this filter.</summary>
    [ObservableProperty] public partial GameFilter Filter { get; set; }

    partial void OnFilterChanged(GameFilter value) => RebuildShown(SelectedKey);

    private string? SelectedKey => Selected is { } s ? StickExam.KeyOf(s.Model) : null;

    /// <summary>Notice over the grid when the filter hides every game; null otherwise.</summary>
    public string? FilterEmptyText => Filter != GameFilter.All && Shown.Count == 0 && Installed.Count > 0 ? Strings.Games_FilterEmpty : null;

    /// <summary>The game shown in the details pane.</summary>
    [ObservableProperty] public partial InstalledGameViewModel? Selected { get; set; }

    /// <summary>The cover of <see cref="Selected"/> on the drive, or null.</summary>
    [ObservableProperty] public partial string? SelectedCoverPath { get; private set; }

    /// <summary>The disc image (ICO) of <see cref="Selected"/> on the drive, or null.</summary>
    [ObservableProperty] public partial string? SelectedDiscPath { get; private set; }

    partial void OnSelectedChanged(InstalledGameViewModel? value)
    {
        IReadOnlyDictionary<ArtType, string> art = new Dictionary<ArtType, string>();
        if (value is { ArtKey: { } key } && Target is { } t)
        {
            try { art = ArtFor(value).FindOnDrive(key, t.Root); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        HashCommand.NotifyCanExecuteChanged();
        ConfigureCommand.NotifyCanExecuteChanged();
        CheatsCommand.NotifyCanExecuteChanged();
        ConvertCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ConfigureHint));
        OnPropertyChanged(nameof(CheatsHint));
        // Cleared first: new art saved under the same file name must still reload the preview.
        SelectedCoverPath = null;
        SelectedDiscPath = null;
        SelectedCoverPath = art.GetValueOrDefault(ArtType.COV);
        SelectedDiscPath = art.GetValueOrDefault(ArtType.ICO);
    }

    /// <summary>The art service of the row: PS1 games keep their art apart from the PS2 art.</summary>
    private IArtService ArtFor(InstalledGameViewModel game) => game.IsPs1 ? _ps1Art : _art;

    /// <summary>Rebuilds <see cref="Shown"/> from <see cref="Installed"/> and selects the game of <paramref name="selectKey"/> if shown.</summary>
    private void RebuildShown(string? selectKey)
    {
        Shown.Clear();
        foreach (var g in Installed)
            if (Passes(g, Filter)) Shown.Add(g);
        Selected = selectKey is null
            ? null
            : Shown.FirstOrDefault(g => string.Equals(StickExam.KeyOf(g.Model), selectKey, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(FilterEmptyText));
        UpdateStats();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDrive))]
    [NotifyCanExecuteChangedFor(nameof(AddToDriveCommand), nameof(ImportArtFolderCommand), nameof(RefreshCommand),
        nameof(AddFilesCommand), nameof(ReadFromDiscCommand), nameof(AddFolderCommand), nameof(DeleteOrphanPartsCommand), nameof(RenameCommand), nameof(DeleteCommand), nameof(FillArtCommand), nameof(FixNamesCommand), nameof(ConvertManyCommand), nameof(ExportListCommand), nameof(HashCommand), nameof(LeftoversCommand), nameof(CheckDriveCommand), nameof(ConfigureCommand), nameof(CheatsCommand), nameof(UpgradeConfigsCommand), nameof(ConvertCommand))]
    public partial DriveTarget? Target { get; private set; }

    public bool HasDrive => Target is not null;

    [ObservableProperty] public partial bool OldOpl { get; set; }

    /// <summary>"Gravar como ZSO": compressed games (OPL 1.2 only). Exclusive with <see cref="OldOpl"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZsoNote))]
    public partial bool Zso { get; set; }

    /// <summary>The OPL 1.2 notice shown under the ZSO option while it is on; empty otherwise.</summary>
    public string ZsoNote => Zso ? Strings.Games_ZsoNote : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(AddToDriveCommand), nameof(ImportArtFolderCommand), nameof(RefreshCommand),
        nameof(AddFilesCommand), nameof(ReadFromDiscCommand), nameof(AddFolderCommand), nameof(ClearFinishedCommand), nameof(RemovePendingCommand),
        nameof(DeleteOrphanPartsCommand), nameof(RenameCommand), nameof(DeleteCommand), nameof(FillArtCommand), nameof(FixNamesCommand), nameof(ConvertManyCommand), nameof(ExportListCommand), nameof(HashCommand), nameof(LeftoversCommand), nameof(CheckDriveCommand), nameof(ConfigureCommand), nameof(CheatsCommand), nameof(UpgradeConfigsCommand), nameof(ConvertCommand))]
    public partial bool IsAdding { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(AddToDriveCommand), nameof(ImportArtFolderCommand), nameof(RefreshCommand),
        nameof(AddFilesCommand), nameof(ReadFromDiscCommand), nameof(AddFolderCommand), nameof(DeleteOrphanPartsCommand), nameof(CancelPrepareCommand), nameof(RenameCommand), nameof(DeleteCommand), nameof(FillArtCommand), nameof(FixNamesCommand), nameof(ConvertManyCommand), nameof(ExportListCommand), nameof(HashCommand), nameof(LeftoversCommand), nameof(CheckDriveCommand), nameof(ConfigureCommand), nameof(CheatsCommand), nameof(UpgradeConfigsCommand), nameof(ConvertCommand))]
    public partial bool IsPreparing { get; private set; }

    /// <summary>A panel action (rename, delete, fill art…) is working on the drive.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(IsUsingDrive))]
    [NotifyCanExecuteChangedFor(nameof(AddToDriveCommand), nameof(ImportArtFolderCommand), nameof(RefreshCommand),
        nameof(AddFilesCommand), nameof(ReadFromDiscCommand), nameof(AddFolderCommand), nameof(DeleteOrphanPartsCommand), nameof(RenameCommand), nameof(DeleteCommand), nameof(FillArtCommand), nameof(FixNamesCommand), nameof(ConvertManyCommand), nameof(ExportListCommand), nameof(HashCommand), nameof(LeftoversCommand), nameof(CheckDriveCommand), nameof(ConfigureCommand), nameof(CheatsCommand), nameof(UpgradeConfigsCommand), nameof(ConvertCommand))]
    public partial bool IsPanelBusy { get; internal set; }

    /// <summary>Set by <see cref="MainViewModel"/> while a disk is formatted or tested: no drive is read or written.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(LockNotice))]
    [NotifyCanExecuteChangedFor(nameof(AddToDriveCommand), nameof(ImportArtFolderCommand), nameof(RefreshCommand),
        nameof(AddFilesCommand), nameof(ReadFromDiscCommand), nameof(AddFolderCommand), nameof(DeleteOrphanPartsCommand), nameof(RenameCommand), nameof(DeleteCommand), nameof(FillArtCommand), nameof(FixNamesCommand), nameof(ConvertManyCommand), nameof(ExportListCommand), nameof(HashCommand), nameof(LeftoversCommand), nameof(CheckDriveCommand), nameof(ConfigureCommand), nameof(CheatsCommand), nameof(UpgradeConfigsCommand), nameof(ConvertCommand))]
    public partial bool IsLocked { get; set; }

    /// <summary>"Baixar capas que faltam" is running (shows its progress and Cancelar).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    public partial bool IsFilling { get; private set; }

    /// <summary>A long job of this screen has its progress block on (the queue, the art, the conversion, the reading of ISOs).</summary>
    public bool HasProgress => IsAdding || IsFilling || IsConverting || IsPreparing;

    private CancellationTokenSource? _prepareCts;
    private IReadOnlyList<string> _orphanParts = [];
    private int _quickUses;

    public bool IsIdle => !IsAdding && !IsPreparing && !IsLocked && !IsPanelBusy;

    /// <summary>The drive is being read or written by anything of this screen, also by what does not block it.</summary>
    public bool IsUsingDrive => IsAdding || IsPreparing || IsPanelBusy || _quickUses > 0;

    partial void OnIsAddingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsUsingDrive));
        OnPropertyChanged(nameof(HasProgress));
    }

    partial void OnIsPreparingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsUsingDrive));
        OnPropertyChanged(nameof(HasProgress));
    }

    /// <summary>Runs something quick on the drive off the UI thread, with <see cref="IsUsingDrive"/> on.</summary>
    private Task<T> UseDriveAsync<T>(Func<T> work) => UseDriveCoreAsync(() => Task.Run(work));

    /// <summary>Same, for work that is already async (it runs off the UI thread too).</summary>
    private Task<T> UseDriveAsync<T>(Func<Task<T>> work) => UseDriveCoreAsync(() => Task.Run(work));

    private async Task<T> UseDriveCoreAsync<T>(Func<Task<T>> start)
    {
        _quickUses++;
        OnPropertyChanged(nameof(IsUsingDrive));
        try
        {
            return await start();
        }
        finally
        {
            _quickUses--;
            OnPropertyChanged(nameof(IsUsingDrive));
        }
    }

    [ObservableProperty] public partial double ProgressPercent { get; private set; }
    [ObservableProperty] public partial string? ProgressText { get; private set; }
    [ObservableProperty] public partial string? StageText { get; private set; }
    [ObservableProperty] public partial string? SpeedText { get; private set; }

    /// <summary>The bar of the current job has nothing to measure (reading ISOs): it just moves.</summary>
    [ObservableProperty] public partial bool IsProgressIndeterminate { get; private set; }

    /// <summary>"Falta cerca de 2 min" of the job in course (not of the queue); null while unknown.</summary>
    [ObservableProperty] public partial string? RemainingText { get; private set; }

    /// <summary>"Jogo 2 de 5" while the queue copies; null otherwise.</summary>
    [ObservableProperty] public partial string? QueueText { get; private set; }

    /// <summary>0..1 of the bytes of the whole queue (the finished games and the part of the current one).</summary>
    [ObservableProperty] public partial double QueueProgress { get; private set; }

    /// <summary>"Falta cerca de 9 min" of the whole queue; null while unknown.</summary>
    [ObservableProperty] public partial string? QueueRemainingText { get; private set; }

    private OperationProgress? _operation;
    private QueueMeter? _meter;
    private int _queueIndex;

    /// <summary>Where the bytes of the games of the queue add up: games before the current one are whole, the current one counts by its fraction.</summary>
    internal sealed class QueueMeter(IReadOnlyList<long> sizes)
    {
        public long Total { get; } = sizes.Sum();

        public long DoneAt(int index, double fraction)
        {
            long before = 0;
            for (var i = 0; i < index && i < sizes.Count; i++) before += sizes[i];
            var current = index < sizes.Count ? (long)(sizes[index] * Math.Clamp(fraction, 0, 1)) : 0;
            return before + current;
        }
    }

    private OperationProgress BeginOperation(bool indeterminate)
    {
        var op = new OperationProgress(_taskbar);
        _operation = op;
        _meter = null;
        IsProgressIndeterminate = indeterminate;
        RemainingText = null;
        QueueText = null;
        QueueProgress = 0;
        QueueRemainingText = null;
        if (indeterminate) op.Indeterminate();
        return op;
    }

    /// <summary>Counts of a job in units (games, covers): moves the taskbar and the time left. A late report of a job that ended is ignored.</summary>
    private void ReportOperation(OperationProgress op, long done, long total)
    {
        if (!ReferenceEquals(_operation, op)) return;
        op.Report(done, total);
        RemainingText = op.RemainingText;
    }

    /// <summary>The part of the current game of the queue (0..1): the queue bar, the taskbar and the time left of the whole queue.</summary>
    private void ReportQueue(OperationProgress op, double fraction)
    {
        if (!ReferenceEquals(_operation, op) || _meter is not { Total: > 0 } meter) return;
        var done = meter.DoneAt(_queueIndex, fraction);
        op.Report(done, meter.Total);
        QueueProgress = (double)done / meter.Total;
        QueueRemainingText = op.RemainingText;
    }

    private void EndOperation(OperationProgress op, bool failed)
    {
        if (ReferenceEquals(_operation, op))
        {
            _operation = null;
            _meter = null;
            IsProgressIndeterminate = false;
            RemainingText = null;
            QueueText = null;
            QueueProgress = 0;
            QueueRemainingText = null;
        }
        if (failed) _ = op.FailAsync();
        else op.Finish();
    }
    [ObservableProperty] public partial string? StatusMessage { get; private set; }
    [ObservableProperty] public partial bool StatusIsError { get; private set; }
    [ObservableProperty] public partial string? DuplicatesOnDrive { get; private set; }

    /// <summary>pt-BR notice about ul parts with no ul.cfg record (leftovers of an interrupted copy), or null.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteOrphanPartsCommand), nameof(RenameCommand))]
    public partial string? OrphanPartsMessage { get; private set; }

    /// <summary>False when ul.cfg was lost: the parts are probably whole games, so "Apagar sobras…" is not even shown.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteOrphanPartsCommand))]
    public partial bool CanOfferOrphanDelete { get; private set; }
    [ObservableProperty] public partial string InstalledHeader { get; private set; } = string.Format(Format.PtBr, Strings.Games_InstalledHeader, 0);

    /// <summary>True: "Tekken 5.iso". False: "SLUS_210.59.Tekken 5.iso". Only for whole ISOs; ul has its own naming.</summary>
    [ObservableProperty] public partial bool NewNames { get; set; }

    partial void OnOldOplChanged(bool value)
    {
        if (value && Zso) Zso = false; // revalidates by itself
        else RevalidateAll();
    }

    partial void OnZsoChanged(bool value)
    {
        if (value && OldOpl) OldOpl = false; // revalidates by itself
        else RevalidateAll();
    }

    partial void OnNewNamesChanged(bool value)
    {
        Target = WithNaming(Target);
        RevalidateAll();
    }

    private DriveTarget? WithNaming(DriveTarget? target) =>
        target is null ? null : target with { Naming = NewNames ? IsoNaming.New : IsoNaming.Old };

    /// <summary>
    /// Follows what is already on the drive; on an empty one, FAT32 gets the old naming (it may meet an OPL before 0.9.3)
    /// and the others the new naming (exFAT already needs OPL 1.2).
    /// </summary>
    private bool SuggestNewNames(DriveTarget target)
    {
        var isos = Installed.Where(g => g.Model.Storage is not (GameStorage.Ul or GameStorage.Ps1)).Select(g => Path.GetFileName(g.Model.Path)).ToList();
        if (isos.Count == 0) return target.FileSystem != TargetFileSystem.Fat32;
        var old = isos.Count(n => n.Length >= 17 && n[4] == '_' && n[8] == '.' && n[11] == '.'); // the same test OPL does
        return old * 2 < isos.Count;
    }

    /// <summary>Same drive root (the free space in a <see cref="DriveTarget"/> changes with every refresh).</summary>
    private static bool SameRoot(DriveTarget? a, DriveTarget? b) =>
        a is not null && b is not null && string.Equals(a.Root, b.Root, StringComparison.OrdinalIgnoreCase);

    /// <summary>Why a drive action must wait: a formatting, a copy or the reading of ISOs is running.</summary>
    /// <summary>Set by <see cref="MainViewModel"/>: why <see cref="IsLocked"/> is on, when it is not a formatting or a test.</summary>
    public string? LockedText
    {
        get => _lockedText;
        set
        {
            if (_lockedText == value) return;
            _lockedText = value;
            OnPropertyChanged(nameof(LockNotice));
        }
    }

    private string? _lockedText;

    /// <summary>The drive box shown on top of the screen; set by <see cref="MainViewModel"/>.</summary>
    public DriveViewModel? DriveBar { get; set; }

    /// <summary>Shown on the screen while it is locked (the buttons are off then): why, and what to do; null otherwise.</summary>
    public string? LockNotice => IsLocked ? BusyMessage : null;

    private string BusyMessage => IsLocked ? LockedText ?? Strings.Games_WaitForFormat
        : IsAdding ? Strings.Games_WaitForCopy
        : IsPanelBusy ? Strings.Games_WaitForPanel
        : Strings.Games_WaitForReading;

    /// <summary>Called when the user picks a drive (or null when none). Clears the list to add and rereads the drive.</summary>
    public async Task SetDriveAsync(DriveTarget? target)
    {
        if (SameRoot(target, Target))
        {
            // Same drive (list refreshed): keep the list to add and the user's "OPL antigo" choice.
            Target = WithNaming(target);
            RevalidateAll();
            await RescanAsync();
            return;
        }
        Target = target;
        Pending.Clear();
        Installed.Clear();
        RebuildShown(selectKey: null);
        DuplicatesOnDrive = null;
        SetOldConfigs([]);
        SetOrphanParts([], listLost: false);
        UpdateInstalledHeader();
        if (target is null)
        {
            SetStatus(null);   // the empty list says "Escolha o pendrive…": once is enough
            return;
        }
        SetStatus(null);
        Zso = false;
        OldOpl = target.FileSystem == TargetFileSystem.Fat32 || _drives.HasUlCfg(target.Root);
        NewNames = target.FileSystem != TargetFileSystem.Fat32;
        Target = WithNaming(target);
        await RescanAsync();
        if (SameRoot(Target, target)) NewNames = SuggestNewNames(target);
    }

    private void SetStatus(string? message, bool isError = false)
    {
        StatusMessage = message;
        StatusIsError = isError;
    }

    /// <summary>
    /// The end status of an action. When the reread after it failed (<paramref name="reread"/> false), the scan error stays
    /// next to it, so a success is never shown alone over a stick that could not be read.
    /// </summary>
    private void SetStatusAfter(bool reread, string message, bool isError = false)
    {
        if (reread || message == StickGameEdits.StickMissingText) SetStatus(message, isError);
        else SetStatus($"{message} {Strings.Games_ScanFailed}", isError: true);
    }

    private void UpdateInstalledHeader() =>
        InstalledHeader = string.Format(Format.PtBr, Strings.Games_InstalledHeader, Installed.Count);

    private void SetOrphanParts(IReadOnlyList<string> parts, bool listLost)
    {
        _orphanParts = parts;
        CanOfferOrphanDelete = parts.Count > 0 && !listLost;
        OrphanPartsMessage = parts.Count == 0 ? null : string.Format(Format.PtBr,
            listLost ? Strings.Games_UlListLost : Strings.Games_OrphanParts, parts.Count, UlCfgFile.DescribeParts(parts));
    }

    /// <summary>
    /// Rereads the drive. Selects the game of <paramref name="selectKey"/> (a <see cref="StickExam.KeyOf"/> key) afterwards,
    /// or else the game selected now, if it is still shown. False only when the drive could not be read (the status says so).
    /// </summary>
    private async Task<bool> RescanAsync(string? selectKey = null)
    {
        if (Target is not { } target || IsAdding || IsLocked) return true;
        ScanResult scan;
        try
        {
            scan = await UseDriveAsync(() => _backend.Scan(target.Root));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus(ErrorReporter.Banner(e, Strings.Games_ScanFailed), isError: true);
            return false;
        }
        if (!SameRoot(Target, target)) return true; // drive changed meanwhile
        selectKey ??= SelectedKey; // read now: the user may have picked another game during the scan
        var games = scan.Games;
        SetOrphanParts(scan.OrphanUlParts, scan.UlListLost);
        Installed.Clear();
        foreach (var g in games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase))
            Installed.Add(new InstalledGameViewModel(g));
        RebuildShown(selectKey);
        UpdateInstalledHeader();
        // PS1 art is per game (its ELF name), not per code: a PS1 code shared with another game is no problem.
        var dups = DriveScanner.DuplicateCodes(games.Where(g => g.Storage != GameStorage.Ps1).ToList());
        DuplicatesOnDrive = dups.Count == 0
            ? null
            : string.Format(Format.PtBr, Strings.Games_DuplicatesOnDrive, string.Join(", ", dups.Select(c => c.Value)));
        await RefreshOldConfigsAsync(target);
        return true;
    }

    private bool CanUseDrive() => HasDrive && IsIdle;

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private Task RefreshAsync()
    {
        RefreshTarget();
        RevalidateAll();
        return RescanAsync();
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private Task AddFilesAsync()
    {
        var files = _dialogs.PickIsoFiles();
        return files.Count == 0 ? Task.CompletedTask : AddPathsAsync(files);
    }

    /// <summary>Reads the game from the disc in a CD/DVD reader; the reader is only read, never written.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private Task ReadFromDiscAsync()
    {
        var readers = _optical.List();
        if (readers.Count == 0)
        {
            SetStatus(Strings.Games_NoOpticalDrive, isError: true);
            return Task.CompletedTask;
        }
        var withDisc = readers.Where(r => r.HasDisc).ToList();
        if (withDisc.Count == 0)
        {
            SetStatus(Strings.Games_NoDisc, isError: true);
            return Task.CompletedTask;
        }
        var chosen = withDisc.Count == 1 ? withDisc[0] : _dialogs.PickOpticalDrive(withDisc);
        return chosen is null ? Task.CompletedTask : AddPathsAsync([OpticalDrives.DevicePath(chosen.Letter)]);
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private Task AddFolderAsync()
    {
        var folder = _dialogs.PickFolder(Strings.Games_PickIsoFolder);
        return folder is null ? Task.CompletedTask : AddPathsAsync([folder]);
    }

    /// <summary>Reads dropped or picked ISOs/folders and adds them to the list to add.</summary>
    public async Task AddPathsAsync(IEnumerable<string> paths)
    {
        if (Target is not { } target)
        {
            SetStatus(Strings.Games_ChooseDriveFirst, isError: true);
            return;
        }
        if (!IsIdle)
        {
            SetStatus(BusyMessage, isError: true);
            return;
        }
        using var cts = new CancellationTokenSource();
        _prepareCts = cts;
        IsPreparing = true;
        SetStatus(Strings.Games_Reading);
        // Reading ISOs (and the title list on the first use) has no measure: the bar moves and says what is going on.
        var op = BeginOperation(indeterminate: true);
        ProgressText = Strings.Games_Reading;
        ProgressPercent = 0;
        StageText = null;
        SpeedText = null;
        var failed = false;
        try
        {
            var prepared = await _backend.PrepareAsync(paths.ToList(), target, OldOpl, Zso, cts.Token);
            // Same root is enough: a refresh of the drive list hands over a new DriveTarget (fresh free space).
            if (!SameRoot(Target, target)) return;
            target = Target!;
            var added = 0;
            foreach (var p in prepared)
            {
                if (Pending.Any(x => !x.IsDone && string.Equals(x.Model.IsoPath, p.IsoPath, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var item = new PendingGameViewModel(p, OnItemChanged);
                if (p.DuplicateOf is null && p.Disc is { } disc &&
                    Pending.Any(x => x.Model.Disc?.Code == disc.Code))
                    item.MarkDuplicate(disc.Code);
                item.Revalidate(target, OldOpl, Zso);
                Pending.Add(item);
                added++;
            }
            SetStatus(added == 0 ? Strings.Games_NothingFound : null, isError: added == 0);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            SetStatus(Strings.Games_ReadCancelled);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            failed = true;
            SetStatus(ErrorReporter.Banner(e, Strings.Games_ReadFailed), isError: true);
        }
        finally
        {
            _prepareCts = null;
            IsPreparing = false;
            ProgressText = null;
            EndOperation(op, failed);
        }
    }

    private bool CanCancelPrepare() => IsPreparing;

    /// <summary>Stops reading ISOs (also the download of the title list on first use).</summary>
    [RelayCommand(CanExecute = nameof(CanCancelPrepare))]
    private void CancelPrepare() => _prepareCts?.Cancel();

    /// <summary>
    /// Cancels the copy queue and waits until it has really stopped (its .part files removed and the drive reread).
    /// Used when the window closes in the middle of a copy.
    /// </summary>
    public async Task CancelAddingAndWaitAsync()
    {
        if (!IsAdding) return;
        AddToDriveCancelCommand.Execute(null);
        if (AddToDriveCommand.ExecutionTask is { } running)
        {
            try { await running; }
            catch (Exception) { /* the queue reports its own errors; closing must go on */ }
        }
    }

    private bool CanDeleteOrphanParts() => CanUseDrive() && CanOfferOrphanDelete;

    [RelayCommand(CanExecute = nameof(CanDeleteOrphanParts))]
    private async Task DeleteOrphanPartsAsync()
    {
        if (Target is not { } t || !CanOfferOrphanDelete) return;
        if (!_dialogs.Confirm(string.Format(Format.PtBr, Strings.Games_OrphanPartsConfirm, _orphanParts.Count,
                UlCfgFile.DescribeParts(_orphanParts)))) return;
        try
        {
            var n = await UseDriveAsync(() => _backend.DeleteOrphanUlParts(t.Root));
            SetStatus(string.Format(Format.PtBr, Strings.Games_OrphanPartsDeleted, n));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus(ErrorReporter.Banner(e, Strings.Games_OrphanPartsDeleteFailed), isError: true);
        }
        await RescanAsync();
        RevalidateAll();
    }

    private void OnItemChanged(PendingGameViewModel item)
    {
        if (Target is { } t) item.Revalidate(t, OldOpl, Zso);
        AddToDriveCommand.NotifyCanExecuteChanged();
    }

    private void OnPendingChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        AddToDriveCommand.NotifyCanExecuteChanged();
        ClearFinishedCommand.NotifyCanExecuteChanged();
    }

    private void RevalidateAll()
    {
        if (Target is not { } t) return;
        foreach (var p in Pending) p.Revalidate(t, OldOpl, Zso);
        AddToDriveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Rereads free space (it shrinks with each game). Keeps the old target if the drive cannot be read now.</summary>
    private DriveTarget? RefreshTarget()
    {
        if (Target is not { } t) return null;
        try { Target = WithNaming(_drives.GetTarget(t.Root)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return Target;
    }

    private bool CanAddToDrive() => HasDrive && IsIdle && Pending.Any(p => p.CanAdd);

    [RelayCommand(CanExecute = nameof(CanAddToDrive), IncludeCancelCommand = true)]
    private async Task AddToDriveAsync(CancellationToken ct)
    {
        if (IsLocked) return;
        var queue = Pending.Where(p => p.CanAdd).ToList();
        IsAdding = true;
        SetStatus(null);
        var cancelled = false;
        var cancelledAfterCopy = false;
        var op = BeginOperation(indeterminate: false);
        _meter = new QueueMeter(queue.Select(p => p.Model.Disc?.SizeBytes ?? 0).ToList());
        var anyFailed = false;
        try
        {
            for (var i = 0; i < queue.Count; i++)
            {
                var item = queue[i];
                if (ct.IsCancellationRequested) { cancelled = true; break; }
                var target = RefreshTarget()!;
                item.Revalidate(target, OldOpl, Zso);
                if (!item.CanAdd)
                {
                    item.Result = item.Problem;
                    item.ResultIsError = true;
                    continue;
                }

                ProgressText = string.Format(Format.PtBr, Strings.Games_CopyingNofM, i + 1, queue.Count, item.Title);
                ProgressPercent = 0;
                SpeedText = null;
                StageText = null;
                _queueIndex = i;
                QueueText = string.Format(Format.PtBr, Strings.Progress_QueueGame, i + 1, queue.Count);
                ReportQueue(op, 0);
                item.IsWorking = true;
                item.Result = Strings.Games_Copying;
                item.ResultIsError = false;
                try
                {
                    await AddOneAsync(item, target, op, ct);
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    // Off the screen thread: it reads the drive (the row is not editable while the queue runs).
                    if (await UseDriveAsync(() => IsOnDrive(item, target)))
                    {
                        // Cancelled during the art step: the game itself is complete on the drive.
                        cancelledAfterCopy = true;
                        item.IsDone = true;
                        item.Result = Strings.Games_CopiedNoArt;
                        item.ResultIsError = false;
                    }
                    else
                    {
                        item.Result = Strings.Games_Cancelled;
                        item.ResultIsError = true;
                    }
                    break;
                }
                catch (Exception e)
                {
                    // A short line on the row (what to do); the four parts and the technical text open with "Ver detalhes".
                    anyFailed = true;
                    var (text, info) = ErrorReporter.Line(e, Strings.Games_CopyFailed);
                    item.Result = text;
                    item.ResultError = info;
                    item.ResultIsError = true;
                }
                finally
                {
                    item.IsWorking = false;
                }
            }
        }
        finally
        {
            IsAdding = false;
            ProgressText = null;
            StageText = null;
            SpeedText = null;
            ProgressPercent = 0;
            EndOperation(op, anyFailed && !cancelled);
        }
        if (cancelled) SetStatus(cancelledAfterCopy ? Strings.Games_QueueCancelledAfterCopy : Strings.Games_QueueCancelled);
        RefreshTarget();
        await RescanAsync();
        RevalidateAll();
    }

    /// <summary>
    /// True when the game's final file (or its ul.cfg entry) exists. The copy refuses to start if it already existed,
    /// so after a cancellation this means the copy itself finished (only the art step was interrupted).
    /// </summary>
    private static bool IsOnDrive(PendingGameViewModel item, DriveTarget target)
    {
        if (item.Model.Disc is not { } disc) return false;
        try
        {
            if (item.Mode == CopyMode.Ul) return UlCfgFile.Contains(target.Root, disc.Code);
            return File.Exists(target.GamePath(disc with { Media = item.Media }, item.Title, item.Mode));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private async Task AddOneAsync(PendingGameViewModel item, DriveTarget target, OperationProgress op, CancellationToken ct)
    {
        var enabled = new HashSet<ArtType>(Enum.GetValues<ArtType>());
        var manual = item.ManualArt;
        if (manual is not null) enabled.ExceptWith(manual.Slots);

        var progress = new Progress<CopyProgress>(p =>
        {
            ProgressPercent = p.BytesTotal > 0 ? 100.0 * p.BytesDone / p.BytesTotal : 0;
            SpeedText = Format.Speed(p.BytesPerSecond);
            StageText = p.Stage;
            ReportQueue(op, p.BytesTotal > 0 ? (double)p.BytesDone / p.BytesTotal : 0);
        });
        var result = await _backend.AddAsync(item.Model, target, enabled, progress, ct);

        var notFound = result.Art.NotFound.ToList();
        var failed = result.Art.Failed.ToList();
        if (manual is not null && item.Model.Disc is { } disc)
        {
            StageText = Strings.Games_SavingArt;
            failed.AddRange(await manual.ApplyAsync(_art, disc.Code.Value, target.Root, ct));
        }

        item.IsDone = true;
        var parts = new List<string> { Strings.Games_Done };
        if (result.Warning is { Length: > 0 } w) parts.Add(w);
        if (notFound.Count > 0) parts.Add(string.Format(Format.PtBr, Strings.Games_ArtNotFound, ArtLabels.Join(notFound)));
        if (failed.Count > 0) parts.Add(string.Format(Format.PtBr, Strings.Games_ArtFailed, ArtLabels.Join(failed)));
        item.Result = string.Join(" ", parts);
        item.ResultIsError = false;
    }

    private bool CanEditList() => !IsAdding;

    /// <summary>"Ver detalhes" on a row of the queue that failed: the one error window.</summary>
    [RelayCommand]
    private void ShowItemError(PendingGameViewModel? item)
    {
        if (item?.ResultError is { } info) _dialogs.ShowError(info);
    }

    [RelayCommand(CanExecute = nameof(CanEditList))]
    private void RemovePending(PendingGameViewModel? item)
    {
        if (item is not null) Pending.Remove(item);
    }

    [RelayCommand(CanExecute = nameof(CanEditList))]
    private void ClearFinished()
    {
        foreach (var done in Pending.Where(p => p.IsDone).ToList()) Pending.Remove(done);
    }

    /// <summary>Double click on a game (on the drive or in the list to add).</summary>
    [RelayCommand]
    private void OpenArt(object? item)
    {
        switch (item)
        {
            case InstalledGameViewModel g:
                if (Target is not { } t) return;
                // Saving art writes to the drive: not while a copy runs nor while Prepare scans (and cleans) it.
                if (!IsIdle) { SetStatus(BusyMessage, isError: true); return; }
                if (g.Model.Code is not { } code || g.ArtKey is not { } key) { SetStatus(Strings.Games_NoCodeForArt, isError: true); return; }
                // PS2 art belongs to the code, so every copy of the same code shows it.
                var shared = !g.IsPs1 && Installed.Any(o => o != g && !o.IsPs1 && o.Model.Code == code);
                var picker = ArtPickerViewModel.ForInstalled(ArtFor(g), _dialogs, code, g.Title, t.Root, key, shared);
                picker.Saved += async (_, _) => await RescanAsync();
                _dialogs.ShowArtPicker(picker);
                break;

            case PendingGameViewModel p:
                if (p.Model.Disc is not { } disc) { SetStatus(Strings.Games_NoCodeForArt, isError: true); return; }
                if (p.IsDone) { SetStatus(Strings.Games_ArtAfterDone); return; }
                _dialogs.ShowArtPicker(ArtPickerViewModel.ForPending(_art, _dialogs, disc.Code, p.Title, p.ManualArt,
                    selection => p.ManualArt = selection));
                break;
        }
    }

    /// <summary>Any selected game; a PS2 game with no code is allowed here so the click can say why it cannot.</summary>
    private bool CanRename() => CanUseDrive() && Selected is not null;

    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task RenameAsync()
    {
        if (Target is not { } t || Selected is not { } row) return;
        if (row.IsPs1) { await RenamePs1Async(t, row.Model); return; }
        var game = row.Model;
        if (game.Code is not { } code) { SetStatus(Strings.Games_RenameNoCode, isError: true); return; }

        // The title base never blocks renaming: without it the current title is suggested.
        string? fromBase = null;
        try { fromBase = (await _backend.TitlesAsync(CancellationToken.None)).Find(code); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException) { }
        if (!SameRoot(Target, t) || !CanRename()) return; // things changed while the base loaded

        var suggested = GameFileName.SanitizeTitle(string.IsNullOrWhiteSpace(fromBase) ? game.Title : fromBase);
        var vm = new RenameViewModel(game, GameNaming.For(t.FileSystem), suggested);
        if (!_dialogs.AskRename(vm) || !vm.CanAccept) return;
        if (!SameRoot(Target, t)) return; // the drive changed while the window was open
        if (!CanRename()) { SetStatus(BusyMessage, isError: true); return; }

        var finalName = vm.FinalName;
        string? error = null;
        bool reread;
        IsPanelBusy = true;
        try
        {
            try
            {
                await UseDriveAsync(() => { _backend.Rename(t.Root, game, finalName); return true; });
            }
            catch (StickEditException e) { error = ErrorReporter.DoText(e); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = ErrorReporter.Banner(e, Strings.Games_RenameFailed); }
            // An ISO is found again by its folder and new name; a ul game keeps its key. After a failure the list is
            // reread too: an interrupted ul rename may have left parts that now show as leftovers.
            var renamed = error is not null || game.Storage == GameStorage.Ul
                ? game
                : game with { Path = Path.Combine(Path.GetDirectoryName(game.Path) ?? "", finalName) };
            reread = await RescanAsync(StickExam.KeyOf(renamed));
        }
        finally
        {
            IsPanelBusy = false;
        }
        if (error is not null) SetStatusAfter(reread, error, isError: true);
        else SetStatusAfter(reread, Strings.Games_Renamed);
    }

    /// <summary>"Padronizar nomes": previews the standard name of every PS2 game, then renames the checked rows.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task FixNamesAsync()
    {
        if (Target is not { } t) return;
        var ps2 = Installed.Where(g => !g.IsPs1).Select(g => g.Model).ToList();

        ITitleLookup titles;
        try { titles = await _backend.TitlesAsync(CancellationToken.None); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            SetStatus(Strings.Names_Offline, isError: true);
            return;
        }
        if (!SameRoot(Target, t) || !CanUseDrive()) return; // things changed while the base loaded

        var fixes = StickExam.Examine(t.Root, ps2, [], titles, GameNaming.For(t.FileSystem)).Names;
        if (fixes.Count == 0) { SetStatus(Strings.Names_NothingToFix); return; }

        var vm = new NameFixesViewModel(fixes);
        if (!_dialogs.PickNameFixes(vm)) return;
        var chosen = vm.Chosen;
        if (chosen.Count == 0) return;
        if (!CanUseDrive()) { SetStatus(BusyMessage, isError: true); return; }

        var done = 0;
        var failures = new List<string>();
        bool reread;
        IsPanelBusy = true;
        try
        {
            foreach (var fix in chosen)
            {
                try
                {
                    await UseDriveAsync(() => { _backend.Rename(t.Root, fix.Game, fix.ProposedName); return true; });
                    done++;
                }
                catch (StickEditException e) { failures.Add($"{fix.CurrentName}: {ErrorReporter.DoText(e)}"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    failures.Add($"{fix.CurrentName}: {ErrorReporter.Banner(e, Strings.Games_RenameFailed)}");
                }
            }
            reread = await RescanAsync();
        }
        finally
        {
            IsPanelBusy = false;
        }

        SetStatusAfter(reread, string.Format(Format.PtBr, Strings.Names_Done, done), isError: failures.Count > 0);
        if (failures.Count > 0) _dialogs.ShowError(ReportLines.AsError(Strings.Names_SomeFailed, string.Format(Format.PtBr, Strings.Names_Done, done), failures));
    }

    private bool CanDelete() => CanUseDrive() && Selected is not null;

    /// <summary>Most files named in the question before "e mais N arquivos".</summary>
    private const int DeleteListMax = 5;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (Target is not { } t || Selected is not { } row) return;
        var game = row.Model;
        var all = Installed.Select(g => g.Model).ToList();

        DeletePlan plan;
        try
        {
            plan = await UseDriveAsync(() => _backend.PlanDelete(t.Root, game, all));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var text = ErrorReporter.Banner(e, Strings.Games_DeletePlanFailed);
            Selected = null;
            await RescanAsync();
            SetStatus(text, isError: true);
            return;
        }
        if (!SameRoot(Target, t) || !CanDelete()) return; // things changed while the plan was made

        if (!_dialogs.ConfirmDanger(DeleteMessage(t.Root, row.Title, plan), Strings.Delete_Confirm)) return;
        if (!SameRoot(Target, t)) return; // the drive changed while the question was open
        if (!CanDelete()) { SetStatus(BusyMessage, isError: true); return; }

        IReadOnlyList<string> failures;
        bool reread;
        IsPanelBusy = true;
        try
        {
            try
            {
                failures = await UseDriveAsync(() => _backend.Delete(t.Root, plan));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures = [ErrorReporter.Banner(e, Strings.Games_DeletePlanFailed)];
            }
            Selected = null;
            reread = await RescanAsync();
        }
        finally
        {
            IsPanelBusy = false;
        }
        if (failures.Count == 0) SetStatusAfter(reread, Strings.Games_Deleted);
        else if (failures is [StickGameEdits.StickMissingText]) SetStatus(StickGameEdits.StickMissingText, isError: true);
        else SetStatusAfter(reread, string.Format(Format.PtBr, Strings.Games_DeleteFailed, string.Join(" ", failures)), isError: true);
    }

    /// <summary>The question: what goes (names relative to the drive, at most five), the art and the folder that stays.</summary>
    private static string DeleteMessage(string root, string title, DeletePlan plan)
    {
        var names = plan.Files.Select(f => Path.GetRelativePath(root, f))
            .Concat(plan.Folders.Select(f => Path.GetRelativePath(root, f).TrimEnd('\\') + "\\"))
            .ToList();
        var lines = new List<string>
        {
            string.Format(Format.PtBr, Strings.Delete_Question, title),
            "",
            Strings.Delete_WhatGoes,
        };
        lines.AddRange(names.Take(DeleteListMax));
        if (names.Count > DeleteListMax) lines.Add(string.Format(Format.PtBr, Strings.Delete_AndMore, names.Count - DeleteListMax));
        if (plan.ArtFiles.Count > 0) { lines.Add(""); lines.Add(Strings.Delete_ArtGoes); }
        if (plan.KeptFolder is { } kept)
        {
            lines.Add("");
            lines.Add(string.Format(Format.PtBr, Strings.Delete_SavesKept, Path.GetRelativePath(root, kept)));
        }
        return string.Join("\n", lines);
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive), IncludeCancelCommand = true)]
    private async Task FillArtAsync(CancellationToken ct)
    {
        if (Target is not { } t) return;
        var games = Installed.Select(g => g.Model).ToList();
        IsPanelBusy = true;
        IsFilling = true;
        SetStatus(null);
        ProgressPercent = 0;
        ProgressText = null;
        var op = BeginOperation(indeterminate: true);
        ProgressText = Strings.Progress_ArtLoading;
        ArtFillReport? report = null;
        var cancelled = false;
        var failed = false;
        string? failText = null;
        var reread = true;
        try
        {
            // Progress is created here, on the UI thread, so its callbacks update the bound properties like the queue does.
            var progress = new Progress<ArtFillProgress>(p =>
            {
                if (!ReferenceEquals(_operation, op)) return;   // a late report of a job that ended
                ProgressText = string.Format(Format.PtBr, Strings.Fill_Progress, p.Done, p.Total, p.Title);
                ProgressPercent = p.Total > 0 ? p.Done * 100.0 / p.Total : 0;
                if (p.Total > 0) IsProgressIndeterminate = false;
                ReportOperation(op, p.Done, p.Total);
            });
            try
            {
                report = await UseDriveAsync(() => _backend.FillArtAsync(t.Root, games, progress, ct));
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (Exception e)
            {
                // No internet is the usual cause and stays on the line; anything else is not expected (a bug of ours included):
                // it is recorded and opens the error window too. Never swallowed.
                failed = true;
                failText = e is HttpRequestException or TaskCanceledException
                    ? ErrorReporter.Banner(e, Strings.Fill_Failed)
                    : ErrorReporter.BannerOrWindow(_dialogs, e, Strings.Fill_Failed);
            }
            reread = await RescanAsync();
        }
        finally
        {
            IsFilling = false;
            IsPanelBusy = false;
            ProgressText = null;
            ProgressPercent = 0;
            EndOperation(op, failed);
        }

        if (cancelled) SetStatusAfter(reread, Strings.Fill_Cancelled);
        else if (failed) SetStatusAfter(reread, failText ?? Strings.Fill_Failed, isError: true);
        else if (report is not null)
        {
            SetStatusAfter(reread, report.CoversPut == 1 ? Strings.Fill_DoneOne : string.Format(Format.PtBr, Strings.Fill_Done, report.CoversPut));
            if (report.WithoutCover.Count > 0)
                _dialogs.ShowReport(Strings.Fill_ReportTitle, ReportLines.Capped(report.WithoutCover.Select(w => $"{w.Title}: {w.Why}").ToList()));
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task ImportArtFolderAsync()
    {
        if (Target is not { } t) return;
        var folder = _dialogs.PickFolder(Strings.Games_PickArtFolder);
        if (folder is null) return;
        try
        {
            var count = await UseDriveAsync(() => _art.ImportFolder(folder, t.Root, overwrite: false));
            SetStatus(string.Format(Format.PtBr, Strings.Games_ArtImported, count));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus(ErrorReporter.Banner(e, Strings.Games_ArtImportFailed), isError: true);
            return;
        }
        await RescanAsync();
    }
}
