using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Elevation;
using PS2Kit.App.Services;
using PS2Kit.Core.Capacity;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.ViewModels;

/// <summary>Runs the capacity test on a drive root. See <see cref="CapacityTester.RunAsync"/> for what it returns and throws.</summary>
public delegate Task<CapacityResult> CapacityRun(string root, IProgress<CapacityProgress> progress, CancellationToken ct);

/// <summary>
/// "Formatar" screen: goal, disk, confirmation, progress and result, plus the counterfeit test of what was just formatted.
/// It never touches a disk: it reads the catalog off the UI thread and hands the identity <b>that was shown</b> to
/// <see cref="IFormatClient"/>, which checks everything again. See docs/formatacao.md.
/// </summary>
public sealed partial class FormatViewModel : ObservableObject
{
    private readonly IDiskCatalog _catalog;
    private readonly Func<ProtectedPaths> _paths;
    private readonly Func<string, DriveType> _driveType;
    private readonly IFormatClient _client;
    private readonly CapacityRun _capacity;
    private readonly IDialogService _dialogs;
    private readonly Func<CancellationToken, Task> _minute;

    /// <summary>Minutes without any message that start to be told: the steps measured so far take seconds.</summary>
    private const int LongSilence = 15;

    /// <summary>Disks that a formatting of this session may have touched, or still be writing on, until they are formatted well.</summary>
    private readonly List<DiskIdentity> _doubtful = [];

    private int _silentMinutes;
    private int _reads;
    private bool _updatingList;
    private CancellationTokenSource? _running;
    private FormatStage? _stage;
    private CapacityStage? _testStage;
    private FormattedVolume? _formatted;

    /// <summary>What this session formatted, with the new <c>LayoutId</c> that the elevated process read back from it, and the goal used.</summary>
    private sealed record FormattedVolume(DiskIdentity Disk, string Root, FormatProfile Profile);

    /// <summary>
    /// The disk that the last formatting refused for having the classic PS2 format: its identity and name as they were
    /// then, and the mark of its block 0 (<see cref="DiskFailure.ApaMark"/>), the only thing a checked box sends.
    /// </summary>
    private sealed record ApaRefusal(DiskIdentity Disk, string Name, string Mark);

    private ApaRefusal? _apa;

    /// <summary>The page "Como usar o HD interno", in the program's own repository.</summary>
    internal const string HddHelpUrl = PS2Kit.Core.ProductInfo.SourceUrl + "/blob/main/docs/ajuda/hd-interno.md";

