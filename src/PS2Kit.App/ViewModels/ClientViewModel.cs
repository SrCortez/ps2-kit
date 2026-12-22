using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Progress;
using PS2Kit.App.Services;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.ViewModels;

/// <summary>The steps of the "Atualizar pendrive" wizard, in order ("Escolher" holds the mode, what stays and the library).</summary>
public enum ClientStep { Read, Fix, Choose, Review, Running, Result }

/// <summary>Which games the library list of step 3 shows: all, only PS2 or only PS1.</summary>
public enum LibraryFilter { All, Ps2, Ps1 }

/// <summary>
/// "Atualizar pendrive" screen: read, fix, choose (mode, what stays, library), review and run, plus a half-done job and
/// the backup cleanup. Nothing is written to the stick before "Começar": what the technician picks (names, art, strays,
/// kept games) is only remembered and handed over by <see cref="BuildChoices"/>. The job runs off the screen thread;
/// only its progress and the formatting (which asks Windows for permission, as on the Formatar screen) come back to it.
/// </summary>
public sealed partial class ClientViewModel : ObservableObject
{
    private readonly IClientBackend _backend;
    private readonly IArtService _art;
    private readonly IDialogService _dialogs;
    private readonly Dictionary<string, ArtSelection> _manualArt = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _reading;
    private int _readVersion;
    private IReadOnlyList<LibraryGame>? _library;
    private string? _loadedFolder;
    private int _libraryVersion;
    private IReadOnlyList<Ps1Game>? _ps1Library;
    private string? _loadedPs1Folder;
    private int _ps1Version;
    private readonly Dictionary<string, LibraryRow> _rows = new(StringComparer.OrdinalIgnoreCase);
    private ProfileId _profile = ProfileId.Ps2ExFat;
    private ITitleLookup? _titleDb;
    private BackupDrive? _selectedBackup;
    private CancellationTokenSource? _job;
    private int _jobRun;
    private JobState? _pending;
    private string? _resultBackupFolder;

    private readonly ITaskbarProgress _taskbar;

