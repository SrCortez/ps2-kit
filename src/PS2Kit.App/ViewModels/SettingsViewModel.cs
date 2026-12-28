using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Progress;
using PS2Kit.App.Services;
using PS2Kit.Core;
using PS2Kit.Core.About;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Library;

namespace PS2Kit.App.ViewModels;

/// <summary>The Configurações screen: the folder where the game library lives (and organizing its file names) and the PS1 folder.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IClientBackend _backend;
    private readonly IDialogService _dialogs;
    private readonly IShellService _shell;
    private readonly ITaskbarProgress _taskbar;
    private readonly Func<Action, Task> _offScreen;

    /// <param name="offScreen">Runs the reading of the library folder off the screen thread; <see cref="Task.Run(Action)"/> when null (tests run it in place).</param>
    /// <param name="network">The card of the network library; null while that function is hidden (see <see cref="PendingFeatures.NetworkLibrary"/>).</param>
    /// <param name="canSwitchLanguage">Shows the choice of language; off while English is hidden (see <see cref="PendingFeatures.English"/>).</param>
    public SettingsViewModel(IClientBackend backend, IDialogService dialogs, IShellService? shell = null, ITaskbarProgress? taskbar = null,
        Func<Action, Task>? offScreen = null, NetworkChoice? network = null, Func<string, string, bool>? nests = null, bool canSwitchLanguage = false,
        bool superNintendo = false)
    {
        DownloadedCredits = Credits.Downloaded(superNintendo).Select(CreditRow.From).ToList();
        CanSwitchLanguage = canSwitchLanguage;
        _backend = backend;
        _dialogs = dialogs;
        _shell = shell ?? new ShellService();
        _taskbar = taskbar ?? NullTaskbarProgress.Instance;
        _offScreen = offScreen ?? Task.Run;
        var settings = backend.LoadSettings();
        LibraryFolder = settings.LibraryFolder;
        Ps1Folder = settings.Ps1Folder;
        _checkAppUpdates = settings.CheckAppUpdates;
        _newestApps = settings.NewestApps;
        _librarySubfolders = !settings.LibraryTopFolderOnly;
        _checkProgramUpdates = settings.CheckProgramUpdates;
        _verifyWrites = !settings.SkipWriteCheck;
        LoadNetwork(network, nests);
    }

    private bool _newestApps;

    /// <summary>
    /// The "Instalar a versão mais nova do OPL e do wLaunchELF" box: off (the default) installs the versions tested with this
    /// PS2 Kit; changing it saves at once, and the Apps tab reads it at each action.
    /// </summary>
    public bool NewestApps
    {
        get => _newestApps;
        set
        {
            if (_newestApps == value) return;
            _newestApps = value;
            _backend.SaveSettings(_backend.LoadSettings() with { NewestApps = value });
            OnPropertyChanged();
        }
    }

    private bool _verifyWrites;

    /// <summary>
    /// The "Conferir o que foi gravado no pendrive" box (ticked by default): unticked, nothing written is read back from the
    /// device. Changing it saves at once; the program applies it to the next recording.
    /// </summary>
    public bool VerifyWrites
    {
        get => _verifyWrites;
        set
        {
            if (_verifyWrites == value) return;
            _verifyWrites = value;
            _backend.SaveSettings(_backend.LoadSettings() with { SkipWriteCheck = !value });
            OnPropertyChanged();
        }
    }

    private bool _librarySubfolders;

    /// <summary>
    /// "Olhar também as subpastas" of the games folder (ticked by default): unticked, only the ISOs right in the folder are listed,
    /// organized and converted. Changing it saves at once and the list of games is read again. Waits while the folder is organized.
    /// </summary>
    public bool LibrarySubfolders
    {
        get => _librarySubfolders;
        set
        {
            if (_librarySubfolders == value || IsOrganizing || IsCheckingCopies) { OnPropertyChanged(); return; }
            _librarySubfolders = value;
            _backend.SaveSettings(_backend.LoadSettings() with { LibraryTopFolderOnly = !value });
            OnPropertyChanged();
            RefreshZso();
            LibraryChanged?.Invoke();
        }
    }

    private bool _checkProgramUpdates;

    /// <summary>The "Avisar quando houver versão nova do PS2 Kit" box; changing it saves at once.</summary>
    public bool CheckProgramUpdates
    {
        get => _checkProgramUpdates;
        set
        {
            if (_checkProgramUpdates == value) return;
            _checkProgramUpdates = value;
            _backend.SaveSettings(_backend.LoadSettings() with { CheckProgramUpdates = value });
            OnPropertyChanged();
        }
    }

    /// <summary>Opens one of the program's own pages in the browser.</summary>
    internal void OpenPage(string url) => _shell.OpenPage(url);

    private bool _checkAppUpdates;

    /// <summary>The "Procurar versões novas dos apps ao abrir a aba Apps" box; changing it saves at once.</summary>
    public bool CheckAppUpdates
    {
        get => _checkAppUpdates;
        set
        {
            if (_checkAppUpdates == value) return;
            _checkAppUpdates = value;
            _backend.SaveSettings(_backend.LoadSettings() with { CheckAppUpdates = value });
            OnPropertyChanged();
        }
    }

    /// <summary>The library folder, or null when none was chosen yet.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OrganizeLibraryCommand), nameof(UndoLibraryCommand), nameof(CheckCopiesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConvertZsoCommand), nameof(UndoZsoCommand), nameof(DeleteZsoLeftoversCommand))]
    public partial string? LibraryFolder { get; private set; }

    partial void OnLibraryFolderChanged(string? value)
    {
        RefreshUndoCount();
        RefreshZso();
    }

    /// <summary>True while the library names are being read, renamed or put back (the screens that use the library wait).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OrganizeLibraryCommand), nameof(UndoLibraryCommand), nameof(ChooseLibraryCommand), nameof(CheckCopiesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConvertZsoCommand), nameof(UndoZsoCommand), nameof(DeleteZsoLeftoversCommand))]
    public partial bool IsOrganizing { get; private set; }

    /// <summary>How many files "Desfazer a última organização" would put back.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoLibraryCommand))]
    public partial int UndoCount { get; private set; }

    /// <summary>What the last organize or undo had to say (a refusal or "já está no padrão"); null when there is nothing to say.</summary>
    [ObservableProperty] public partial string? OrganizeMessage { get; private set; }

    /// <summary>Raised after a new library folder was chosen and saved.</summary>
    public event Action? LibraryChanged;

    /// <summary>Raised after files of the library were renamed or put back (the same folder, other file names).</summary>
    public event Action? LibraryRenamed;

    /// <summary>Set by the window: true while the Atualizar pendrive screen holds a stick or runs a job (organizing is refused then).</summary>
    public Func<bool>? ClientBusy { get; set; }

    /// <summary>The PS1 folder, or null when none was chosen (it is optional).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCopiesCommand))]
    public partial string? Ps1Folder { get; private set; }

    /// <summary>Raised after the PS1 folder was chosen or cleared and saved.</summary>
    public event Action? Ps1Changed;

    [RelayCommand(CanExecute = nameof(CanChooseLibrary))]
    private void ChooseLibrary()
    {
        var folder = _dialogs.PickFolder(Strings.Settings_ChooseLibraryTitle);
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (NestsWithNetwork(folder))
        {
            OrganizeMessage = NestedText;
            return;
        }
        _backend.SaveSettings(_backend.LoadSettings() with { LibraryFolder = folder });
        LibraryFolder = folder;
        LibraryChanged?.Invoke();
    }

    private bool CanChooseLibrary() => !IsOrganizing && !IsCheckingCopies;

    private void RefreshUndoCount() =>
        UndoCount = string.IsNullOrWhiteSpace(LibraryFolder) ? 0 : _backend.LibraryUndoCount(LibraryFolder);

    private bool CanOrganize() => !IsOrganizing && !IsCheckingCopies && !string.IsNullOrWhiteSpace(LibraryFolder);

    private bool CanUndo() => CanOrganize() && UndoCount > 0;

    [RelayCommand(CanExecute = nameof(CanOrganize))]
    private async Task OrganizeLibraryAsync()
    {
        OrganizeMessage = null;
        if (LibraryFolder is not { } folder) return;
        if (_backend.PendingJob() is not null)
        {
            OrganizeMessage = Strings.Organize_PendingJob;
            return;
        }

        if (ClientBusy?.Invoke() == true)
        {
            OrganizeMessage = Strings.Organize_ClientBusy;
            return;
        }

        IsOrganizing = true;
        var changed = false;
        try
        {
            var plan = await _backend.PlanLibraryNamesAsync(folder, CancellationToken.None);
            if (plan.Renames.Count == 0)
            {
                if (plan.Skipped.Count == 0) OrganizeMessage = Strings.Organize_AllStandard;
                else _dialogs.ShowReport(Strings.Organize_Title, ReportLines.Capped(plan.Skipped.Select(s => $"{Path.GetFileName(s.Path)}: {s.Reason}").ToList()));
                return;
            }

            var window = new LibraryNamesViewModel(plan, replacesUndo: _backend.LibraryUndoCount(folder) > 0,
                replacesOtherUndo: _backend.LibraryHasOtherUndo(folder));
            if (!_dialogs.PickLibraryNames(window) || window.Chosen.Count == 0) return;

            var report = await _backend.RenameLibraryAsync(folder, window.Chosen, CancellationToken.None);
            var lines = new List<string>
            {
                report.Moved.Count switch
                {
                    0 => Strings.Organize_RenamedNone,
                    1 => Strings.Organize_RenamedOne,
                    var n => string.Format(Format.Culture, Strings.Organize_RenamedMany, n),
                },
            };
            if (report.Moved.Count > 0 && HasNetworkFolder) lines.Add(Strings.Net_OrganizeNote);
            if (report.Failures.Count > 0) _dialogs.ShowError(ReportLines.AsError(Strings.Names_SomeFailed, lines[0], report.Failures));
            else _dialogs.ShowReport(Strings.Organize_Title, lines);
            changed = report.Moved.Count > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            OrganizeMessage = FolderMessage(e);
        }
        finally
        {
            RefreshUndoCount();
            IsOrganizing = false;
        }
        // After the locks are off: the screens that read the library may reload it now.
        if (changed) LibraryRenamed?.Invoke();
    }

    /// <summary>The message of an I/O error from the Core (already in Portuguese); no access, or no message, gets a generic line.</summary>
    private static string FolderMessage(Exception e) =>
        ErrorReporter.Banner(e, Strings.Organize_FolderUnreadable);

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoLibraryAsync()
    {
        OrganizeMessage = null;
        if (LibraryFolder is not { } folder) return;
        if (_backend.PendingJob() is not null)
        {
            OrganizeMessage = Strings.Organize_PendingJob;
            return;
        }

        var ask = UndoCount == 1
            ? Strings.Organize_UndoAskOne
            : string.Format(Format.Culture, Strings.Organize_UndoAskMany, UndoCount);
        if (ClientBusy?.Invoke() == true)
        {
            OrganizeMessage = Strings.Organize_ClientBusy;
            return;
        }
        if (!_dialogs.Confirm(ask)) return;

        IsOrganizing = true;
        var changed = false;
        try
        {
            var report = await _backend.UndoLibraryRenamesAsync(folder, CancellationToken.None);
            var lines = new List<string>
            {
                report.Moved.Count switch
                {
                    0 => Strings.Organize_UndoneNone,
                    1 => Strings.Organize_UndoneOne,
                    var n => string.Format(Format.Culture, Strings.Organize_UndoneMany, n),
                },
            };
            if (report.Failures.Count > 0) _dialogs.ShowError(ReportLines.AsError(Strings.Names_SomeFailed, lines[0], report.Failures));
            else _dialogs.ShowReport(Strings.Organize_UndoTitle, lines);
            changed = report.Moved.Count > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            OrganizeMessage = FolderMessage(e);
        }
        finally
        {
            RefreshUndoCount();
            IsOrganizing = false;
        }
        // After the locks are off: the screens that read the library may reload it now.
        if (changed) LibraryRenamed?.Invoke();
    }

    // ---- Converter ZSO para ISO ----

    /// <summary>How many .zso files the library folder holds.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZsoCountText))]
    [NotifyCanExecuteChangedFor(nameof(ConvertZsoCommand))]
    public partial int ZsoCount { get; private set; }

    /// <summary>"2 jogos em ZSO no acervo." ("Não há jogos em ZSO no acervo." is also why the button is off); null without a library folder.</summary>
    public string? ZsoCountText => string.IsNullOrWhiteSpace(LibraryFolder) ? null : ZsoCount switch
    {
        0 => Strings.Zso_CountNone,
        1 => Strings.Zso_CountOne,
        var n => string.Format(Format.Culture, Strings.Zso_CountMany, n),
    };

    /// <summary>How many ISOs "Desfazer a última conversão" would send to the Recycle Bin.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoZsoCommand))]
    public partial int ZsoUndoCount { get; private set; }

    /// <summary>"Ficaram sobras de uma conversão interrompida."; null when there are none.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteZsoLeftoversCommand))]
    public partial string? ZsoLeftoversText { get; private set; }

    /// <summary>True while the ISOs are being written (the progress and its Cancelar show).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelZsoCommand))]
    public partial bool IsConvertingZso { get; private set; }

    /// <summary>"Convertendo 1 de 2: Nome".</summary>
    [ObservableProperty] public partial string? ZsoProgressTitle { get; private set; }

    /// <summary>What is being done to the current game ("Descomprimindo o jogo", the reading back).</summary>
    [ObservableProperty] public partial string? ZsoProgressDetail { get; private set; }

    /// <summary>0..100 of the whole round (each game is written and then checked).</summary>
    [ObservableProperty] public partial double ZsoProgressValue { get; private set; }

    /// <summary>"Falta cerca de 2 min", or null while the time is not known.</summary>
    [ObservableProperty] public partial string? ZsoProgressRemaining { get; private set; }

    private CancellationTokenSource? _zsoCts;
    private OperationProgress? _zsoOperation;

    /// <summary>
    /// Reads again what the folder holds now (.zso files, what can be undone, leftovers): files may have come or gone outside
    /// the program. Called when the Configurações page is shown; does nothing while an action runs (it refreshes at its end).
    /// </summary>
    public void Refresh()
    {
        if (IsOrganizing) return;
        RefreshUndoCount();
        RefreshZso();
    }

    private int _zsoVersion;
    private Task _zsoRefresh = Task.CompletedTask;

    /// <summary>The last reading of the library folder (tests wait for it).</summary>
    internal Task ZsoRefresh => _zsoRefresh;

    private void RefreshZso() => _zsoRefresh = RefreshZsoAsync();

    /// <summary>
    /// Reads the folder off the screen thread (it walks every subfolder of the library, which may be a slow disk) and shows
    /// the result back on it. A reading that ends after a newer one started is thrown away.
    /// </summary>
    private async Task RefreshZsoAsync()
    {
        var version = ++_zsoVersion;
        int count = 0, undo = 0;
        bool leftovers = false;
        if (LibraryFolder is { } folder && !string.IsNullOrWhiteSpace(folder))
        {
            try
            {
                await _offScreen(() =>
                {
                    count = _backend.LibraryZsoCount(folder);
                    undo = _backend.LibraryZsoUndoCount(folder);
                    leftovers = _backend.LibraryZsoLeftovers(folder).Count > 0;
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                count = 0;
                undo = 0;
                leftovers = false;
            }
        }
        if (version != _zsoVersion) return;
        ZsoCount = count;
        ZsoUndoCount = undo;
        ZsoLeftoversText = leftovers ? Strings.Zso_Leftovers : null;
        OnPropertyChanged(nameof(ZsoCountText));
        OnPropertyChanged(nameof(ZsoDisabledReason));
    }

    /// <summary>Waits for a fresh reading of the folder (at the end of an action, before its locks go off).</summary>
    private Task RefreshZsoNowAsync()
    {
        RefreshZso();
        return _zsoRefresh;
    }

    /// <summary>Why "Converter ZSO para ISO…" is off for having nothing to convert; empty otherwise (same condition as the count in <see cref="CanConvertZso"/>).</summary>
    public string ZsoDisabledReason => !string.IsNullOrWhiteSpace(LibraryFolder) && ZsoCount == 0 ? Strings.Zso_CountNone : "";

    private bool CanConvertZso() => CanOrganize() && ZsoCount > 0;

    private bool CanUndoZso() => CanOrganize() && ZsoUndoCount > 0;

    private bool CanDeleteZsoLeftovers() => CanOrganize() && ZsoLeftoversText is not null;

    /// <summary>The same locks as organizing: a pending job of the client screen, or that screen in the middle of a stick. Sets <see cref="OrganizeMessage"/>.</summary>
    private bool RefusedByClient()
    {
        if (_backend.PendingJob() is not null)
        {
            OrganizeMessage = Strings.Zso_PendingJob;
            return true;
        }
        if (ClientBusy?.Invoke() == true)
        {
            OrganizeMessage = Strings.Zso_ClientBusy;
            return true;
        }
        return false;
    }

    [RelayCommand(CanExecute = nameof(CanConvertZso))]
    private async Task ConvertZsoAsync()
    {
        OrganizeMessage = null;
        if (LibraryFolder is not { } folder) return;
        if (RefusedByClient()) return;

        IsOrganizing = true;
        var changed = false;
        try
        {
            var plan = await _backend.PlanLibraryZsosAsync(folder, CancellationToken.None);
            if (plan.Count == 0)
            {
                OrganizeMessage = Strings.Zso_CountNone;
                return;
            }

            var window = new LibraryZsoViewModel(plan, _backend.LibraryFreeBytes(folder), replacesUndo: _backend.LibraryZsoUndoCount(folder) > 0,
                replacesOtherUndo: _backend.LibraryZsoHasOtherUndo(folder));
            if (!_dialogs.PickLibraryZsos(window) || window.Chosen.Count == 0) return;

            var report = await ConvertWithProgressAsync(folder, window.Chosen);
            changed = report.Converted.Count > 0;
            if (_closingDuringZso) return;   // the window is closing: no summary, no question
            var lines = new List<string>
            {
                report.Converted.Count switch
                {
                    0 => Strings.Zso_ConvertedNone,
                    1 => Strings.Zso_ConvertedOne,
                    var n => string.Format(Format.Culture, Strings.Zso_ConvertedMany, n),
                },
            };
            if (report.Cancelled) lines.Add(Strings.Zso_Cancelled);
            if (report.Converted.Count > 0 && HasNetworkFolder) lines.Add(Strings.Net_ZsoNote);
            if (report.Failures.Count > 0) _dialogs.ShowError(ReportLines.AsError(Strings.Zso_SomeFailed, string.Join(" ", lines), report.Failures));
            else _dialogs.ShowReport(Strings.Zso_Title, lines);
            changed = report.Converted.Count > 0;

            if (changed && _dialogs.Confirm(HasNetworkFolder ? $"{Strings.Zso_AskRecycle}\n\n{Strings.Net_ZsoRecycleNote}" : Strings.Zso_AskRecycle))
            {
                var failures = _backend.RecycleLibraryZsos(folder, report.Converted);
                if (failures.Count > 0) _dialogs.ShowError(ReportLines.AsError(Strings.Zso_RecycleFailed, Strings.Zso_RecycleKept, failures));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            OrganizeMessage = FolderMessage(e);
        }
        finally
        {
            await RefreshZsoNowAsync();
            IsOrganizing = false;
        }
        // After the locks are off: the screens that read the library may reload it now (the index finds the new ISOs).
        if (changed) LibraryRenamed?.Invoke();
    }

    private async Task<ZsoConvertReport> ConvertWithProgressAsync(string folder, IReadOnlyList<LibraryZso> chosen)
    {
        using var cts = new CancellationTokenSource();
        _zsoCts = cts;
        var op = _zsoOperation = new OperationProgress(_taskbar);
        ZsoProgressTitle = null;
        ZsoProgressDetail = null;
        ZsoProgressValue = 0;
        ZsoProgressRemaining = null;
        IsConvertingZso = true;
        try
        {
            return await _backend.ConvertLibraryZsosAsync(folder, chosen, new UiProgress<ZsoConvertProgress>(p => ShowZsoProgress(op, p)), cts.Token);
        }
        finally
        {
            IsConvertingZso = false;
            _zsoCts = null;
            _zsoOperation = null;
            op.Finish();
        }
    }

    private void ShowZsoProgress(OperationProgress op, ZsoConvertProgress p)
    {
        if (!ReferenceEquals(op, _zsoOperation)) return;   // a late report of a finished round
        var (done, total) = ZsoBar(p);
        op.Report(done, total);
        ZsoProgressTitle = string.Format(Format.Culture, Strings.Zso_ProgressTitle, p.Index, p.Total, p.Name);
        ZsoProgressDetail = p.Copy.Stage;
        ZsoProgressRemaining = op.RemainingText;
        ZsoProgressValue = total > 0 ? Math.Clamp(100.0 * done / total, 0, 100) : 0;
    }

    /// <summary>
    /// The bytes the bar, the remaining time and the taskbar follow: the whole round, which never goes back between
    /// stages and games; the current stage only when the round is not known.
    /// </summary>
    internal static (long Done, long Total) ZsoBar(ZsoConvertProgress p) =>
        p.RoundTotal > 0 ? (p.RoundDone, p.RoundTotal) : (p.Copy.BytesDone, p.Copy.BytesTotal);

    [RelayCommand(CanExecute = nameof(IsConvertingZso))]
    private void CancelZso() => _zsoCts?.Cancel();

    private bool _closingDuringZso;

    /// <summary>
    /// Cancels the conversion of the library and waits until it has really stopped (the partial .iso removed, the folder read
    /// again). Used when the window closes in the middle of it.
    /// </summary>
    public async Task CancelZsoAndWaitAsync()
    {
        if (!IsConvertingZso) return;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IsOrganizing) && !IsOrganizing) stopped.TrySetResult();
        }
        PropertyChanged += OnChanged;
        try
        {
            _closingDuringZso = true;
            _zsoCts?.Cancel();
            if (IsOrganizing) await stopped.Task;
        }
        finally
        {
            PropertyChanged -= OnChanged;
            _closingDuringZso = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndoZso))]
    private async Task UndoZsoAsync()
    {
        OrganizeMessage = null;
        if (LibraryFolder is not { } folder) return;
        if (RefusedByClient()) return;

        var ask = ZsoUndoCount == 1
            ? Strings.Zso_UndoAskOne
            : string.Format(Format.Culture, Strings.Zso_UndoAskMany, ZsoUndoCount);
        if (!_dialogs.Confirm(ask)) return;

        IsOrganizing = true;
        var changed = false;
        try
        {
            var report = await _backend.UndoLibraryZsosAsync(folder, CancellationToken.None);
            var line = report.Removed switch
            {
                0 => Strings.Zso_UndoneNone,
                1 => Strings.Zso_UndoneOne,
                var n => string.Format(Format.Culture, Strings.Zso_UndoneMany, n),
            };
            if (report.Failures.Count > 0) _dialogs.ShowError(ReportLines.AsError(Strings.Zso_UndoSomeFailed, line, report.Failures));
            else _dialogs.ShowReport(Strings.Zso_UndoTitle, [line]);
            changed = report.Removed > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            OrganizeMessage = FolderMessage(e);
        }
        finally
        {
            await RefreshZsoNowAsync();
            IsOrganizing = false;
        }
        if (changed) LibraryRenamed?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(CanDeleteZsoLeftovers))]
    private async Task DeleteZsoLeftoversAsync()
    {
        OrganizeMessage = null;
        if (LibraryFolder is not { } folder) return;
        if (RefusedByClient()) return;

        // The same locks as the other library actions: it reads and rewrites the record that a conversion also writes.
        IsOrganizing = true;
        try
        {
            await _offScreen(() => _backend.DeleteLibraryZsoLeftovers(folder));
        }
        finally
        {
            await RefreshZsoNowAsync();
            IsOrganizing = false;
        }
        OrganizeMessage = ZsoLeftoversText is null ? Strings.Zso_LeftoversDeleted : Strings.Zso_LeftoversKept;
    }

    [RelayCommand]
    private void ChoosePs1()
    {
        var folder = _dialogs.PickFolder(Strings.Settings_ChoosePs1Title);
        if (string.IsNullOrWhiteSpace(folder)) return;
        Ps1Message = NestsWithNetwork(folder) ? NestedText : null;
        if (Ps1Message is null) SavePs1(folder);
    }

    [RelayCommand]
    private void ClearPs1()
    {
        if (Ps1Folder is null) return;
        SavePs1(null);
    }

    private void SavePs1(string? folder)
    {
        _backend.SaveSettings(_backend.LoadSettings() with { Ps1Folder = folder });
        Ps1Folder = folder;
        Ps1Changed?.Invoke();
    }

    /// <summary>The program name, shown above the version.</summary>
    public string ProgramName => Strings.App_Title;

    /// <summary>"Versão 0.9.0".</summary>
    public string VersionText => string.Format(Format.Culture, Strings.About_Version, AppInfo.Version);

    /// <summary>The sources the program downloads when needed, for the credits window.</summary>
    public IReadOnlyList<CreditRow> DownloadedCredits { get; }

    /// <summary>The libraries that travel inside the program, for the credits window.</summary>
    public IReadOnlyList<CreditRow> BundledCredits { get; } = Credits.Bundled().Select(CreditRow.From).ToList();

    [RelayCommand]
    private void ShowCredits() => _dialogs.ShowCredits(DownloadedCredits, BundledCredits);

    [RelayCommand]
    private void ShowLicenses() => _dialogs.ShowLicenses(AppInfo.LicensesText());

    [RelayCommand]
    private void OpenDataFolder() => _shell.OpenFolder(AppPaths.DataDir);

    [RelayCommand]
    private void OpenLogFolder() => _shell.OpenFolder(AppPaths.LogDir);

    /// <summary>"Código-fonte e avisos de erro: github.com/…", written out so it can be read and typed elsewhere too.</summary>
    public string ProjectPageText { get; } = string.Format(Format.Culture, Strings.About_ProjectPage, ProductInfo.Shown(ProductInfo.SourceUrl));

    [RelayCommand]
    private void OpenProjectPage() => _shell.OpenPage(ProductInfo.SourceUrl);

    [RelayCommand]
    private void OpenIssuesPage() => _shell.OpenPage(ProductInfo.IssuesUrl);

    /// <summary>The choice of language in the About section.</summary>
    public bool CanSwitchLanguage { get; }

    /// <summary>The languages of the choice, each by its own name.</summary>
    public IReadOnlyList<LanguageChoice> Languages { get; } = Language.All.Select(l => new LanguageChoice(l, Language.NameOf(l))).ToList();

    /// <summary>What the choice answered: close and open again, or why it could not be saved.</summary>
    [ObservableProperty]
    public partial string? LanguageNote { get; private set; }

    private LanguageChoice? _selectedLanguage;

    /// <summary>
    /// The language chosen: starts at the one on screen. Choosing saves it; it takes effect the next time the program opens, so
    /// nothing on screen changes now, and the note is written in the language chosen.
    /// </summary>
    public LanguageChoice SelectedLanguage
    {
        get => _selectedLanguage ??= Languages.First(l => l.Code == Language.Current);
        set
        {
            if (value is null || value == SelectedLanguage) return;
            try
            {
                _backend.SaveSettings(_backend.LoadSettings() with { Language = value.Code });
                _selectedLanguage = value;
                LanguageNote = value.Code == Language.Current ? Strings.About_LanguageKept : SavedNote(value.Code);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LanguageNote = Strings.About_SwitchFailed;
            }
            OnPropertyChanged();
        }
    }

    private static string SavedNote(string language) => language switch
    {
        Language.English => Strings.About_LanguageSavedEn,
        Language.Spanish => Strings.About_LanguageSavedEs,
        _ => Strings.About_LanguageSavedPt,
    };
}

/// <summary>One language of the choice in the settings: its code ("pt", "en", "es") and its name in that language.</summary>
public sealed record LanguageChoice(string Code, string Name)
{
    /// <summary>What a screen reader says for the item: the name alone, not the record.</summary>
    public override string ToString() => Name;
}

/// <summary>One credit line as the screen shows it: what it is, then "who · where · license".</summary>
public sealed record CreditRow(string What, string Detail)
{
    public static CreditRow From(CreditLine line) =>
        new(line.What, string.Join(Strings.About_CreditSeparator,
            new[] { line.Owner, line.Address, line.License }.Where(part => !string.IsNullOrWhiteSpace(part))));
}
