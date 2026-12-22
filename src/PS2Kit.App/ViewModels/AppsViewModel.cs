using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Progress;
using PS2Kit.App.Services;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Apps" screen: what is in <c>APPS</c> of the chosen stick with the state of each version, the catalog to install from,
/// "App do computador" and the OPL kit. Every action that writes keeps the stick it began with and checks it again after each window.
/// </summary>
/// <param name="snes">The Super Nintendo section; null while it is hidden (<see cref="PendingFeatures.SuperNintendo"/>): then the tab has no such section.</param>
public sealed partial class AppsViewModel(IAppsBackend backend, IDialogService dialogs, Func<bool> checkOnOpen, ITaskbarProgress? taskbar = null,
    Func<TimeSpan, Task>? errorDelay = null, ISnesBackend? snes = null) : ObservableObject
{
    private SnesViewModel? _snes;

    /// <summary>The "Super Nintendo" section; null while that function is hidden.</summary>
    public SnesViewModel? Snes => snes is null ? null : _snes ??= new SnesViewModel(this, snes, dialogs);

    /// <summary>The section's way to write: the same one of every action of the tab (lock, progress, status, reread).</summary>
    internal Task RunWriteAsync(string title, bool cancellable, Func<IProgress<double>, CancellationToken, Task<string>> work) =>
        Target is { } t ? WriteAsync(t, title, cancellable, work) : Task.CompletedTask;

    /// <summary>A line of the section in the tab's status (a choice that writes nothing, or why it was refused).</summary>
    internal void Say(string? text, bool isError = false) => SetStatus(text, isError);

    private readonly ITaskbarProgress _taskbar = taskbar ?? NullTaskbarProgress.Instance;

    private const string LanguageFile = "lang_Portuguese_BR.lng";

    public ObservableCollection<StickAppRow> OnStick { get; } = new();
    public ObservableCollection<CatalogRow> Catalog { get; } = new();

    /// <summary>The drive box shown on top of the screen; set by <see cref="MainViewModel"/>.</summary>
    public DriveViewModel? DriveBar { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDrive))]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand), nameof(InstallCommand), nameof(UpdateCommand), nameof(RemoveCommand),
        nameof(InstallLocalCommand), nameof(BuildKitCommand), nameof(RereadCommand))]
    public partial DriveTarget? Target { get; private set; }

    public bool HasDrive => Target is not null;

    /// <summary>The tab is reading or writing the stick.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand), nameof(InstallCommand), nameof(UpdateCommand), nameof(RemoveCommand),
        nameof(InstallLocalCommand), nameof(BuildKitCommand), nameof(RereadCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Set by <see cref="MainViewModel"/> while another screen works on a drive: nothing is read or written here.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(LockNotice))]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand), nameof(InstallCommand), nameof(UpdateCommand), nameof(RemoveCommand),
        nameof(InstallLocalCommand), nameof(BuildKitCommand), nameof(RereadCommand))]
    public partial bool IsLocked { get; set; }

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

    /// <summary>The tab was opened at least once: before that, drive changes read nothing (the locks and banners of other tabs stay as they are).</summary>
    private bool _opened;

    public bool IsIdle => !IsBusy && !IsLocked;

    /// <summary>Shown on the screen while it is locked (the buttons are off then): why, and what to do; null otherwise.</summary>
    public string? LockNotice => IsLocked ? LockedText ?? Strings.Games_WaitForFormat : null;

    /// <summary>The "Com o idioma português" box of the OPL line.</summary>
    [ObservableProperty] public partial bool WithLanguage { get; set; } = true;

    [ObservableProperty] public partial string? Status { get; private set; }
    [ObservableProperty] public partial bool IsError { get; private set; }

    // ---- the progress block (one at a time: the tab never reads and writes at once)

    /// <summary>What the bar says is being done.</summary>
    [ObservableProperty] public partial string? ProgressTitle { get; private set; }

    /// <summary>0..100 of the bar; meaningless while <see cref="IsProgressIndeterminate"/> is on.</summary>
    [ObservableProperty] public partial double ProgressValue { get; private set; }

    /// <summary>True while nothing can be measured (reading the stick, looking for versions, writing a file).</summary>
    [ObservableProperty] public partial bool IsProgressIndeterminate { get; private set; } = true;

    [ObservableProperty] public partial string? ProgressDetail { get; private set; }
    [ObservableProperty] public partial string? ProgressRemaining { get; private set; }

    /// <summary>Stops the download or the writing in course ("Cancelar" of the progress block); null when nothing is being written.</summary>
    public IRelayCommand? ProgressCancel => IsWriting && _cancellable && !_stickPhase ? CancelWriteCommand : null;

    private CancellationTokenSource? _writeCts;

    // Only a job that downloads can be cancelled, and only until the downloads end: after that the stick is being written.
    private bool _cancellable;
    private bool _stickPhase;
    private OperationProgress? _operation;

    [RelayCommand(CanExecute = nameof(CanCancelWrite))]
    private void CancelWrite()
    {
        if (!CanCancelWrite()) return;
        _writeCts?.Cancel();
        CancelWriteCommand.NotifyCanExecuteChanged();
    }

    private bool CanCancelWrite() => _writeCts is { IsCancellationRequested: false } && _cancellable && !_stickPhase;

    /// <summary>Starts a bar with nothing to measure; <paramref name="title"/> says what is going on.</summary>
    private OperationProgress BeginProgress(string title)
    {
        ProgressTitle = title;
        ProgressValue = 0;
        IsProgressIndeterminate = true;
        ProgressDetail = null;
        ProgressRemaining = null;
        var op = new OperationProgress(_taskbar, delay: errorDelay);
        _operation = op;
        op.Indeterminate();
        return op;
    }

    /// <summary>A 0..1 report of the whole job: the bar becomes determinate, with the percent and the time left.</summary>
    private void ShowFraction(OperationProgress op, double fraction)
    {
        if (!ReferenceEquals(_operation, op)) return;   // a late report of a job that already ended
        fraction = Math.Clamp(fraction, 0, 1);
        IsProgressIndeterminate = false;
        op.Report((long)Math.Round(fraction * 1000), 1000);
        if (fraction >= AppCenter.DownloadShare - 1e-9)
        {
            // The downloads are done: from here on the stick is written, and that is not cancelled halfway.
            ProgressDetail = Strings.Progress_AppsWriting;
            ProgressValue = fraction * 100;   // after the text: whoever sees the value sees its text
            ProgressRemaining = null;
            if (!_stickPhase)
            {
                _stickPhase = true;
                OnPropertyChanged(nameof(ProgressCancel));
                CancelWriteCommand.NotifyCanExecuteChanged();
            }
            return;
        }
        ProgressDetail = string.Format(Format.Culture, Strings.Progress_AppsDownloading, Math.Round(fraction * 100));
        ProgressRemaining = op.RemainingText;
        ProgressValue = fraction * 100;
    }

    private void EndProgress(OperationProgress op, bool failed)
    {
        // Ends once: a second call (the finally after the run) must not clear the red of a failure before its 3 s are over.
        if (!ReferenceEquals(_operation, op)) return;
        _operation = null;
        if (failed) _ = op.FailAsync();
        else op.Finish();
    }

    /// <summary>The four parts of the failure the status tells about (for "Ver detalhes"); null for any other status.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusError))]
    [NotifyCanExecuteChangedFor(nameof(ShowStatusErrorCommand))]
    public partial ErrorInfo? StatusError { get; private set; }

    public bool HasStatusError => StatusError is not null;

    [RelayCommand(CanExecute = nameof(HasStatusError))]
    private void ShowStatusError()
    {
        if (StatusError is { } info) dialogs.ShowError(info);
    }

    private void SetStatus(string? message, bool isError = false, ErrorInfo? error = null)
    {
        Status = message;
        IsError = isError;
        StatusError = error;
    }

    /// <summary>Same drive root (the free space in a <see cref="DriveTarget"/> changes with every refresh).</summary>
    private static bool SameRoot(DriveTarget? a, DriveTarget? b) =>
        a is not null && b is not null && string.Equals(a.Root, b.Root, StringComparison.OrdinalIgnoreCase);

    // Readings and writings may overlap (the drive box rereads while an action ends): the tab is busy until the last one is done.
    private int _working;
    private int _writing;

    /// <summary>An action is writing on the stick (a plain reading is not): the window asks before closing, and nothing else reads meanwhile.</summary>
    public bool IsWriting => _writing > 0;

    private void BeginWork()
    {
        _working++;
        IsBusy = true;
    }

    private void EndWork()
    {
        _working--;
        IsBusy = _working > 0;
    }

    private bool CanUseDrive() => HasDrive && IsIdle;

    /// <summary>Called when the user picks a drive (or null when none). Rereads from what is already known; no lookup on the internet.</summary>
    public async Task SetDriveAsync(DriveTarget? target)
    {
        var same = SameRoot(target, Target);
        Target = target;
        if (target is null)
        {
            Clear();
            SetStatus(null);   // the empty list says "Escolha o pendrive…": once is enough
            return;
        }
        if (!same)
        {
            Clear();
            SetStatus(null);
        }
        if (!_opened) return;
        await ReadBusyAsync(checkOnline: false, force: false, working: null, keepStatus: same);
    }

    /// <summary>Called when the user opens the tab: reads the stick and, when the setting says so, looks for new versions.</summary>
    public async Task OpenedAsync()
    {
        _opened = true;
        // The ROMs are of the computer: they are read with or without a stick, beside the reading of the stick.
        var roms = Snes?.OpenedAsync() ?? Task.CompletedTask;
        if (Target is null)
        {
            Clear();
            SetStatus(null);   // the empty list says "Escolha o pendrive…": once is enough
            await roms;
            return;
        }
        var online = checkOnOpen();
        await ReadBusyAsync(online, force: false, working: online ? Strings.Apps_Looking : null, keepStatus: false);
        await roms;
    }

    /// <summary>"Procurar versões novas": asks GitHub again, whatever the cache says.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task CheckNowAsync()
    {
        if (Target is null) return;
        await ReadBusyAsync(checkOnline: true, force: true, working: Strings.Apps_Looking, keepStatus: false, doneText: Strings.Apps_CheckDone);
    }

    /// <summary>F5: reads the stick again with what is already known (cache); never asks GitHub, so pressing it often costs no request.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task RereadAsync()
    {
        if (Target is null) return;
        await ReadBusyAsync(checkOnline: false, force: false, working: null, keepStatus: false);
    }

    private void Clear()
    {
        OnStick.Clear();
        OnPropertyChanged(nameof(StickEmptyText));
        Catalog.Clear();
        _snes?.Clear();
    }

    private Func<Task>? _waiting;

    /// <summary>A reading was asked while another tab had the stick (choosing a drive makes Jogos read it first).</summary>
    internal bool ReadWaits => _waiting is not null;

    /// <summary>Makes the reading that waited; <see cref="MainViewModel"/> calls it when the tab is free again.</summary>
    internal Task ReadWaitingAsync()
    {
        var read = _waiting;
        _waiting = null;
        return read is null ? Task.CompletedTask : read();
    }

    private async Task ReadBusyAsync(bool checkOnline, bool force, string? working, bool keepStatus, string? doneText = null)
    {
        // A write ends with its own reread: reading now would answer for the same stick twice and overwrite its status.
        if (Target is not { } t) return;
        if (IsLocked)
        {
            _waiting = () => ReadBusyAsync(checkOnline, force, working, keepStatus, doneText);
            return;
        }
        if (IsWriting) return;
        _waiting = null;
        BeginWork();
        if (working is not null) SetStatus(working);
        // Nothing to measure while the stick is read or GitHub is asked: the bar just moves, and says which of the two it is.
        ProgressTitle = working ?? Strings.Client_Reading;
        ProgressValue = 0;
        IsProgressIndeterminate = true;
        ProgressDetail = null;
        ProgressRemaining = null;
        try
        {
            var (ok, notice) = await ReadAsync(t, checkOnline, force);
            if (!ok) SetStatus(Strings.Apps_ReadFailed, isError: true);
            else if (notice is not null) SetStatus(notice);
            else if (doneText is not null && SameRoot(Target, t)) SetStatus(doneText);
            else if (!keepStatus && working is not null) SetStatus(null);
        }
        finally
        {
            EndWork();
        }
    }

    /// <summary>Rereads the stick and fills both lists. Ok false only when the stick could not be read.</summary>
    private async Task<(bool Ok, string? Notice)> ReadAsync(DriveTarget t, bool checkOnline, bool force)
    {
        AppsSnapshot snapshot;
        try
        {
            snapshot = await backend.ReadAsync(t.Root, checkOnline, force, CancellationToken.None);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ErrorReporter.Record(e, Strings.Apps_ReadFailed);
            return (false, null);
        }
        if (!SameRoot(Target, t)) return (true, null);   // the drive changed meanwhile
        Clear();
        foreach (var app in snapshot.OnStick) OnStick.Add(new StickAppRow(app));
        OnPropertyChanged(nameof(StickEmptyText));
        foreach (var entry in snapshot.Catalog) Catalog.Add(new CatalogRow(entry, t.FileSystem));
        if (Snes is { } section) await section.RefreshAsync(t.Root, snapshot.OnStick);
        return (true, snapshot.Notice);
    }

    /// <summary>
    /// The one way every action writes: the stick is checked again (it may have changed while a window was open), the work runs,
    /// its text (or the explained error) becomes the status and the lists are read again.
    /// </summary>
    private async Task WriteAsync(DriveTarget t, string title, bool cancellable, Func<IProgress<double>, CancellationToken, Task<string>> work)
    {
        if (!SameRoot(Target, t))
        {
            SetStatus(StickGameEdits.StickMissingText, isError: true);
            return;
        }
        if (!IsIdle)
        {
            // A reading (or another tab) took the stick while a window was open: say so instead of doing nothing.
            SetStatus(IsLocked ? LockNotice : Strings.Apps_WaitRead);
            return;
        }
        _writing++;
        using var cts = new CancellationTokenSource();
        _writeCts = cts;
        _cancellable = cancellable;
        _stickPhase = false;
        OnPropertyChanged(nameof(IsWriting));
        OnPropertyChanged(nameof(ProgressCancel));
        CancelWriteCommand.NotifyCanExecuteChanged();
        BeginWork();
        var op = BeginProgress(title);
        var failedRun = false;
        try
        {
            SetStatus(Strings.Apps_Working);
            string text;
            var isError = false;
            ErrorInfo? error = null;
            try
            {
                text = await work(new UiProgress<double>(f => ShowFraction(op, f)), cts.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                // The user's own Cancelar: not an error, no window, nothing recorded.
                text = Strings.Apps_Cancelled;
            }
            catch (Exception e) when (e is StickEditException or AppDownloadException)
            {
                // Expected refusals: the message is ours and says what to do.
                text = ErrorReporter.DoText(e);
                isError = true;
                failedRun = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                text = ErrorReporter.Banner(e, Strings.Apps_WriteFailed, out error);
                isError = true;
                failedRun = true;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Not expected: never swallowed. The record and the error window get it; the status says it too.
                text = Strings.Apps_Unexpected;
                isError = true;
                failedRun = true;
                error = ErrorReporter.Show(dialogs, e, Strings.Apps_Unexpected);
            }
            EndProgress(op, failedRun);
            if (!SameRoot(Target, t))
            {
                // Another stick was chosen while this one was written (its reading was skipped): the text is about the old
                // stick, so the new one is read now instead.
                await ReadCurrentAsync();
                return;
            }
            SetStatus(text, isError, error);
            var (ok, _) = await ReadAsync(t, checkOnline: false, force: false);
            if (!ok) SetStatus($"{text} {Strings.Apps_ReadFailed}", isError: true, error);
        }
        finally
        {
            EndProgress(op, false);   // only when the run left before ending it (a no-op otherwise)
            _writeCts = null;
            _cancellable = false;
            _stickPhase = false;
            _writing--;
            OnPropertyChanged(nameof(IsWriting));
            OnPropertyChanged(nameof(ProgressCancel));
            EndWork();
        }
    }

    private async Task ReadCurrentAsync()
    {
        if (Target is not { } now)
        {
            Clear();
            SetStatus(Strings.Apps_ChooseDrive);
            return;
        }
        SetStatus(null);
        var (ok, notice) = await ReadAsync(now, checkOnline: false, force: false);
        if (!ok) SetStatus(Strings.Apps_ReadFailed, isError: true);
        else if (notice is not null) SetStatus(notice);
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task InstallAsync(CatalogRow? row)
    {
        if (Target is not { } t || row is null) return;
        var withLanguage = WithLanguage && row.IsOpl;
        await WriteAsync(t, Strings.Progress_AppsWorking, true, (progress, ct) =>
            OfferingNewestAsync(newest => backend.InstallAsync(t.Root, row.AppId, withLanguage, progress, ct, newest)));
    }

    /// <summary>
    /// Runs a download-and-write job. When the tested version of an app is gone from its source (and this computer has no copy),
    /// nothing was written yet: the user is asked, once, whether the newest may go in instead. Yes runs the job again allowing
    /// it, for this one time (the setting stays as it is); No leaves the stick alone and says so. Network trouble never asks.
    /// </summary>
    private async Task<string> OfferingNewestAsync(Func<bool, Task<string>> run)
    {
        try
        {
            return await run(false);
        }
        catch (TestedGoneException gone)
        {
            if (!dialogs.Confirm(TestedGoneQuestion(gone.Apps))) return Strings.Apps_TestedGoneDeclined;
            // The bar starts over with the second run: its downloads can be cancelled again.
            if (_stickPhase)
            {
                _stickPhase = false;
                OnPropertyChanged(nameof(ProgressCancel));
                CancelWriteCommand.NotifyCanExecuteChanged();
            }
            return await run(true);
        }
    }

    private static string TestedGoneQuestion(IReadOnlyList<TestedGoneApp> apps)
    {
        static string Name(TestedGoneApp app) => string.IsNullOrWhiteSpace(app.Version) ? app.Title : $"{app.Title} ({app.Version})";
        return apps.Count == 1
            ? string.Format(Format.Culture, Strings.Apps_TestedGoneQuestion, Name(apps[0]))
            : string.Format(Format.Culture, Strings.Apps_TestedGoneQuestionMany, string.Join(", ", apps.Select(Name)));
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task UpdateAsync(StickAppRow? row)
    {
        if (Target is not { } t || row is not { CanUpdate: true, App.AppId: { } id }) return;
        await WriteAsync(t, Strings.Progress_AppsWorking, true, async (progress, ct) =>
        {
            // The language comes along when the stick already has the Portuguese file.
            var withLanguage = await Task.Run(() => File.Exists(Path.Combine(t.Root, "LNG", LanguageFile)));
            return await OfferingNewestAsync(newest => backend.InstallAsync(t.Root, id, withLanguage, progress, ct, newest));
        });
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task RemoveAsync(StickAppRow? row)
    {
        if (Target is not { } t || row is null) return;
        var onlyInConf = row.App.State == AppState.OnlyInConfApps;
        var question = onlyInConf
            ? string.Format(Format.Culture, Strings.Apps_RemoveConfQuestion, row.Title)
            : string.Format(Format.Culture, Strings.Apps_RemoveQuestion, row.Title, row.FolderName);
        if (!dialogs.ConfirmDanger(question, Strings.Apps_RemoveButton)) return;
        var removed = false;
        await WriteAsync(t, Strings.Progress_AppsRemoving, false, async (_, _) =>
        {
            await Task.Run(() => backend.Remove(t.Root, row.App));
            removed = true;
            return string.Format(Format.Culture, onlyInConf ? Strings.Apps_RemovedConf : Strings.Apps_Removed, row.Title);
        });
        if (removed && row.App.AppId is { } appId) await OfferLeftoverAsync(t, row.Title, appId);
    }

    /// <summary>
    /// After a catalog app is gone: the folder it made in the root of the stick (NHDDL's <c>nhddl</c>) is offered with a second
    /// question, Cancelar by default, and deleted in a write of its own. One that may not be deleted is only mentioned.
    /// </summary>
    private async Task OfferLeftoverAsync(DriveTarget t, string title, string appId)
    {
        if (!SameRoot(Target, t)) return;   // another stick now: the question would be about the wrong one
        LeftoverFound? found;
        try { found = await Task.Run(() => backend.FindLeftover(t.Root, appId)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }   // the app is gone; the folder is just not looked at
        if (found is null || !SameRoot(Target, t)) return;
        var kept = string.Format(Format.Culture, Strings.Apps_RemovedKept, title, found.Folder);
        if (!found.CanDelete || !dialogs.ConfirmDanger(string.Format(Format.Culture, Strings.Apps_LeftoverQuestion, title, found.Folder), Strings.Apps_LeftoverButton))
        {
            SetStatus(kept);
            return;
        }
        await WriteAsync(t, Strings.Progress_AppsRemoving, false, async (_, _) =>
        {
            try { await Task.Run(() => backend.RemoveLeftover(t.Root, appId)); }
            // The app is gone already: the text says so, and what to do about the folder that stayed.
            catch (Exception e) when (e is StickEditException or IOException or UnauthorizedAccessException)
            {
                throw new StickEditException(string.Format(Format.Culture, Strings.Apps_LeftoverFailed, title, found.Folder));
            }
            return string.Format(Format.Culture, Strings.Apps_RemovedWithFolder, title, found.Folder);
        });
    }

    /// <summary>"App do computador…": picks an ELF, asks the name it gets on the stick and installs it.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task InstallLocalAsync()
    {
        if (Target is not { } t) return;
        var path = dialogs.PickFile(Strings.Apps_PickElfTitle, Strings.Apps_ElfFilter);
        if (path is null) return;
        var rename = RenameViewModel.ForApp(path);
        if (!dialogs.AskRename(rename) || !rename.CanAccept) return;
        var name = rename.FinalName;
        await WriteAsync(t, Strings.Progress_AppsInstallingLocal, false, (_, ct) => backend.InstallLocalAsync(t.Root, path, name, ct));
    }

    /// <summary>"Montar Kit do OPL no pendrive…": the folder to update the OPL of a memory card; asks first when one is already there.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task BuildKitAsync()
    {
        if (Target is not { } t) return;
        if (await Task.Run(() => backend.KitExists(t.Root)) && !dialogs.Confirm(Strings.Apps_KitReplace)) return;
        await WriteAsync(t, Strings.Progress_AppsWorking, true, async (progress, ct) =>
        {
            var text = await OfferingNewestAsync(newest => backend.BuildKitAsync(t.Root, progress, ct, newest));
            // wLaunchELF may not read exFAT, and the PS2 that gets the kit copies it with wLaunchELF.
            return t.FileSystem == TargetFileSystem.ExFat ? $"{text} {Strings.Apps_KitExFatNote}" : text;
        });
    }
}