    public ClientViewModel(IClientBackend backend, IArtService art, IDialogService dialogs, ITaskbarProgress? taskbar = null)
    {
        _taskbar = taskbar ?? NullTaskbarProgress.Instance;
        _backend = backend;
        _art = art;
        _dialogs = dialogs;
        WatchReasons();
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(BackCommand))]
    public partial ClientStep Step { get; private set; }

    /// <summary>The drive being worked on; null when none is chosen.</summary>
    [ObservableProperty]
    public partial DriveTarget? Target { get; private set; }

    /// <summary>What step 1 read; null while reading, after a failure or with no drive.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial StickReading? Reading { get; private set; }

    [ObservableProperty] public partial string? Summary { get; private set; }

    /// <summary>pt-BR text of why the stick could not be read (says what to do).</summary>
    [ObservableProperty] public partial string? ReadError { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(BackCommand))]
    public partial bool IsBusy { get; private set; }

    partial void OnIsBusyChanged(bool value) => RefreshRun();

    partial void OnStepChanged(ClientStep value)
    {
        RefreshRun();
        OnPropertyChanged(nameof(StepItems));
        OnPropertyChanged(nameof(StepText));
        OnPropertyChanged(nameof(ShowNavigation));
        OnPropertyChanged(nameof(HoldsStick));
        if (value != ClientStep.Choose) LibraryExpanded = false;
    }

    /// <summary>
    /// The job is tied to the stick read in step 1 from step 2 on: the drive box is locked (in Jogos too) until "Novo
    /// trabalho" or the first step.
    /// </summary>
    public bool HoldsStick => Step is ClientStep.Fix or ClientStep.Choose or ClientStep.Review or ClientStep.Running;

    /// <summary>The drive box shown on top of the screen; set by <see cref="MainViewModel"/>.</summary>
    public DriveViewModel? DriveBar { get; set; }

    private const int StepCount = 4;

    /// <summary>The number of the step on the screen (running and the result are part of step 4).</summary>
    private int StepNumber => Step switch
    {
        ClientStep.Read => 1,
        ClientStep.Fix => 2,
        ClientStep.Choose => 3,
        _ => 4,
    };

    /// <summary>"Passo 3 de 4".</summary>
    public string StepText => string.Format(Format.Culture, Strings.Client_StepOf, StepNumber, StepCount);

    /// <summary>The four steps of the header, the current one marked (running and the result are part of step 4).</summary>
    public IReadOnlyList<StepItem> StepItems
    {
        get
        {
            var current = StepNumber;
            string[] titles = [Strings.Client_StepRead, Strings.Client_StepFix, Strings.Client_StepChoose, Strings.Client_StepReview];
            return titles.Select((title, i) => new StepItem(i + 1, title, i + 1 == current,
                i == 1 && NothingToFix ? Strings.Client_StepNothingToFix : null)).ToList();
        }
    }

    /// <summary>The stick was read and step 2 has nothing to show, so "Continuar" skips it.</summary>
    private bool NothingToFix => Reading is not null && FixCount == 0;

    /// <summary>Said in step 1 when step 2 will be skipped, so the jump does not look like a fault.</summary>
    public string? NothingToFixText => NothingToFix ? Strings.Client_NothingToFix : null;

    /// <summary>Back/Continue/Começar are on the screen: one of the four steps, and no half-done job in the way.</summary>
    public bool ShowNavigation => PendingText is null && Step is ClientStep.Read or ClientStep.Fix or ClientStep.Choose or ClientStep.Review;

    // ---- step 2: fix ----

    public ObservableCollection<FixRow> NameFixes { get; } = [];
    public ObservableCollection<ArtRow> ArtRows { get; } = [];
    public ObservableCollection<DuplicateRow> DuplicateRows { get; } = [];
    public ObservableCollection<StrayRow> StrayRows { get; } = [];

    /// <summary>"Encontrei N coisas para arrumar".</summary>
    public int FixCount => Reading?.Exam.Count ?? 0;

    /// <summary>"Encontrei 1 coisa para arrumar:" / "Encontrei 3 coisas para arrumar:".</summary>
    public string FixFoundText => FixFound(FixCount);

    internal static string FixFound(int count) =>
        count == 1 ? Strings.Client_FixFoundOne : string.Format(Format.Culture, Strings.Client_FixFound, count);

    /// <summary>Whether the missing art of the games that stay is filled from the catalog when the job runs.</summary>
    [ObservableProperty] public partial bool FillArt { get; set; }

    // ---- step 3: choose (mode and what stays) ----

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    [NotifyPropertyChangedFor(nameof(FragmentationWarning), nameof(ShowProfile))]
    public partial ClientMode? Mode { get; set; }

    /// <summary>"Formatar como" is offered beside the mode, only in "Manter alguns" (it changes the room and the names).</summary>
    public bool ShowProfile => Mode == ClientMode.KeepSome;

    /// <summary>"No pendrive (7 jogos)": the title of the left column.</summary>
    public string OnStickTitle => string.Format(Format.Culture, Strings.Client_ChooseOnStick, Format.Games(Keep.Count));

    /// <summary>
    /// The disk of the stick when the Formatar screen would offer it (needed by "Manter alguns"), found again on entering
    /// step 4 and when a half-done job waits for a formatting. The letter typed confirms this very disk, and the format
    /// step is built from it.
    /// </summary>
    public DiskChoice? StickDisk { get; private set; }

    /// <summary>pt-BR reason there is no <see cref="StickDisk"/> (says what to do); null when there is one.</summary>
    [ObservableProperty] public partial string? StickDiskProblem { get; private set; }

    /// <summary>pt-BR reason "Manter alguns" cannot be used with this stick; null when it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeepSomeAvailable))]
    public partial string? KeepSomeUnavailableReason { get; private set; }

    public bool KeepSomeAvailable => Reading is not null && KeepSomeUnavailableReason is null;

    public ObservableCollection<KeepRow> Keep { get; } = [];
    public ObservableCollection<FolderRow> Folders { get; } = [];

    /// <summary>"3 jogos (1,2 GB)" for what is marked in the list of games to keep.</summary>
    public string KeptTotalText
    {
        get
        {
            var kept = Keep.Where(k => k.Checked).ToList();
            if (kept.Count == 0) return Strings.Client_KeptNone;
            var size = Format.Size(kept.Sum(k => k.SizeBytes));
            return kept.Count == 1
                ? string.Format(Format.Culture, Strings.Client_KeptOne, size)
                : string.Format(Format.Culture, Strings.Client_KeptMany, kept.Count, size);
        }
    }

    /// <summary>Warns, in "Somente adicionar", about games recorded in pieces and suggests "Manter alguns".</summary>
    public string? FragmentationWarning =>
        Reading is { } r && Mode is { } m ? ClientPlanner.FragmentationWarning(r, m) : null;

    // ---- step 3: choose (library) ----

    /// <summary>The games of the library that match <see cref="Query"/>, ordered by name.</summary>
    public ObservableCollection<LibraryRow> Results { get; } = [];

    /// <summary>Every game marked so far, whatever the search (in the order they were marked).</summary>
    public ObservableCollection<LibraryRow> Chosen { get; } = [];

    [ObservableProperty] public partial string Query { get; set; } = "";

    /// <summary>
    /// The library takes the whole width and the mode leaves the top, so that more games fit; the search, the marked
    /// games and the space bar stay. Only on the choose step: going to another step brings the screen back.
    /// </summary>
    [ObservableProperty] public partial bool LibraryExpanded { get; set; }

    /// <summary>"Ampliar lista" or "Voltar ao normal".</summary>
    public string LibraryExpandText => LibraryExpanded ? Strings.Client_LibraryShrink : Strings.Client_LibraryExpand;

    partial void OnLibraryExpandedChanged(bool value) => OnPropertyChanged(nameof(LibraryExpandText));

    [RelayCommand]
    private void ToggleLibrary() => LibraryExpanded = !LibraryExpanded;

    /// <summary>Tells how many marked games were unmarked because they already stay on the stick (null when none).</summary>
    [ObservableProperty] public partial string? ModeNotice { get; private set; }

    /// <summary>"Pendrive: PS2, livres 41,2 GB".</summary>
    [ObservableProperty] public partial string HeaderText { get; private set; } = "";

    /// <summary>"Marcados: 3 jogos · 15,0 GB".</summary>
    [ObservableProperty] public partial string ChosenText { get; private set; } = "";

    /// <summary>"Sobram: 26,2 GB", or how much goes over and what to do.</summary>
    [ObservableProperty] public partial string RemainingText { get; private set; } = "";

    /// <summary>"Entra 1 jogo (4,3 GB) · sai nenhum · ficam 6 jogos", by the mode and the marks of now.</summary>
    [ObservableProperty] public partial string ChooseSummaryText { get; private set; } = "";

    /// <summary>How full the stick will be, 0 to 100 (the space bar).</summary>
    [ObservableProperty] public partial double SpacePercent { get; private set; }

    /// <summary>"Usados 17,1 GB de 28,6 GB · sobram 11,5 GB", or how much goes over and what to do.</summary>
    [ObservableProperty] public partial string SpaceText { get; private set; } = "";

    /// <summary>Everything marked fits (the bar turns red when not).</summary>
    [ObservableProperty] public partial bool SpaceFits { get; private set; } = true;

    /// <summary>What blocks the plan as it is now (names that clash, games that cannot go...), each saying what to do.</summary>
    [ObservableProperty] public partial IReadOnlyList<string> ChooseProblems { get; private set; } = [];

    /// <summary>Marked games whose name is taken on the stick, with the name to write them with (suggested, then edited).</summary>
    public ObservableCollection<EnteringNameRow> NameClashes { get; } = [];

    /// <summary>Something to do, everything marked fits and the plan has no problem.</summary>
    [ObservableProperty] public partial bool CanContinue { get; private set; }

    /// <summary>Why there is no list (no folder, folder missing...), with what to do; null when the list is there.</summary>
    [ObservableProperty] public partial string? LibraryMessage { get; private set; }

    /// <summary>"Lendo o acervo… 3 de 10" while the library is being read; null otherwise.</summary>
    [ObservableProperty] public partial string? LoadingText { get; private set; }

    /// <summary>Which platform the list shows. Offered only when the PS1 folder is set.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterPs2), nameof(IsFilterPs1))]
    public partial LibraryFilter Filter { get; set; }

    partial void OnFilterChanged(LibraryFilter value) => RefreshResults();

    /// <summary>The filter "Todos / PS2 / PS1" is on the screen: the PS1 folder is set in the settings.</summary>
    [ObservableProperty] public partial bool ShowFilter { get; private set; }

    /// <summary>Two-way for the radio button "Todos".</summary>
    public bool IsFilterAll
    {
        get => Filter == LibraryFilter.All;
        set { if (value) Filter = LibraryFilter.All; }
    }

    /// <summary>Two-way for the radio button "PS2".</summary>
    public bool IsFilterPs2
    {
        get => Filter == LibraryFilter.Ps2;
        set { if (value) Filter = LibraryFilter.Ps2; }
    }

    /// <summary>Two-way for the radio button "PS1".</summary>
    public bool IsFilterPs1
    {
        get => Filter == LibraryFilter.Ps1;
        set { if (value) Filter = LibraryFilter.Ps1; }
    }

    /// <summary>Opens the Configurações screen (set by the main screen).</summary>
    public Action? OpenSettings { get; set; }

    partial void OnQueryChanged(string value) => RefreshResults();

    [RelayCommand]
    private void GoToSettings() => OpenSettings?.Invoke();

    // ---- commands ----

    [RelayCommand]
    private void FixAll()
    {
        foreach (var row in NameFixes) row.Accept = true;
        FillArt = true;
    }

    /// <summary>"Seguir sem arrumar": every choice of step 2 is undone (names, art, copies, strays to delete), then step 3 as with Continuar.</summary>
    [RelayCommand]
    private Task SkipFixAsync()
    {
        foreach (var row in NameFixes) row.Accept = false;
        FillArt = false;
        _manualArt.Clear();
        foreach (var row in ArtRows) row.Selection = null;
        foreach (var row in DuplicateRows) row.ChosenKey = null;
        foreach (var row in StrayRows) row.Delete = false;
        return Step == ClientStep.Fix && NextCommand.CanExecute(null) ? NextAsync() : Task.CompletedTask;
    }

    [RelayCommand]
    private void MarkAll()
    {
        foreach (var row in Keep) row.Checked = true;
    }

    [RelayCommand]
    private void UnmarkAll()
    {
        foreach (var row in Keep) row.Checked = false;
    }

    [RelayCommand]
    private void OpenArt(ArtRow? row)
    {
        if (row?.Gap.Game.Code is not { } code) return;
        var picker = ArtPickerViewModel.ForPending(_art, _dialogs, code, row.Title, row.Selection, selection =>
        {
            row.Selection = selection;
            SetManualArt(row.Key, selection);
        });
        _dialogs.ShowArtPicker(picker);
    }

    private bool CanNext() => !IsBusy && Step switch
    {
        ClientStep.Read => Reading is not null,
        ClientStep.Fix => true,
        ClientStep.Choose => Mode is not null && CanContinue,
        _ => false,
    };

    [RelayCommand(CanExecute = nameof(CanNext))]
    private async Task NextAsync()
    {
        switch (Step)
        {
            case ClientStep.Read when FixCount > 0:
                Step = ClientStep.Fix;
                break;
            case ClientStep.Read:
            case ClientStep.Fix:
                Step = ClientStep.Choose;
                await EnterLibraryAsync();
                break;
            case ClientStep.Choose:
                if (Mode is not null && CanContinue) await EnterReviewAsync();
                break;
        }
    }

    private bool CanBack() => !IsBusy && Step is ClientStep.Fix or ClientStep.Choose or ClientStep.Review;

    /// <summary>Goes one step back. The choices stay as they are.</summary>
    [RelayCommand(CanExecute = nameof(CanBack))]
    private void Back()
    {
        Step = Step switch
        {
            ClientStep.Fix => ClientStep.Read,
            ClientStep.Choose => FixCount > 0 ? ClientStep.Fix : ClientStep.Read,
            ClientStep.Review => ClientStep.Choose,
            var other => other,
        };
    }

    private bool CanNewJob() => Step == ClientStep.Result && !IsRunning && !IsBusy;

    /// <summary>
    /// From the result: starts over on the same stick. The screen is cleared and the drive chosen on top is read again
    /// (a same-letter refresh keeps the result on purpose, so this is the way back).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanNewJob))]
    private async Task NewJobAsync()
    {
        if (!CanNewJob()) return;
        await ReadStickAsync(Target);
    }

    /// <summary>Two-way for the radio button "Somente adicionar".</summary>
    public bool IsAddOnly
    {
        get => Mode == ClientMode.AddOnly;
        set { if (value) Mode = ClientMode.AddOnly; }
    }

    /// <summary>Two-way for the radio button "Manter alguns".</summary>
    public bool IsKeepSome
    {
        get => Mode == ClientMode.KeepSome;
        set { if (value) Mode = ClientMode.KeepSome; }
    }

    partial void OnModeChanged(ClientMode? value)
    {
        OnPropertyChanged(nameof(IsAddOnly));
        OnPropertyChanged(nameof(IsKeepSome));
        if (value == ClientMode.KeepSome && !KeepSomeAvailable) Mode = null;
        ModeNotice = UnmarkedText(RefreshOnStick());
        RefreshLibraryState();
        RefreshRun();
    }

    // ---- reading ----

    /// <summary>Chooses the stick (or none): goes back to step 1 and reads it again, off the screen thread.</summary>
    public async Task SetDriveAsync(DriveTarget? target)
    {
        // The job works on the stick: nothing on this screen changes under it (the drive chooser is locked too).
        if (IsRunning) return;
        if (Step == ClientStep.Result && _pending is null && target is not null && Target is not null
            && string.Equals(target.Root, Target.Root, StringComparison.OrdinalIgnoreCase))
        {
            // The list on top was refreshed after a job: keep its result. Only here: anywhere else the same letter may
            // already be another stick, so the screen starts over and reads it again.
            Target = target;
            return;
        }
        await ReadStickAsync(target);
    }

    private bool _stickWritten;

    /// <summary>Another tab wrote on the stick: the reading of step 1 is old (see <see cref="ShownAsync"/>).</summary>
    public void StickWritten() => _stickWritten = true;

    /// <summary>
    /// The tab is on screen: on step 1, after another tab wrote on the stick, the stick is read again. Never on the
    /// other steps (their choices would be lost; the other tabs cannot write then) nor while something else runs.
    /// </summary>
    public async Task ShownAsync()
    {
        if (!_stickWritten || Step != ClientStep.Read || IsBusy || IsRunning || IsLocked || _pending is not null || Target is not { } target) return;
        await ReadStickAsync(target);
    }

    /// <summary>Starts over on the stick: the screen is cleared and the stick (or none) is read again.</summary>
    private async Task ReadStickAsync(DriveTarget? target)
    {
        _stickWritten = false;
        _reading?.Cancel();
        var version = ++_readVersion;
        Reset();
        Target = target;
        RefreshRun();
        if (target is null)
        {
            if (_pending is not null) StickDiskProblem = Strings.Client_ChooseStickOnTop;
            return;
        }
        if (_pending is not null)
        {
            // A half-done job hides the steps: the stick is not read, only its disk is found for "Formatar de novo".
            await FindDiskForPendingAsync(target, version);
            return;
        }

        var cts = _reading = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            var reading = await _backend.ReadAsync(target.Root, cts.Token);
            var disk = await _backend.FindStickDiskAsync(target.Root);
            ITitleLookup? titleDb = null;
            try
            {
                titleDb = await _backend.TitlesAsync(cts.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // No title base (no network): the titles fall back to the code. The read waits for the titles, so this only means they are missing.
            }
            if (version != _readVersion) return;
            _titleDb = titleDb;
            Load(target, reading, disk);
        }
        catch (OperationCanceledException)
        {
            // Another drive was chosen meanwhile: that call owns the screen now.
        }
        catch (Exception e)
        {
            // The text says what to do; the exception itself goes to the record, never to the screen.
            if (version != _readVersion) return;
            ReadError = ErrorReporter.BannerOrWindow(_dialogs, e, Strings.Client_ReadFailed);
        }
        finally
        {
            if (version == _readVersion) IsBusy = false;
        }
    }

    private void Reset()
    {
        Step = ClientStep.Read;
        Reading = null;
        Summary = null;
        ReadError = null;
        Mode = null;
        ModeNotice = null;
        _titleDb = null;
        _profile = ProfileId.Ps2ExFat;
        foreach (var row in _rows.Values.ToList())
        {
            row.IsChosen = false;
            row.AlreadyOnStick = false;
        }
        Chosen.Clear();
        ClearNameClashes();
        Query = "";
        FillArt = false;
        StickDisk = null;
        KeepSomeUnavailableReason = null;
        _manualArt.Clear();
        NameFixes.Clear();
        ArtRows.Clear();
        DuplicateRows.Clear();
        StrayRows.Clear();
        Keep.Clear();
        Folders.Clear();
        StickDiskProblem = null;
        Plan = null;
        ReviewBlocks = [];
        BackupDrives.Clear();
        _selectedBackup = null;
        OnPropertyChanged(nameof(SelectedBackup));
        BackupProblem = null;
        Typed = "";
        KnowsAll = false;
        ResultLines = [];
        Failures = [];
        Ps1HelpLines = [];
        JobMessage = null;
        JobError = null;
        _resultBackupFolder = null;
        IsBusy = false;
        OnPropertyChanged(nameof(FixCount));
        OnPropertyChanged(nameof(FixFoundText));
        OnPropertyChanged(nameof(NothingToFixText));
        OnPropertyChanged(nameof(StepItems));
        OnPropertyChanged(nameof(KeptTotalText));
        OnPropertyChanged(nameof(OnStickTitle));
        OnPropertyChanged(nameof(StickDisk));
        OnPropertyChanged(nameof(SelectedProfile));
        RefreshLibraryState();
    }

    private void Load(DriveTarget target, StickReading reading, PS2Kit.App.Services.StickDisk diskResult)
    {
        foreach (var fix in reading.Exam.Names) NameFixes.Add(new FixRow(fix, PS2Kit.Core.Games.GameNaming.Default));
        foreach (var gap in reading.Exam.Art) ArtRows.Add(new ArtRow(gap));
        foreach (var group in reading.Exam.Duplicates) DuplicateRows.Add(new DuplicateRow(group));
        foreach (var stray in reading.Exam.Strays) StrayRows.Add(new StrayRow(stray));

        // "Manter alguns": every game starts marked (decision 8), OPL folders too, strays unmarked. A game without a
        // code starts unmarked: it cannot go to the backup.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in reading.Games)
        {
            var key = StickExam.KeyOf(game);
            if (!seen.Add(key)) continue;   // two ul copies of one code are one game
            var row = new KeepRow(key, game, game.Code is not null);
            row.PropertyChanged += OnKeepRowChanged;
            Keep.Add(row);
        }
        foreach (var folder in reading.Exam.OplFolders)
        {
            var row = new FolderRow(folder, true);
            row.PropertyChanged += OnChoiceRowChanged;
            Folders.Add(row);
        }
        foreach (var stray in StrayRows) stray.PropertyChanged += OnChoiceRowChanged;

        StickDisk = diskResult.Disk;
        StickDiskProblem = diskResult.Disk is null ? diskResult.WhyNot ?? Strings.Client_StickDiskNotFound : null;
        _profile = ClientPlanner.DefaultProfile(reading.Stick.FileSystem);
        OnPropertyChanged(nameof(SelectedProfile));
        KeepSomeUnavailableReason = diskResult.Disk is null
            ? diskResult.WhyNot ?? Strings.Client_StickDiskNotFound
            : reading.Stick.Serial is null ? Strings.Client_NoSerial : null;

        Reading = reading;
        Summary = string.Format(Format.Culture, Strings.Client_Summary,
            target.Root.TrimEnd('\\', '/'), Format.Games(seen.Count), Format.Size(reading.UsedBytes));
        OnPropertyChanged(nameof(FixCount));
        OnPropertyChanged(nameof(FixFoundText));
        OnPropertyChanged(nameof(NothingToFixText));
        OnPropertyChanged(nameof(StepItems));
        OnPropertyChanged(nameof(KeepSomeAvailable));
        OnPropertyChanged(nameof(StickDisk));
        OnPropertyChanged(nameof(KeptTotalText));
        OnPropertyChanged(nameof(OnStickTitle));
        OnPropertyChanged(nameof(FragmentationWarning));
        RefreshLibraryState();
    }

    private void OnKeepRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(KeepRow.Checked)) return;
        OnPropertyChanged(nameof(KeptTotalText));
        // Unmarking a kept game frees its row in the library; marking it again blocks the row (and unmarks it).
        if (UnmarkedText(RefreshOnStick()) is { } notice) ModeNotice = notice;
        RefreshLibraryState();
    }

    /// <summary>A folder or a loose file kept or not, or a loose file to delete: the room and the summary change.</summary>
    private void OnChoiceRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(FolderRow.Checked) or nameof(StrayRow.Keep) or nameof(StrayRow.Delete))) return;
        // Keeping the POPS folder or not decides whether the PS1 games on the stick stay.
        if (sender is FolderRow && UnmarkedText(RefreshOnStick()) is { } notice) ModeNotice = notice;
        RefreshLibraryState();
    }

    // ---- library ----

    /// <summary>
    /// Entering step 3: each library (PS2 and PS1) is read the first time and again only when its folder in the settings
    /// is not the one last read. The marks of a library stay while its folder stays.
    /// </summary>
    private async Task EnterLibraryAsync()
    {
        LibraryMessage = null;
        var settings = _backend.LoadSettings();
        var ps1Folder = string.IsNullOrWhiteSpace(settings.Ps1Folder) ? null : settings.Ps1Folder;
        if (!await LoadPs2LibraryAsync(settings.LibraryFolder, ps1Folder is not null)) return;
        if (!await LoadPs1LibraryAsync(ps1Folder)) return;
        ShowFilter = ps1Folder is not null;
        if (!ShowFilter) Filter = LibraryFilter.All;
        RefreshResults();
        RefreshLibraryState();
    }

    /// <summary>Reads the PS2 library when needed. False when a newer read took over (the screen is that read's now).</summary>
    /// <param name="hasPs1">A PS1 folder is set: no PS2 folder is then not something to point out.</param>
    private async Task<bool> LoadPs2LibraryAsync(string? folder, bool hasPs1)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            DropPs2Library();
            if (!hasPs1) LibraryMessage = Strings.Client_LibraryNoFolder;
            return true;
        }
        if (_library is not null && string.Equals(folder, _loadedFolder, StringComparison.OrdinalIgnoreCase)) return true;

        DropPs2Library();
        var version = ++_libraryVersion;
        LoadingText = string.Format(Format.Culture, Strings.Client_LibraryLoading, 0, 0);
        try
        {
            var games = await _backend.LoadLibraryAsync(folder, new DirectProgress(p =>
            {
                if (version == _libraryVersion) LoadingText = string.Format(Format.Culture, Strings.Client_LibraryLoading, p.Done, p.Total);
            }), CancellationToken.None);
            if (version != _libraryVersion) return false;
            _library = games;
            _loadedFolder = folder;
            foreach (var game in games) AddRow(new LibraryRow(game));
            _ = ShowCopyChecksAsync();   // never throws: a list that cannot be read only leaves the rows without the note
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception e)
        {
            if (version != _libraryVersion) return false;
            LibraryMessage = ErrorReporter.BannerOrWindow(_dialogs, e, Strings.Client_LibraryFailed);
        }
        finally
        {
            if (version == _libraryVersion) LoadingText = null;
        }
        return true;
    }

    /// <summary>Reads the PS1 library when needed (nothing without a PS1 folder). False when a newer read took over.</summary>
    private async Task<bool> LoadPs1LibraryAsync(string? folder)
    {
        if (folder is null)
        {
            DropPs1Library();
            return true;
        }
        if (_ps1Library is not null && string.Equals(folder, _loadedPs1Folder, StringComparison.OrdinalIgnoreCase)) return true;

        DropPs1Library();
        var version = ++_ps1Version;
        LoadingText = string.Format(Format.Culture, Strings.Client_LibraryLoading, 0, 0);
        try
        {
            var games = await _backend.LoadPs1LibraryAsync(folder, new DirectProgress(p =>
            {
                if (version == _ps1Version) LoadingText = string.Format(Format.Culture, Strings.Client_LibraryLoading, p.Done, p.Total);
            }), CancellationToken.None);
            if (version != _ps1Version) return false;
            _ps1Library = games;
            _loadedPs1Folder = folder;
            foreach (var game in games) AddRow(new LibraryRow(game));
            _ = ShowCopyChecksAsync();   // never throws: a list that cannot be read only leaves the rows without the note
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception e)
        {
            if (version != _ps1Version) return false;
            // The PS2 message, when there is one, comes first: one banner at a time. Only the missing folder has its own
            // text (from Ps1Library); any other error gets ours, which names the folder and says what to do.
            var ps1Message = ErrorReporter.BannerOrWindow(_dialogs, e, Strings.Client_Ps1LibraryFailed);
            LibraryMessage ??= ps1Message;
        }
        finally
        {
            if (version == _ps1Version) LoadingText = null;
        }
        return true;
    }

    private sealed class DirectProgress(Action<(int Done, int Total)> report) : IProgress<(int Done, int Total)>
    {
        public void Report((int Done, int Total) value) => report(value);
    }

    /// <summary>
    /// Puts on each row what "Conferir as cópias" found (equal to a known copy, or different), with the lists kept now: PS2
    /// rows by their ISO, PS1 rows by the data track of each disc. Reads only the kept files and the .cue files, off the screen
    /// thread; nothing at all for a console without a list or without sums.
    /// </summary>
    public async Task ShowCopyChecksAsync()
    {
        var games = _library;
        var ps1Games = _ps1Library;
        if (games is null && ps1Games is null) return;
        var version = _libraryVersion;
        var ps1Folder = _loadedPs1Folder;
        Dictionary<string, PS2Kit.Core.Redump.RedumpVerdict> verdicts;
        try
        {
            verdicts = await Task.Run(() =>
            {
                var result = new Dictionary<string, PS2Kit.Core.Redump.RedumpVerdict>(StringComparer.OrdinalIgnoreCase);
                if (games is not null)
                {
                    var sums = _backend.KnownLibraryCopies(games);
                    if (sums.Count > 0 && Quiet(PS2Kit.Core.Redump.RomListKind.Ps2) is { } list)
                        foreach (var s in sums) result[s.Path] = list.Find(s.Md5, s.ImageBytes).Verdict;
                }
                if (ps1Games is not null && Quiet(PS2Kit.Core.Redump.RomListKind.Ps1) is { } ps1List)
                    foreach (var state in _backend.KnownPs1Copies(ps1Games))
                        if (Ps1Verdict(ps1List, state) is { } v) result[state.Key] = v;
                return result;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        // Another library was read meanwhile.
        if (version != _libraryVersion || !string.Equals(ps1Folder, _loadedPs1Folder, StringComparison.OrdinalIgnoreCase)) return;
        foreach (var row in _rows.Values)
        {
            var key = row.Game?.Path ?? row.Ps1?.Key;
            row.CopyVerdict = key is not null && verdicts.TryGetValue(key, out var v) ? v : null;
        }
    }

    /// <summary>The kept list, or null when there is none or it no longer reads (the rows then simply show nothing).</summary>
    private PS2Kit.Core.Redump.RedumpList? Quiet(PS2Kit.Core.Redump.RomListKind kind)
    {
        try { return _backend.LoadRomList(kind); }
        catch (PS2Kit.Core.Redump.RedumpListException) { return null; }
    }

    /// <summary>Different when any disc differs; equal only when every disc that can be compared is known; otherwise nothing.</summary>
    internal static PS2Kit.Core.Redump.RedumpVerdict? Ps1Verdict(PS2Kit.Core.Redump.RedumpList list, Ps1CopyState state)
    {
        if (state.Comparable == 0 || state.Sums.Count == 0) return null;
        var answers = state.Sums.Select(s => list.FindExact(s.Md5).Verdict).ToList();
        if (answers.Contains(PS2Kit.Core.Redump.RedumpVerdict.Different)) return PS2Kit.Core.Redump.RedumpVerdict.Different;
        return state.Sums.Count == state.Comparable ? PS2Kit.Core.Redump.RedumpVerdict.Known : null;
    }

    private void AddRow(LibraryRow row)
    {
        if (!_rows.TryAdd(row.Key, row)) return;   // the same game listed twice: one row
        row.PropertyChanged += OnLibraryRowChanged;
    }

    private void DropPs2Library()
    {
        _libraryVersion++;
        _library = null;
        _loadedFolder = null;
        DropRows(ps1: false);
        ClearNameClashes();
    }

    private void DropPs1Library()
    {
        _ps1Version++;
        _ps1Library = null;
        _loadedPs1Folder = null;
        DropRows(ps1: true);
    }

    /// <summary>Forgets the rows of one platform, marks included. The list is filled again by <see cref="RefreshResults"/>.</summary>
    private void DropRows(bool ps1)
    {
        foreach (var row in _rows.Values.Where(r => r.IsPs1 == ps1).ToList())
        {
            row.PropertyChanged -= OnLibraryRowChanged;
            _rows.Remove(row.Key);
            Results.Remove(row);
            Chosen.Remove(row);
        }
        LoadingText = null;
    }

    /// <summary>The rows of both libraries whose name has every word of <see cref="Query"/>, by the filter, ordered by name.</summary>
    private void RefreshResults()
    {
        Results.Clear();
        var words = LibrarySearch.Fold(Query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var found = _rows.Values
            .Where(r => Filter switch { LibraryFilter.Ps2 => !r.IsPs1, LibraryFilter.Ps1 => r.IsPs1, _ => true })
            .Where(r => { var name = LibrarySearch.Fold(r.Name); return words.All(w => name.Contains(w, StringComparison.Ordinal)); })
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.IsPs1);
        foreach (var row in found) Results.Add(row);
        RefreshOnStick();
    }

    /// <summary>
    /// Flags every row of the library that stays on the stick (a hidden row too): a PS2 game by its code, a PS1 game by
    /// its VCD in POPS. The ones that were marked are unmarked. Returns how many marked rows were unmarked.
    /// </summary>
    private int RefreshOnStick()
    {
        if (Reading is null || _rows.Count == 0) return 0;
        var choices = BuildChoices();
        var staying = ClientPlanner.StayingCodes(choices);
        var unmarked = 0;
        foreach (var row in _rows.Values.ToList())
        {
            var was = row.IsChosen;
            row.AlreadyOnStick = row.Ps1 is { } ps1
                ? ClientPlanner.Ps1AlreadyOnStick(choices, ps1)
                : row.Game!.Code is { } code && staying.Contains(code.Value);
            if (was && !row.IsChosen) unmarked++;
        }
        return unmarked;
    }

    private static string? UnmarkedText(int count) => count switch
    {
        0 => null,
        1 => Strings.Client_UnmarkedOne,
        _ => string.Format(Format.Culture, Strings.Client_UnmarkedMany, count),
    };

    private void OnLibraryRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryRow.IsChosen) || sender is not LibraryRow row) return;
        if (row.IsChosen && !Chosen.Contains(row)) Chosen.Add(row);
        else if (!row.IsChosen) Chosen.Remove(row);
        RefreshLibraryState();
    }

    /// <summary>
    /// Recounts what is marked against the room on the stick (by the mode and the profile), keeps the name clashes in
    /// step with the plan, and sets the texts, the space bar and Continue.
    /// </summary>
    private void RefreshLibraryState()
    {
        if (Reading is not { } reading)
        {
            HeaderText = ChosenText = RemainingText = ChooseSummaryText = SpaceText = "";
            SpacePercent = 0;
            SpaceFits = true;
            ChooseProblems = [];
            CanContinue = false;
            NextCommand.NotifyCanExecuteChanged();
            return;
        }
        var plan = PlanWithNameClashes();
        var space = plan.Space;
        var free = space.CapacityBytes - (Mode == ClientMode.KeepSome ? space.StayingBytes : 0);
        var label = string.IsNullOrWhiteSpace(reading.Stick.Label) ? reading.Stick.Root.TrimEnd('\\', '/') : reading.Stick.Label;
        HeaderText = string.Format(Format.Culture, Strings.Client_LibraryHeader, label, Format.Size(Math.Max(0, free)));
        ChosenText = string.Format(Format.Culture, Strings.Client_LibraryChosen, Format.Games(Chosen.Count), Format.Size(Chosen.Sum(r => r.SizeBytes)));
        var over = string.Format(Format.Culture, Strings.Client_LibraryTooMuch, Format.Size(-space.RemainingBytes));
        RemainingText = space.Fits ? string.Format(Format.Culture, Strings.Client_LibraryRemaining, Format.Size(space.RemainingBytes)) : over;

        // The bar: in "Manter alguns" the formatted stick; in "Somente adicionar" the whole stick, what is on it counted as used.
        var total = Mode == ClientMode.KeepSome ? space.CapacityBytes : reading.Stick.TotalBytes;
        var used = total - space.RemainingBytes;
        SpaceFits = space.Fits;
        SpacePercent = total <= 0 ? 100 : Math.Clamp(used * 100.0 / total, 0, 100);
        SpaceText = space.Fits
            ? string.Format(Format.Culture, Strings.Client_SpaceUsed, Format.Size(Math.Max(0, used)), Format.Size(total), Format.Size(space.RemainingBytes))
            : over;
        ChooseSummaryText = SummaryOf(plan);
        ChooseProblems = plan.Problems;

        // Something to do: new games, or "Manter alguns" (it formats and brings the games back whole), or fixes chosen in step 2.
        CanContinue = space.Fits && plan.Problems.Count == 0 && (Chosen.Count > 0 || Mode == ClientMode.KeepSome || FixesChosen);
        NextCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// The plan of the choices of now. A marked game that takes a name already on the stick gets a row with the name the
    /// plan suggests, and the plan is made again with it; the row then keeps what the technician types. Rows of games no
    /// longer marked go, and so does a row whose title was never edited once the plain title no longer clashes (the
    /// game goes back to its own title).
    /// </summary>
    private ClientPlan PlanWithNameClashes()
    {
        var chosen = Chosen.Where(r => r.Game is not null).Select(r => r.Game!.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in NameClashes.Where(r => !chosen.Contains(r.Path)).ToList()) RemoveNameClash(gone);

        var untouched = NameClashes.Where(r => !r.IsEdited).ToList();
        if (untouched.Count > 0)
        {
            // The plan without the suggestions nobody touched: a game whose plain title no longer clashes gets no suggestion.
            var skip = untouched.Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var bare = ClientPlanner.Build(BuildChoices(skip));
            var stillClashing = bare.EnteringNames.Where(e => e.SuggestedTitle is not null)
                .Select(e => e.Game.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var stale in untouched.Where(r => !stillClashing.Contains(r.Path))) RemoveNameClash(stale);
        }

        while (true)
        {
            var plan = ClientPlanner.Build(BuildChoices());
            var added = false;
            foreach (var entering in plan.EnteringNames)
            {
                if (entering.SuggestedTitle is not { } suggested || entering.Game.Code is not { } code) continue;
                if (NameClashes.Any(r => string.Equals(r.Path, entering.Game.Path, StringComparison.OrdinalIgnoreCase))) continue;
                var row = new EnteringNameRow(entering.Game.Path, code.Value, suggested);
                row.PropertyChanged += OnNameClashChanged;
                NameClashes.Add(row);
                added = true;
            }
            if (!added) return plan;
        }
    }

    private void OnNameClashChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(EnteringNameRow.Title)) return;
        RefreshLibraryState();
    }

    private void RemoveNameClash(EnteringNameRow row)
    {
        row.PropertyChanged -= OnNameClashChanged;
        NameClashes.Remove(row);
    }

    private void ClearNameClashes()
    {
        foreach (var row in NameClashes) row.PropertyChanged -= OnNameClashChanged;
        NameClashes.Clear();
    }

    /// <summary>"Entram 2 jogos (5,3 GB) · sai 1 jogo (1,0 GB) · ficam 6 jogos" (the games that enter count PS1 too).</summary>
    private static string SummaryOf(ClientPlan plan)
    {
        static string Part(int count, long bytes, string none, string one, string many) => count switch
        {
            0 => none,
            1 => string.Format(Format.Culture, one, Format.Games(1), Format.Size(bytes)),
            _ => string.Format(Format.Culture, many, Format.Games(count), Format.Size(bytes)),
        };
        return string.Join(" · ",
            Part(plan.Entering.Count + plan.EnteringPs1.Count, plan.Entering.Sum(g => g.SizeBytes) + plan.EnteringPs1.Sum(g => g.SizeBytes), Strings.Client_ChooseEnterNone, Strings.Client_ChooseEnterOne, Strings.Client_ChooseEnterMany),
            Part(plan.Leaving.Count, plan.Leaving.Sum(g => g.SizeBytes), Strings.Client_ChooseLeaveNone, Strings.Client_ChooseLeaveOne, Strings.Client_ChooseLeaveMany),
            Part(plan.Staying.Count, 0, Strings.Client_ChooseStayNone, Strings.Client_ChooseStayOne, Strings.Client_ChooseStayMany));
    }

    /// <summary>Step 2 asked for something: a name, art (from the catalog or by hand), one copy of a repeated game, a stray to delete.</summary>
    private bool FixesChosen =>
        FillArt || _manualArt.Count > 0 || NameFixes.Any(f => f.Accept)
        || DuplicateRows.Any(d => d.ChosenKey is not null) || StrayRows.Any(r => r.Delete);

    // ---- step 4: review ----

    /// <summary>The plan of step 4, rebuilt from the choices and <see cref="SelectedProfile"/>; null before step 4.</summary>
    [ObservableProperty] public partial ClientPlan? Plan { get; private set; }

    // "Começar" depends on the plan: without this, the first arrival at step 4 left the button off (teste real 04/12).
    partial void OnPlanChanged(ClientPlan? value) => RefreshRun();

    /// <summary>The labelled blocks of "Conferir e fazer" (entra, sai, fica, espaço, formato do nome, o que será feito).</summary>
    [ObservableProperty] public partial IReadOnlyList<ReviewBlock> ReviewBlocks { get; private set; } = [];

    /// <summary>Every drive the backend listed for the backup, those that cannot hold it included (with the reason).</summary>
    public ObservableCollection<BackupDrive> BackupDrives { get; } = [];

    /// <summary>Only a drive of <see cref="BackupDrives"/> (or none). A drive with a reason can be chosen, to read why not.</summary>
    public BackupDrive? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (IsRunning || (value is not null && !BackupDrives.Contains(value))) return;
            if (!SetProperty(ref _selectedBackup, value)) return;
            RefreshBackupProblem();
            RefreshRun();
        }
    }

    /// <summary>Why "Começar" waits for the backup drive (says what to do); null when the chosen drive can hold it.</summary>
    [ObservableProperty] public partial string? BackupProblem { get; private set; }

    /// <summary>The profiles a PS2 stick can be formatted with.</summary>
    public IReadOnlyList<ProfileId> Profiles { get; } = [ProfileId.Ps2ExFat, ProfileId.Ps2Fat32];

    /// <summary>
    /// The profile "Manter alguns" formats with: the one the stick has today unless changed. Changing it redoes the
    /// plan and asks for the confirmation again.
    /// </summary>
    public ProfileId SelectedProfile
    {
        get => _profile;
        set
        {
            if (IsRunning || !Profiles.Contains(value) || !SetProperty(ref _profile, value)) return;
            Typed = "";
            KnowsAll = false;
            RefreshLibraryState();
            if (Step == ClientStep.Review) RebuildPlan();
            RefreshRun();
        }
    }

    /// <summary>pt-BR name of a profile, as the review shows it ("PS2 exFAT").</summary>
    public static string ProfileName(ProfileId profile) => profile == ProfileId.Ps2ExFat ? Strings.Client_ProfileExFat : Strings.Client_ProfileFat32;

    [ObservableProperty] public partial string Typed { get; set; } = "";
    [ObservableProperty] public partial bool KnowsAll { get; set; }

    partial void OnTypedChanged(string value) => RefreshRun();
    partial void OnKnowsAllChanged(bool value) => RefreshRun();

    /// <summary>Formatting is on the table: step 4 of "Manter alguns", or a half-done job that formats.</summary>
    private bool AsksFormatting => _pending is not null ? _pending.Plan.Formats : Step == ClientStep.Review && Mode == ClientMode.KeepSome;

    /// <summary>"Para liberar o botão, digite E:" for the disk shown; null when nothing is formatted or there is no disk.</summary>
    public string? Instruction => AsksFormatting && StickDisk is { } d ? string.Format(Format.Culture, Strings.Format_Instruction, d.ConfirmText) : null;

    /// <summary>Formatting is on the table (the confirmation block is on the screen).</summary>
    public bool FormatsNow => AsksFormatting;

    /// <summary>The half-done job waits for a formatting: "Formatar de novo" is offered, with the confirmation block.</summary>
    public bool OffersFormatAgain => WaitsForFormat;

    public bool NeedsKnowsAll => AsksFormatting && (StickDisk?.NeedsKnowsAll ?? false);

    /// <summary>The Formatar screen's warning not to pull or swap the stick, whenever formatting is on the table.</summary>
    public string? DontSwapText => AsksFormatting ? Strings.Format_DontSwap : null;

    /// <summary>The letter typed confirms the disk on the screen, and "Sei que tudo…" is checked when asked.</summary>
    private bool Confirmed => StickDisk is { } d && d.IsConfirmedBy(Typed) && (!d.NeedsKnowsAll || KnowsAll);

    // ---- running ----

    /// <summary>Set by the main screen while another screen uses a drive.</summary>
    [ObservableProperty] public partial bool IsLocked { get; set; }

    partial void OnIsLockedChanged(bool value) => RefreshRun();

    /// <summary>A job (start, continue or format again) is running.</summary>
    [ObservableProperty] public partial bool IsRunning { get; private set; }

    /// <summary>The stick is being formatted: nothing may cancel it and the window may not close.</summary>
    [ObservableProperty] public partial bool IsFormatting { get; private set; }

    partial void OnIsRunningChanged(bool value) => RefreshRun();
    partial void OnIsFormattingChanged(bool value) => RefreshRun();

    [ObservableProperty] public partial string? StageText { get; private set; }
    [ObservableProperty] public partial double Percent { get; private set; }

    /// <summary>"Falta cerca de 3 min" of the job in course; null while the time is not known.</summary>
    [ObservableProperty] public partial string? TimeLeftText { get; private set; }

    /// <summary>What the stick has after the job: games, art still missing, games in pieces, where the backup is.</summary>
    [ObservableProperty] public partial IReadOnlyList<string> ResultLines { get; private set; } = [];

    [ObservableProperty] public partial IReadOnlyList<ItemFailure> Failures { get; private set; } = [];

    /// <summary>The block "Para jogar os jogos de PS1" of the result; empty when no PS1 game went in.</summary>
    [ObservableProperty] public partial IReadOnlyList<string> Ps1HelpLines { get; private set; } = [];

    /// <summary>A note about the last run that is not a half-done job (cancelled, refused, unexpected error).</summary>
    [ObservableProperty] public partial string? JobMessage { get; private set; }

    /// <summary>The four parts of the failure the last run ended with (the formatting that failed, an unexpected error); null without one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasJobError), nameof(ShowErrorLinkInBanner), nameof(ShowErrorLinkInPending))]
    [NotifyCanExecuteChangedFor(nameof(ShowJobErrorCommand))]
    public partial ErrorInfo? JobError { get; private set; }

    public bool HasJobError => JobError is not null;

    /// <summary>"Ver detalhes" sits next to the text it explains: under the banner when there is one, otherwise in the half-done job card.</summary>
    public bool ShowErrorLinkInBanner => HasJobError && JobMessage is not null;
    public bool ShowErrorLinkInPending => HasJobError && JobMessage is null && PendingText is not null;

    partial void OnJobMessageChanged(string? value) => NotifyErrorLinks();

    private void NotifyErrorLinks()
    {
        OnPropertyChanged(nameof(ShowErrorLinkInBanner));
        OnPropertyChanged(nameof(ShowErrorLinkInPending));
    }

    /// <summary>"Ver detalhes" of the failure the banner talks about: the one error window.</summary>
    [RelayCommand(CanExecute = nameof(HasJobError))]
    private void ShowJobError()
    {
        if (JobError is { } info) _dialogs.ShowError(info);
    }

    /// <summary>"Um trabalho no pendrive X ficou pela metade em …", or what the last run said about the job it left; null without one.</summary>
    [ObservableProperty] public partial string? PendingText { get; private set; }

    partial void OnPendingTextChanged(string? value)
    {
        OnPropertyChanged(nameof(ShowNavigation));
        NotifyErrorLinks();
    }

    /// <summary>
    /// A job file that could not be read: where it was kept and where the backup is. It stays for as long as the file
    /// kept exists, whatever else the screen shows; nothing is deleted.
    /// </summary>
    [ObservableProperty] public partial string? UnreadableJobText { get; private set; }

    /// <summary>The half-done job and, with it, the warning about a job file that could not be read. Off the screen thread.</summary>
    private async Task<JobState?> LoadPendingAsync()
    {
        var (pending, unreadable) = await Task.Run(() => (_backend.PendingJob(), _backend.UnreadableJob()));
        UnreadableJobText = unreadable is null ? null
            : unreadable.BackupFolders.Count == 0
                ? string.Format(Format.Culture, Strings.Client_UnreadableJobNoBackup, unreadable.File, BackupWriter.ParentFolder)
                : string.Format(Format.Culture, Strings.Client_UnreadableJob, unreadable.File, string.Join(", ", unreadable.BackupFolders));
        return pending;
    }

    /// <summary>What the backups cleanup did, when it did something worth telling.</summary>
    [ObservableProperty] public partial string? CleanupText { get; private set; }

    private void RefreshRun()
    {
        StartCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        ContinueCommand.NotifyCanExecuteChanged();
        FormatAgainCommand.NotifyCanExecuteChanged();
        ShowBackupCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
        NewJobCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(Instruction));
        OnPropertyChanged(nameof(FormatsNow));
        OnPropertyChanged(nameof(OffersFormatAgain));
        OnPropertyChanged(nameof(NeedsKnowsAll));
        OnPropertyChanged(nameof(DontSwapText));
    }

    /// <summary>Step 4: the plan, and in "Manter alguns" the disk of the stick and the drives for the backup (read again now).</summary>
    private async Task EnterReviewAsync()
    {
        Step = ClientStep.Review;
        Typed = "";
        KnowsAll = false;
        JobMessage = null;
        JobError = null;
        BackupDrives.Clear();
        _selectedBackup = null;
        OnPropertyChanged(nameof(SelectedBackup));
        RebuildPlan();
        if (Mode != ClientMode.KeepSome || Target is not { } target || Plan is not { } plan)
        {
            RefreshBackupProblem();
            return;
        }

        var version = _readVersion;
        IsBusy = true;
        BackupProblem = null;
        try
        {
            var disk = await _backend.FindStickDiskAsync(target.Root);
            var drives = await _backend.ListBackupDrivesAsync(target.Root, plan.BackupBytes, plan.LargestBackupFileBytes);
            if (version != _readVersion) return;
            SetStickDisk(disk);
            foreach (var d in drives) BackupDrives.Add(d);
            // Never the Windows drive by itself: the first usable other drive, or none (the user picks).
            _selectedBackup = drives.FirstOrDefault(d => d.WhyNot is null && !d.IsSystem);
            OnPropertyChanged(nameof(SelectedBackup));
        }
        catch (Exception)
        {
            // Neither list could be read: nothing is offered, and the text says what to do.
            if (version != _readVersion) return;
            SetStickDisk(new PS2Kit.App.Services.StickDisk(null, Strings.Client_StickDiskUnreadable));
            BackupDrives.Clear();
        }
        finally
        {
            if (version == _readVersion) IsBusy = false;
        }
        if (version != _readVersion) return;
        RefreshBackupProblem();
        if (BackupDrives.Count == 0 && StickDiskProblem == Strings.Client_StickDiskUnreadable) BackupProblem = Strings.Client_BackupListFailed;
    }

    private void SetStickDisk(PS2Kit.App.Services.StickDisk found)
    {
        StickDisk = found.Disk;
        StickDiskProblem = found.Disk is null ? found.WhyNot ?? Strings.Client_StickDiskNotFound : null;
        Typed = "";
        KnowsAll = false;
        OnPropertyChanged(nameof(StickDisk));
        RefreshRun();
    }

    private void RebuildPlan()
    {
        if (Reading is null)
        {
            Plan = null;
            ReviewBlocks = [];
            return;
        }
        var plan = ClientPlanner.Build(BuildChoices());
        Plan = plan;
        ReviewBlocks = PS2Kit.App.ViewModels.ReviewBlocks.From(plan, (Target?.Root ?? plan.Stick.Root).TrimEnd('\\', '/'), FillArt, Reading.Exam.OplFolders, Reading.Exam.RootFiles);
        RefreshBackupProblem();
    }

    private void RefreshBackupProblem()
    {
        if (Step != ClientStep.Review || Mode != ClientMode.KeepSome || Plan is not { } plan || IsBusy)
        {
            BackupProblem = null;
            return;
        }
        BackupProblem = SelectedBackup is { } chosen ? chosen.WhyNot
            : BackupDrives.Any(d => d.WhyNot is null) ? Strings.Client_ChooseBackupDrive
            : string.Format(Format.Culture, Strings.Client_NoBackupDrive, Format.Size(plan.BackupBytes));
    }

    private bool CanStart() =>
        Step == ClientStep.Review && !IsBusy && !IsRunning && !IsLocked && _pending is null && Target is not null
        && Plan is { Problems.Count: 0 } plan
        && (!plan.Formats || (SelectedBackup is { WhyNot: null } && Confirmed));

    /// <summary>
    /// Runs the plan. In "Manter alguns" the backend gets the chosen backup drive and the format step of the disk
    /// <b>shown</b> with <see cref="SelectedProfile"/>; in "Somente adicionar" neither.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (!CanStart()) return;   // a command can be executed without being asked first
        var plan = Plan!;
        IFormatStep? format = null;
        string? backupRoot = null;
        if (plan.Formats)
        {
            format = _backend.FormatStep(StickDisk!, SelectedProfile);
            backupRoot = SelectedBackup!.Root;
        }
        await RunJobAsync(format, (f, p, ct) => _backend.StartAsync(plan, backupRoot, f, p, ct), ClientStep.Review);
    }

    private bool CanCancel() => IsRunning && !IsFormatting;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        if (CanCancel()) _job?.Cancel();
    }

    // ---- half-done job ----

    /// <summary>Looks for a half-done job (off the screen thread) and, with one, shows it with its choices.</summary>
    public async Task CheckPendingAsync()
    {
        JobState? pending;
        try
        {
            pending = await LoadPendingAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var failure = ErrorReporter.Record(e, Strings.Client_JobFailed);
            JobMessage = JobFailureText(failure);
            JobError = failure;
            return;
        }
        await ShowPendingAsync(pending, null);
    }

    /// <summary>The line of the banner: what happened and what to do; the technical text stays in "Ver detalhes".</summary>
    private static string JobFailureText(ErrorInfo info) => $"{info.What} {info.Do}";

    private async Task ShowPendingAsync(JobState? pending, string? message)
    {
        _pending = pending;
        PendingText = pending is null ? null : message ?? PendingLine(pending);
        if (pending is null)
        {
            RefreshRun();
            return;
        }
        Typed = "";
        KnowsAll = false;
        if (Target is { } target) await FindDiskForPendingAsync(target, _readVersion);
        else
        {
            StickDisk = null;
            OnPropertyChanged(nameof(StickDisk));
            StickDiskProblem = Strings.Client_ChooseStickOnTop;
        }
        RefreshRun();
    }

    private static string PendingLine(JobState job)
    {
        var label = string.IsNullOrWhiteSpace(job.Plan.Stick.Label) ? job.StickRoot.TrimEnd('\\', '/') : job.Plan.Stick.Label;
        var stage = job.Stage switch
        {
            JobStage.Start => Strings.Client_Stage_Start,
            JobStage.Deleting => Strings.Client_Stage_Deleting,
            JobStage.Renaming => Strings.Client_Stage_Renaming,
            JobStage.BackingUp => Strings.Client_Stage_BackingUp,
            JobStage.BackupVerified => Strings.Client_Stage_BackupVerified,
            JobStage.Formatting => Strings.Client_Stage_Formatting,
            JobStage.Formatted or JobStage.Restoring => Strings.Client_Stage_Restoring,
            JobStage.AddingNew => Strings.Client_Stage_AddingNew,
            JobStage.Art => Strings.Client_Stage_Art,
            JobStage.AddingPs1 => Strings.Client_Stage_AddingPs1,
            _ => Strings.Client_Stage_Checking,
        };
        return string.Format(Format.Culture, Strings.Client_PendingJob, label, stage);
    }

    private async Task FindDiskForPendingAsync(DriveTarget target, int version)
    {
        IsBusy = true;
        try
        {
            var found = await _backend.FindStickDiskAsync(target.Root);
            if (version == _readVersion) SetStickDisk(found);
        }
        catch (Exception)
        {
            if (version == _readVersion) SetStickDisk(new PS2Kit.App.Services.StickDisk(null, Strings.Client_StickDiskUnreadable));
        }
        finally
        {
            if (version == _readVersion) IsBusy = false;
        }
    }

    /// <summary>
    /// The job is stuck where formatting is the next thing to do: backup checked and not formatted yet, or a formatting
    /// that may not have finished (or whose new serial was never read). Only then is "Formatar de novo" offered.
    /// </summary>
    private bool WaitsForFormat => _pending is { Plan.Formats: true } p
        && (p.Stage is JobStage.BackupVerified or JobStage.Formatting || (p.Stage == JobStage.Formatted && p.SerialAfter is null));

    private bool CanContinueJob() => _pending is not null && !IsRunning && !IsLocked && !IsBusy;

    /// <summary>Picks the job up where it stopped. It never formats: a formatting needs "Formatar de novo" and its confirmation.</summary>
    [RelayCommand(CanExecute = nameof(CanContinueJob))]
    private async Task ContinueAsync()
    {
        if (!CanContinueJob()) return;
        var root = Target?.Root ?? _pending!.StickRoot;
        await RunJobAsync(null, (_, p, ct) => _backend.ResumeAsync(root, null, p, ct), ClientStep.Read);
    }

    private bool CanFormatAgain() =>
        WaitsForFormat && !IsRunning && !IsLocked && !IsBusy && Target is not null && Confirmed;

    /// <summary>
    /// Formats the stick chosen on top, with the same confirmation as the Formatar screen (letter of the disk shown, and
    /// "Sei que tudo…" when asked), in the job's own profile, then goes on with the job.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanFormatAgain))]
    private async Task FormatAgainAsync()
    {
        if (!CanFormatAgain()) return;
        var job = _pending!;
        var root = Target!.Root;
        var format = _backend.FormatStep(StickDisk!, job.Plan.Profile ?? ClientPlanner.DefaultProfile(job.Plan.Stick.FileSystem));
        await RunJobAsync(format, (f, p, ct) => _backend.ResumeAsync(root, f, p, ct), ClientStep.Read);
    }

    private string? BackupFolder => _pending?.BackupFolder ?? _resultBackupFolder;

    private bool CanShowBackup() => BackupFolder is not null;

    [RelayCommand(CanExecute = nameof(CanShowBackup))]
    private void ShowBackup()
    {
        if (BackupFolder is { } folder) _dialogs.OpenFolder(folder);
    }

    private bool _discarding;

    private bool CanDiscard() => _pending is not null && !IsRunning && !_discarding;

    /// <summary>
    /// Forgets the half-done job after asking. The backup is never deleted (the question says where it is). The job
    /// file and the list of backups are written off the screen thread; when that fails the job stays and the banner
    /// says what to do.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private async Task DiscardAsync()
    {
        if (!CanDiscard()) return;
        if (!_dialogs.Confirm(string.Format(Format.Culture, Strings.Client_DiscardQuestion, ClientJobRunner.DiscardText(_pending!)))) return;
        _discarding = true;
        RefreshRun();
        try
        {
            await Task.Run(_backend.Discard);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var failure = ErrorReporter.Record(e, Strings.Client_DiscardFailed);
            JobMessage = JobFailureText(failure);
            JobError = failure;
            return;
        }
        finally
        {
            _discarding = false;
            RefreshRun();
        }
        JobMessage = null;
        JobError = null;
        _pending = null;
        PendingText = null;
        RefreshRun();
        // The steps come back: read the stick chosen on top, as if it had just been chosen.
        await SetDriveAsync(Target);
    }

    // ---- the run ----

    /// <summary>
    /// Runs a start or a resume off the screen thread. Progress and the formatting come back to the screen thread (the
    /// formatting asks Windows for permission, as on the Formatar screen). Whatever happens, the screen leaves
    /// "running" and shows where the job is.
    /// </summary>
    /// <param name="backTo">The step shown when the run left nothing to continue and did not finish.</param>
    private async Task RunJobAsync(IFormatStep? format,
        Func<IFormatStep?, IProgress<JobProgress>, CancellationToken, Task<JobOutcome>> run, ClientStep backTo)
    {
        var ui = SynchronizationContext.Current;
        var id = ++_jobRun;
        using var cts = new CancellationTokenSource();
        _job = cts;
        Typed = "";
        KnowsAll = false;
        JobMessage = null;
        JobError = null;
        PendingText = null;
        ResultLines = [];
        Failures = [];
        Ps1HelpLines = [];
        Percent = 0;
        TimeLeftText = null;
        StageText = Strings.Client_JobStarting;
        var op = new OperationProgress(_taskbar);
        op.Indeterminate();
        IsBusy = true;
        IsRunning = true;
        Step = ClientStep.Running;

        var progress = new ScreenProgress<JobProgress>(ui, p =>
        {
            if (id != _jobRun || !IsRunning) return;   // a late message of a run that already ended
            if (!string.IsNullOrEmpty(p.Text)) StageText = p.Text;
            Percent = p.Percent;
            // The job only says a percent: hundredths of a percent are fine grains for the estimate.
            op.Report((long)Math.Round(Math.Clamp(p.Percent, 0, 100) * 100), 10000);
            TimeLeftText = op.RemainingText;
        });
        var step = format is null ? null : new ScreenFormatStep(format, ui, on => IsFormatting = on);

        JobOutcome? outcome = null;
        string? note = null;
        ErrorInfo? failure = null;
        try
        {
            outcome = await Task.Run(() => run(step, progress, cts.Token));
        }
        catch (OperationCanceledException)
        {
            note = Strings.Client_JobCancelled;
        }
        catch (Exception e)
        {
            failure = ErrorReporter.Record(e, Strings.Client_JobFailed);
            note = JobFailureText(failure);
        }
        finally
        {
            _job = null;
            IsFormatting = false;
            IsRunning = false;
            IsBusy = false;
            TimeLeftText = null;
            // A failure the user is told about shows red for 3 s; a finish, a cancel or a stop of the job (it says why itself) just clears.
            if (failure is not null || outcome is JobOutcome.WaitingForFormat { Failure: not null }) _ = op.FailAsync();
            else op.Finish();
        }

        // A formatting that failed keeps its four parts: the banner says what happened, "Ver detalhes" opens the rest.
        if (outcome is JobOutcome.WaitingForFormat { Failure: { } formatFailure }) failure = ErrorInfo.From(formatFailure);

        var message = outcome switch
        {
            JobOutcome.WaitingForFormat waiting => waiting.Message,
            JobOutcome.Stopped stopped => stopped.Message,
            _ => null,
        };

        JobState? pending;
        try
        {
            pending = await LoadPendingAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            pending = null;
            if (note is null)
            {
                failure = ErrorReporter.Record(e, Strings.Client_JobFailed);
                note = JobFailureText(failure);
            }
        }

        if (outcome is JobOutcome.Finished finished)
        {
            ShowResult(finished.Report);
            Step = ClientStep.Result;
            JobMessage = note;
            JobError = failure;
            await ShowPendingAsync(pending, null);
            return;
        }
        Step = backTo;
        JobMessage = note;
        JobError = failure;
        if (pending is not null)
        {
            // The job is saved: the half-done panel says where it stopped (or what the job said) and what to click.
            await ShowPendingAsync(pending, message);
        }
        else
        {
            // Refused before anything was saved (or the job is gone): back where it started, with the reason.
            if (message is not null) JobMessage = message;
            await ShowPendingAsync(null, null);
        }
    }

    private void ShowResult(JobReport report)
    {
        var lines = new List<string> { string.Format(Format.Culture, Strings.Client_ResultGames, report.Games.Count) };
        if (report.Ps1Added.Count > 0) lines.Add(string.Format(Format.Culture, Strings.Client_ResultPs1Added, string.Join(", ", report.Ps1Added)));
        // A PS1 game in pieces gets its own advice: "Manter alguns" is not what fixes it.
        var ps1Fragmented = report.Fragmented.Where(IsPs1Fragmented).Select(f => f[..^ClientJobRunner.Ps1FragmentedSuffix.Length]).ToList();
        var ps2Fragmented = report.Fragmented.Where(f => !IsPs1Fragmented(f)).ToList();
        if (ps2Fragmented.Count > 0) lines.Add(string.Format(Format.Culture, Strings.Client_ResultFragmented, string.Join(", ", ps2Fragmented)));
        if (ps1Fragmented.Count > 0) lines.Add(string.Format(Format.Culture, Strings.Client_ResultPs1Fragmented, string.Join(", ", ps1Fragmented)));
        // A PS1 game without a cover gets its own line: the "Jogos" screen, where a cover is chosen, has no PS1 games.
        var ps1ArtMissing = report.ArtMissing.Where(report.Ps1Added.Contains).ToList();
        var ps2ArtMissing = report.ArtMissing.Where(t => !report.Ps1Added.Contains(t)).ToList();
        if (ps2ArtMissing.Count > 0) lines.Add(string.Format(Format.Culture, Strings.Client_ResultArtMissing, string.Join(", ", ps2ArtMissing)));
        if (ps1ArtMissing.Count > 0) lines.Add(string.Format(Format.Culture, Strings.Client_ResultPs1ArtMissing, string.Join(", ", ps1ArtMissing)));
        if (report.ArtBorrowed.Count > 0)
            lines.Add(string.Format(Format.Culture, Strings.Client_ResultArtBorrowed, string.Join("; ", report.ArtBorrowed.Select(b => $"{b.Title} ({b.From})"))));
        if (report.ArtMadeFor.Count > 0)
            lines.Add(string.Format(Format.Culture, Strings.Client_ResultArtMadeFor, string.Join("; ", report.ArtMadeFor.Select(b => $"{b.Title} ({b.From})"))));
        if (report.BackupFolder is { } folder) lines.Add(string.Format(Format.Culture, Strings.Client_ResultBackup, folder));
        ResultLines = lines;
        Failures = report.Failures;
        Ps1HelpLines = report.Ps1Added.Count == 0 ? []
            : report.Ps1NeedsMemoryCardCopy ? [Strings.Client_Ps1HelpOpl, Strings.Client_Ps1HelpExFat, Strings.Client_Ps1HelpControls]
            : [Strings.Client_Ps1HelpOpl, Strings.Client_Ps1HelpControls];
        _resultBackupFolder = report.BackupFolder;
        RefreshRun();
    }

    private static bool IsPs1Fragmented(string name) => name.EndsWith(ClientJobRunner.Ps1FragmentedSuffix, StringComparison.Ordinal);

    /// <summary>Hands progress to the screen thread (or straight on, in tests without one).</summary>
    private sealed class ScreenProgress<T>(SynchronizationContext? ui, Action<T> show) : IProgress<T>
    {
        public void Report(T value)
        {
            if (ui is null) show(value);
            else ui.Post(_ => show(value), null);
        }
    }

    /// <summary>
    /// The format step run on the screen thread, as the Formatar screen runs it, with <see cref="IsFormatting"/> on
    /// meanwhile. The job itself goes on off the screen thread.
    /// </summary>
    private sealed class ScreenFormatStep(IFormatStep inner, SynchronizationContext? ui, Action<bool> formatting) : IFormatStep
    {
        public Task<FormatStepOutcome> RunAsync(IProgress<FormatProgress> progress, CancellationToken ct)
        {
            if (ui is null) return RunHereAsync(progress, ct);
            var done = new TaskCompletionSource<FormatStepOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.Post(async _ =>
            {
                try { done.TrySetResult(await RunHereAsync(progress, ct)); }
                catch (OperationCanceledException e) { done.TrySetCanceled(e.CancellationToken); }
                catch (Exception e) { done.TrySetException(e); }
            }, null);
            return done.Task;
        }

        private async Task<FormatStepOutcome> RunHereAsync(IProgress<FormatProgress> progress, CancellationToken ct)
        {
            formatting(true);
            try { return await inner.RunAsync(progress, ct); }
            finally { formatting(false); }
        }
    }

    // ---- backups cleanup ----

    /// <summary>
    /// Offers the backups older than 1 day (never the active job's): the window lets the technician choose, a last
    /// question confirms, and only the chosen ones are deleted. "Agora não" writes nothing, so it asks again next time.
    /// </summary>
    public async Task OfferCleanupAsync()
    {
        try
        {
            var entries = await Task.Run(_backend.BackupsForCleanup);
            if (entries.Count == 0) return;
            var picked = _dialogs.PickBackupsToDelete(new BackupCleanupViewModel(entries));
            if (picked is null) return;
            // Only what was offered: anything else coming back is ignored.
            var ids = picked.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            var chosen = entries.Where(e => ids.Contains(e.Id)).ToList();
            if (chosen.Count == 0) return;
            var question = string.Format(Format.Culture, Strings.Client_CleanupConfirm, Format.Backups(chosen.Count), Format.Size(chosen.Sum(e => e.SizeBytes)));
            if (!_dialogs.Confirm(question)) return;
            var result = await Task.Run(() => _backend.DeleteBackups(chosen));
            var text = string.Format(Format.Culture, Strings.Client_CleanupDone, Format.Backups(result.Deleted), Format.Size(result.FreedBytes));
            if (result.NotDeleted.Count > 0)
                text += " " + string.Format(Format.Culture, Strings.Client_CleanupNotDeleted, string.Join(" ", result.NotDeleted.Select(f => $"{f.Name}: {f.Message}")));
            CleanupText = text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CleanupText = ErrorReporter.Banner(e, Strings.Client_CleanupFailed);
        }
    }

    /// <summary>A library folder (PS2 or PS1) changed in Configurações: read it again now if step 3 is on the screen.</summary>
    internal async Task LibraryChangedAsync()
    {
        if (Step == ClientStep.Choose && !IsBusy && Reading is not null) await EnterLibraryAsync();
    }

    /// <summary>
    /// Library files were renamed or put back in Configurações: the paths the screen remembers are stale, so the PS2 library is
    /// forgotten (the next entry into step 3 reads it again) and, if step 3 is on the screen, read again now.
    /// </summary>
    internal async Task LibraryRenamedAsync()
    {
        if (IsRunning) return;
        DropPs2Library();
        await LibraryChangedAsync();
    }

    // ---- choices ----

    /// <summary>Remembers art picked by hand for a game (key: <see cref="StickExam.KeyOf"/>, or the library path for a game still to come).</summary>
    public void SetManualArt(string key, ArtSelection selection) => _manualArt[key] = selection;

    /// <summary>What the technician chose so far. Pure: reads nothing and writes nothing.</summary>
    public ClientChoices BuildChoices() => BuildChoices(null);

    /// <param name="skipTitles">Library paths whose name-clash title is left out (the plan then uses their plain title).</param>
    private ClientChoices BuildChoices(IReadOnlySet<string>? skipTitles)
    {
        var reading = Reading ?? throw new InvalidOperationException(Strings.Client_NotRead);
        var mode = Mode ?? ClientMode.AddOnly;
        var keep = mode == ClientMode.KeepSome;

        var renames = NameFixes.Where(f => f.Accept).ToDictionary(f => f.Key, f => f.Title, StringComparer.OrdinalIgnoreCase);
        // Titles: the names accepted in step 2 (by the stick key) and the names of marked games that clash (by the library path).
        var titles = new Dictionary<string, string>(renames, StringComparer.OrdinalIgnoreCase);
        foreach (var row in NameClashes.Where(r => !string.IsNullOrWhiteSpace(r.Title) && skipTitles?.Contains(r.Path) != true))
            titles[row.Path] = row.Title.Trim();
        var manual = _manualArt.ToDictionary(p => p.Key, p => new ManualArt(p.Value.Chosen, p.Value.LocalImages), StringComparer.OrdinalIgnoreCase);
        var duplicates = DuplicateRows.Where(d => d.ChosenKey is not null).ToDictionary(d => d.Code, d => d.ChosenKey!);

        return new ClientChoices(mode, reading)
        {
            Kept = keep ? Keep.Where(k => k.Checked).Select(k => k.Key).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(),
            Titles = titles,
            TitleDb = _titleDb,
            AcceptedRenames = renames.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase),
            FillArt = FillArt,
            ManualArt = manual,
            DuplicateKeep = duplicates,
            KeptFolders = keep ? Folders.Where(f => f.Checked).Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) : null,
            KeptStrays = keep ? StrayRows.Where(s => s.Keep).Select(s => s.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(),
            NewGames = Chosen.Where(r => r.Game is not null).Select(r => r.Game!).ToList(),
            NewPs1Games = Chosen.Where(r => r.Ps1 is not null).Select(r => r.Ps1!).ToList(),
            DeletedStrays = keep ? new HashSet<string>() : StrayRows.Where(s => s.Delete).Select(s => s.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase),
            Profile = keep ? SelectedProfile : null,
        };
    }
}