    /// <param name="driveType">What Windows says of a letter (<c>G:\</c>); called off the UI thread.</param>
    /// <param name="minute">Ends after one minute; replaced only by tests.</param>
    /// <param name="pending">What is built but hidden: the goal "HD interno do PS2" only shows with <see cref="PendingFeatures.InternalHdd"/>.</param>
    public FormatViewModel(IDiskCatalog catalog, Func<ProtectedPaths> paths, Func<string, DriveType> driveType,
        IFormatClient client, CapacityRun capacity, IDialogService dialogs, Func<CancellationToken, Task>? minute = null,
        PendingFeatures? pending = null)
    {
        _minute = minute ?? (stop => Task.Delay(TimeSpan.FromMinutes(1), stop));
        _catalog = catalog;
        _paths = paths;
        _driveType = driveType;
        _client = client;
        _capacity = capacity;
        _dialogs = dialogs;
        ShowInternalHdd = (pending ?? PendingFeatures.Current).InternalHdd;
        Objectives = FormatProfile.All.Where(p => ShowInternalHdd || p.Id != ProfileId.Ps2HddExFat)
            .Select(p => new ObjectiveChoice(p, o => Objective = o)).ToList();
        // Concurrent readings are allowed: one that hangs must not block the next.
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy, AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    public ObservableCollection<DiskChoice> Disks { get; } = [];
    public ObservableCollection<RefusedDisk> Refused { get; } = [];
    public IReadOnlyList<ObjectiveChoice> Objectives { get; }
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>The goal "HD interno do PS2 (exFAT)" is on the screen (stage 11; hidden in the distributed program).</summary>
    public bool ShowInternalHdd { get; }

    /// <summary>Opens a page of the program in the browser. Set by the app; nothing happens without it.</summary>
    public Action<string>? OpenPage { get; set; }

    /// <summary>
    /// Set by <see cref="MainViewModel"/>: the disk with these roots (<c>G:\</c>) may no longer hold what it did. The flag
    /// tells whether the drives may be read again now. Called while this screen still blocks the others.
    /// </summary>
    public Action<IReadOnlyList<string>, bool>? DiskChanged { get; set; }

    // ---- List of disks

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FormatCommand), nameof(TestCommand))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty] public partial string? ListMessage { get; private set; }
    [ObservableProperty] public partial string? RefusedHeader { get; private set; }

    /// <summary>Reads the disks off the UI thread. Never faults. A reading that ends after a newer one is discarded.</summary>
    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        var read = ++_reads;
        IsLoading = true;
        var formatted = _formatted;
        // The size limit and the words of the goal chosen now; the 2 TB rule when there is none.
        var goal = Objective?.Profile;
        (List<DiskChoice> Disks, List<RefusedDisk> Refused, DiskInfo? Formatted, bool LooksFormatted)? found = null;
        try
        {
            found = await Task.Run(() =>
            {
                var all = _catalog.List();
                var paths = _paths();
                var eligible = new List<DiskChoice>();
                var refused = new List<RefusedDisk>();
                foreach (var disk in all)
                {
                    if ((goal is null ? DiskPolicy.WhyNot(disk, paths) : DiskPolicy.WhyNot(disk, paths, goal)) is { } reason)
                        refused.Add(new RefusedDisk(string.Join(" · ", DiskChoice.LettersOf(disk).Prepend(DiskChoice.NameOf(disk))), WithHint(reason)));
                    else
                        eligible.Add(new DiskChoice(disk, _driveType));
                }
                return (eligible, refused, formatted is null ? null : FindFormatted(all, paths, formatted),
                    formatted is not null && all.Any(d => d.Identity with { LayoutId = formatted.Disk.LayoutId } == formatted.Disk));
            });
        }
        catch (Exception)
        {
            // Told below: without a trustworthy list there is nothing to choose.
        }
        if (read != _reads) return;
        IsLoading = false;
        if (found is not { } list)
        {
            _apa = null; // nothing proves the refused disk stayed connected
            ClearList(Strings.Format_ListFailed);
            return;
        }

        // The refused disk left this reading, or came back with another name: it may be another disk now.
        if (_apa is { } apa && !list.Disks.Any(d => IsRefusedForApa(d.Disk, apa))) _apa = null;

        // A disk that is not the very one the confirmation was typed for takes the confirmation away.
        var previous = Selected;
        var again = previous is null ? null : list.Disks.FirstOrDefault(d => d.Disk.Identity == previous.Disk.Identity);
        ShowList(list.Disks, list.Refused, again, keepTyped: again is not null && again.LooksLike(previous!));
        ListMessage = list.Disks.Count == 0 ? Strings.Format_NoneFound : null;
        TestOffer = list.Formatted is null ? null : string.Format(Format.Culture, Strings.Test_Offer, formatted!.Root[..2]);
        TestMissing = TestOffer is null && list.LooksFormatted ? Strings.Test_NotYet : null;
    }

    /// <summary>Over 2 TB the goal "HD interno do PS2" may be the answer, but only when it is on the screen.</summary>
    private string WithHint(string reason) =>
        ShowInternalHdd && reason == DiskPolicy.Over2Tb ? reason + " " + Strings.Format_Over2TbHint : reason;

    /// <summary>Forgets the disks on the screen, and any reading still on its way.</summary>
    private void ClearList(string? message)
    {
        _reads++;
        IsLoading = false;
        ShowList([], [], null, keepTyped: false);
        ListMessage = message;
        TestOffer = null;
        TestMissing = null;
    }

    private void ShowList(IReadOnlyList<DiskChoice> disks, IReadOnlyList<RefusedDisk> refused, DiskChoice? selected, bool keepTyped)
    {
        var (typed, knows) = (Typed, KnowsAll);
        _updatingList = true;
        try
        {
            // A bound list pushes "nothing selected" while its items are replaced.
            Disks.Clear();
            foreach (var d in disks) Disks.Add(d);
            Refused.Clear();
            foreach (var r in refused) Refused.Add(r);
        }
        finally { _updatingList = false; }
        RefusedHeader = refused.Count == 0 ? null : string.Format(Format.Culture, Strings.Format_RefusedHeader, refused.Count);
        Selected = selected;
        ClearConfirmation();
        if (keepTyped) (Typed, KnowsAll) = (typed, knows);
    }

    // ---- Choice and confirmation

    private DiskChoice? _selected;

    /// <summary>Only a disk of <see cref="Disks"/>, which only has what <see cref="DiskPolicy"/> approved.</summary>
    public DiskChoice? Selected
    {
        get => _selected;
        set
        {
            if (_updatingList || IsBusy || (value is not null && !Disks.Contains(value))) return;
            if (!SetProperty(ref _selected, value)) return;
            AfterChoice();
        }
    }

    private ObjectiveChoice? _objective;

    public ObjectiveChoice? Objective
    {
        get => _objective;
        set
        {
            // Only a goal of the list: a hidden one is never taken.
            if (IsBusy || (value is not null && !Objectives.Contains(value))) return;
            var before = _objective?.Profile;
            if (!SetProperty(ref _objective, value)) return;
            foreach (var o in Objectives) o.Show(ReferenceEquals(o, value));
            AfterChoice();
            OnPropertyChanged(nameof(IsHddGoal));
            OpenHddHelpCommand.NotifyCanExecuteChanged();
            // Another size limit or other words of refusal: the list is read again with them. Not awaited; it never faults.
            if (RuleOf(before) != RuleOf(value?.Profile)) _ = RefreshCommand.ExecuteAsync(null);
        }
    }

    private static (long, bool) RuleOf(FormatProfile? p) => (p?.MaxDiskBytes ?? DiskPolicy.MaxSizeBytes, p?.AllowsGpt ?? false);

    /// <summary>The goal "HD interno do PS2 (exFAT)" is chosen.</summary>
    public bool IsHddGoal => Objective?.Profile.Id == ProfileId.Ps2HddExFat;

    [RelayCommand(CanExecute = nameof(IsHddGoal))]
    private void OpenHddHelp() => OpenPage?.Invoke(HddHelpUrl);

    /// <summary>
    /// The disk chosen is the one the last formatting refused for the classic PS2 format, in any goal, with the same name
    /// and present in every reading of the list since then: the box "Apagar também o formato clássico do PS2" is offered.
    /// The elevated process still erases only the block 0 that was refused.
    /// </summary>
    public bool OffersEraseApa => _apa is { } apa && Selected is { } chosen && IsRefusedForApa(chosen.Disk, apa);

    private static bool IsRefusedForApa(DiskInfo disk, ApaRefusal apa) => disk.Identity == apa.Disk && DiskChoice.NameOf(disk) == apa.Name;

    private bool _eraseApa;

    /// <summary>Unchecked by itself when the disk, the goal or the list changes. Only checked while it is offered.</summary>
    public bool EraseApa
    {
        get => _eraseApa;
        set
        {
            if (value && !OffersEraseApa) return;
            SetProperty(ref _eraseApa, value);
        }
    }

    private void AfterChoice()
    {
        ClearConfirmation();
        PlanProblem = WhyNoPlan();
        OnPropertyChanged(nameof(CanConfirm));
        OnPropertyChanged(nameof(NeedsKnowsAll));
        OnPropertyChanged(nameof(Instruction));
        OnPropertyChanged(nameof(OffersEraseApa));
    }

    /// <summary>The same arithmetic the formatting will do: better to refuse before Windows asks for permission.</summary>
    private string? WhyNoPlan()
    {
        if (Selected is null || Objective is null) return null;
        try
        {
            FormatPlan.Create(Selected.Disk, Objective.Profile);
            return null;
        }
        catch (NotSupportedException e)
        {
            return e.Message; // written for the user
        }
    }

    private void ClearConfirmation()
    {
        Typed = "";
        KnowsAll = false;
        EraseApa = false;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyCanExecuteChangedFor(nameof(FormatCommand))]
    public partial string? PlanProblem { get; private set; }

    /// <summary>Disk and goal chosen, and possible together: time to show what will be erased.</summary>
    public bool CanConfirm => Selected is not null && Objective is not null && PlanProblem is null;

    /// <summary>Always for the internal PS2 hard disk: one in the classic format looks empty to Windows.</summary>
    public bool NeedsKnowsAll => Selected is not null && (IsHddGoal || Selected.NeedsKnowsAll);

    public string? Instruction => Selected is null ? null : string.Format(Format.Culture, Strings.Format_Instruction, Selected.ConfirmText);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FormatCommand))]
    public partial string Typed { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FormatCommand))]
    public partial bool KnowsAll { get; set; }

    // ---- What is running

    /// <summary>Set by <see cref="MainViewModel"/> while games are read or copied.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FormatCommand), nameof(TestCommand))]
    public partial bool IsLocked { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyCanExecuteChangedFor(nameof(FormatCommand), nameof(TestCommand), nameof(CancelFormatCommand), nameof(RefreshCommand))]
    public partial bool IsFormatting { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyCanExecuteChangedFor(nameof(FormatCommand), nameof(TestCommand), nameof(CancelTestCommand), nameof(RefreshCommand))]
    public partial bool IsTesting { get; private set; }

    public bool IsBusy => IsFormatting || IsTesting;

    [ObservableProperty] public partial string? StageText { get; private set; }
    [ObservableProperty] public partial double Percent { get; private set; }

    /// <summary>A discreet line: refused at the Windows prompt, or cancelled in time.</summary>
    [ObservableProperty] public partial string? Note { get; private set; }

    [ObservableProperty] public partial string? SuccessText { get; private set; }

    /// <summary>The formatting has said nothing for long; null otherwise. While it is there the window may be closed.</summary>
    [ObservableProperty] public partial string? SilenceText { get; private set; }

    private void ClearResults()
    {
        Note = null;
        SuccessText = null;
        TestResult = null;
    }

    // ---- Formatting

    private bool CanFormat() =>
        CanConfirm && !IsBusy && !IsLocked && !IsLoading && Selected!.IsConfirmedBy(Typed) && (!NeedsKnowsAll || KnowsAll);

    [RelayCommand(CanExecute = nameof(CanFormat))]
    private async Task FormatAsync()
    {
        if (!CanFormat()) return; // a command can be executed without being asked first
        var disk = Selected!;
        var profile = Objective!.Profile;
        var eraseApaMark = OffersEraseApa && EraseApa ? _apa!.Mark : null;
        using var cts = new CancellationTokenSource();
        _running = cts;
        _stage = null;
        _formatted = null;
        TestOffer = null;
        TestMissing = null;
        ClearResults();
        Percent = 0;
        StageText = Strings.Format_WaitingWindows;
        IsFormatting = true;
        using var ended = new CancellationTokenSource();
        _ = WatchSilenceAsync(cts, ended.Token);

        FormatOutcome? outcome = null;
        string? note = null;
        try
        {
            var progress = new Progress<FormatProgress>(p => ShowStage(cts, p));
            outcome = await _client.RunAsync(disk.Disk.Identity, profile.Id, progress, cts.Token, eraseApaMark);
        }
        catch (OperationCanceledException)
        {
            note = Strings.Format_Cancelled;
        }
        catch (Exception e)
        {
            // Not supposed to happen: the client turns what fails before the elevated process exists into "it did not
            // start". What the drive went through is unknown here, so the text is the cautious one.
            var todo = Strings.Elevation_VanishedUnsureDo;
            outcome = new FormatOutcome.Failed(new DiskFailure(Strings.Format_UnexpectedWhat, Strings.Elevation_VanishedUnsure,
                Strings.Elevation_StillRunning + char.ToLower(todo[0], Format.Culture) + todo[1..], $"{e.GetType().Name} 0x{e.HResult:X8}: {e.Message}"));
        }
        ended.Cancel();

        // Whatever goes wrong while the other screens are told, this one always leaves "formatting" and shows the result.
        try
        {
            var roots = DiskChoice.LettersOf(disk.Disk).Select(l => l + @"\").ToList();
            if (outcome is FormatOutcome.Declined) note = Strings.Format_Declined;
            switch (outcome)
            {
                case FormatOutcome.Ready { Layout: var layout, LayoutId: var id }:
                    _apa = null;
                    if (id is null) note = Strings.Test_NoTableId;
                    else _formatted = new FormattedVolume(disk.Disk.Identity with { LayoutId = id }, layout.Root, profile);
                    _doubtful.RemoveAll(d => d.MayBeSameStick(disk.Disk.Identity));
                    SuccessText = DescribeSuccess(disk, profile, layout);
                    DiskChanged?.Invoke([.. roots, layout.Root], true);
                    break;

                // Nothing was erased: the same disk, chosen again, offers to erase this block 0 too.
                case FormatOutcome.Failed { Failure: { Kind: FailureKind.ApaFound, Untouched: true } apa }:
                    _apa = apa.ApaMark is { } mark ? new ApaRefusal(disk.Disk.Identity, DiskChoice.NameOf(disk.Disk), mark) : null;
                    if (_doubtful.Any(d => d.MayBeSameStick(disk.Disk.Identity))) DiskChanged?.Invoke(roots, false);
                    break;

                case FormatOutcome.Failed { Failure.Untouched: false }:
                    _apa = null;
                    // The elevated process may still be writing (the text says so when that is possible): read nothing now.
                    _doubtful.Add(disk.Disk.Identity);
                    DiskChanged?.Invoke(roots, false);
                    break;

                // This attempt touched nothing, but an earlier one may have: what was known of the drive cannot be trusted.
                default:
                    if (_doubtful.Any(d => d.MayBeSameStick(disk.Disk.Identity))) DiskChanged?.Invoke(roots, false);
                    break;
            }
        }
        finally
        {
            EndFormatting(note);
            if (outcome is FormatOutcome.Ready)
            {
                ClearList(null);
                // Not awaited: a reading that hangs must not keep this command running. It never faults.
                _ = RefreshCommand.ExecuteAsync(null);
            }
            if (outcome is FormatOutcome.Failed { Failure: var failure })
            {
                ClearList(Strings.Format_RefreshAfterFailure);
                _dialogs.ShowFailure(failure);
            }
        }
    }

    /// <summary>Back to the screen. What was typed never survives: the next formatting is a new decision.</summary>
    private void EndFormatting(string? note)
    {
        _running = null;
        Note = note;
        ClearConfirmation();
        StageText = null;
        IsFormatting = false;
        SilenceText = null;
    }

    /// <summary>
    /// Counts the minutes without any message, from the click on. It only tells, and lets the window close: nothing is
    /// cancelled or killed. Minutes are counted one by one, so the hours of a sleeping PC are not taken for silence.
    /// </summary>
    private async Task WatchSilenceAsync(CancellationTokenSource run, CancellationToken ended)
    {
        _silentMinutes = 0;
        try
        {
            while (true)
            {
                await _minute(ended);
                if (_running != run || ended.IsCancellationRequested) return;
                if (++_silentMinutes >= LongSilence && _silentMinutes % 5 == 0)
                    SilenceText = string.Format(Format.Culture, Strings.Format_Silence, _silentMinutes);
            }
        }
        catch (OperationCanceledException)
        {
            // The formatting ended.
        }
    }

    private static string DescribeSuccess(DiskChoice disk, FormatProfile profile, ActualLayout layout)
    {
        var text = string.Format(Format.Culture, Strings.Format_Success, layout.IsMbr ? "MBR" : "GPT", layout.FileSystem,
            layout.ClusterBytes / 1024, disk.Name, layout.Root.TrimEnd('\\'));
        if (!profile.ConfirmedOnConsole) text += "\n" + Strings.Format_NotConfirmed;
        return profile.Id == ProfileId.Ps2HddExFat ? text + "\n" + Strings.Format_HddNext : text;
    }

    /// <summary>Reports may arrive late or out of order: the stage never goes back, or "Cancelar" would be offered again.</summary>
    private void ShowStage(CancellationTokenSource run, FormatProgress p)
    {
        if (_running != run || !IsFormatting) return;
        _silentMinutes = 0; // any message is news, even a repeated one
        SilenceText = null;
        if (_stage is { } last && p.Stage < last) return;
        var first = p.Stage != _stage;
        _stage = p.Stage;
        Percent = p.Percent;
        if (!run.IsCancellationRequested || p.Stage >= FormatStage.Partitioning) StageText = p.Text;
        if (first) CancelFormatCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Only while the elevated process can still obey without having touched the disk.</summary>
    private bool CanCancelFormat() =>
        IsFormatting && _running is { IsCancellationRequested: false } && _stage is not >= FormatStage.Partitioning;

    [RelayCommand(CanExecute = nameof(CanCancelFormat))]
    private void CancelFormat()
    {
        if (!CanCancelFormat()) return;
        StageText = Strings.Format_Cancelling;
        _running!.Cancel();
        CancelFormatCommand.NotifyCanExecuteChanged();
    }

    // ---- Counterfeit test

    /// <summary>What the test does and how long it takes; null when it is not offered.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    public partial string? TestOffer { get; private set; }

    /// <summary>Why the test is not offered although the disk just formatted seems to be there.</summary>
    [ObservableProperty] public partial string? TestMissing { get; private set; }

    [ObservableProperty] public partial string? TestResult { get; private set; }

    /// <summary>The drive itself failed the test.</summary>
    [ObservableProperty] public partial bool TestIsBad { get; private set; }

    /// <summary>
    /// The disk formatted in this session, if it is still there, still allowed and with nothing but our volume. Its whole
    /// identity counts, with the <c>LayoutId</c> that the formatting wrote: an equal stick in its place has another.
    /// </summary>
    private static DiskInfo? FindFormatted(IReadOnlyList<DiskInfo> disks, ProtectedPaths paths, FormattedVolume wanted)
    {
        var same = disks.Where(d => d.Number == wanted.Disk.Number).ToList();
        return same is [{ Volumes: [var volume] } disk]
            && disk.Identity == wanted.Disk
            && string.Equals(volume.Root, wanted.Root, StringComparison.OrdinalIgnoreCase)
            && DiskPolicy.WhyNot(disk, paths, wanted.Profile) is null
                ? disk
                : null;
    }

    private bool CanTest() => TestOffer is not null && _formatted is not null && !IsBusy && !IsLocked && !IsLoading;

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task TestAsync()
    {
        if (!CanTest()) return;
        var target = _formatted!;
        using var cts = new CancellationTokenSource();
        _running = cts;
        _testStage = null;
        ClearResults();
        Percent = 0;
        StageText = Strings.Test_Checking;
        IsTesting = true;
        try
        {
            // Again, right before writing: the letter alone may belong to another drive by now.
            DiskInfo? disk;
            try
            {
                disk = await Task.Run(() => FindFormatted(_catalog.List(), _paths(), target));
            }
            catch (Exception)
            {
                disk = null;
            }
            if (disk is null)
            {
                TestOffer = null;
                ShowTest(Strings.Test_Gone, bad: false);
                return;
            }

            var result = await _capacity(target.Root, new Progress<CapacityProgress>(p => ShowTestStage(cts, p)), cts.Token);
            var bad = !result.Cancelled && !result.Genuine;
            ShowTest(Describe(result, disk, target.Root) + (result.CleanupError is null ? "" : "\n\n" + result.CleanupError), bad);
        }
        catch (InvalidOperationException e)
        {
            ShowTest(e.Message, bad: false); // refused before writing; the text says what to do
        }
        catch (IOException e)
        {
            ShowTest(WithCleanup(e.Message + "\n\n" + Strings.Test_NoVerdictAgain, e), bad: false);
        }
        catch (Exception e)
        {
            ShowTest(WithCleanup(string.Format(Format.Culture, Strings.Test_Unexpected, e.Message), e), bad: false);
        }
        finally
        {
            _running = null;
            StageText = null;
            IsTesting = false;
        }
    }

    private static string WithCleanup(string text, Exception e) =>
        CapacityTester.GetCleanupError(e) is { } left ? text + "\n\n" + left : text;

    private void ShowTest(string text, bool bad)
    {
        TestIsBad = bad;
        TestResult = text;
    }

    /// <summary>
    /// "Cancelled" comes first: such a result is not genuine, and says nothing about the drive. The announced size is the
    /// one of the disk, never <see cref="CapacityResult.TestedBytes"/>.
    /// </summary>
    private static string Describe(CapacityResult r, DiskInfo disk, string root) =>
        r.Cancelled ? Strings.Test_Cancelled
        : r.Genuine ? string.Format(Format.Culture, Strings.Test_Good, Format.Size(r.GoodBytes), root[..2])
        : r.WriteStop == WriteStop.WriteError ? string.Format(Format.Culture, Strings.Test_WriteError, Format.Size(r.GoodBytes))
        : string.Format(Format.Culture, Strings.Test_Bad, Format.Size(r.GoodBytes), Format.Size(disk.SizeBytes));

    private void ShowTestStage(CancellationTokenSource run, CapacityProgress p)
    {
        if (_running != run || !IsTesting || (_testStage is { } last && p.Stage < last)) return;
        var first = p.Stage != _testStage;
        _testStage = p.Stage;
        var part = p.BytesTotal > 0 ? 50.0 * p.BytesDone / p.BytesTotal : 0;
        Percent = p.Stage switch
        {
            CapacityStage.Writing => part,
            CapacityStage.Reading => 50 + part,
            _ => Percent,
        };
        if (p.Stage == CapacityStage.Cleaning)
            StageText = Strings.Test_Cleaning;
        else if (!run.IsCancellationRequested)
            StageText = string.Format(Format.Culture, p.Stage == CapacityStage.Writing ? Strings.Test_Writing : Strings.Test_Reading,
                Format.Size(p.BytesDone), Format.Size(p.BytesTotal), Format.Speed(p.BytesPerSecond));
        if (first) CancelTestCommand.NotifyCanExecuteChanged();
    }

    private bool CanCancelTest() =>
        IsTesting && _running is { IsCancellationRequested: false } && _testStage != CapacityStage.Cleaning;

    [RelayCommand(CanExecute = nameof(CanCancelTest))]
    private void CancelTest()
    {
        if (!CanCancelTest()) return;
        StageText = Strings.Test_Cancelling;
        _running!.Cancel();
        CancelTestCommand.NotifyCanExecuteChanged();
    }
}
