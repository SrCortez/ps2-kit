using PS2Kit.App.Services;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Ul;

namespace PS2Kit.App.Tests.Fakes;

public sealed class FakeArtService : IArtService
{
    public const string Base = "https://example.test/PS2/SLUS_203.12/SLUS_203.12_";

    public Dictionary<ArtType, IReadOnlyList<ArtOption>> Options { get; } = new();
    public Dictionary<ArtType, string> OnDrive { get; } = new();
    public List<IReadOnlyDictionary<ArtType, ArtOption>> Installs { get; } = new();
    public List<(ArtType Slot, string Path)> LocalInstalls { get; } = new();
    public List<string> InstallKeys { get; } = new();
    public List<(string Key, ArtType Slot)> Deletes { get; } = new();
    public HashSet<ArtType> FailDelete { get; } = new();
    public List<ArtOption> PreviewRequests { get; } = new();
    public List<(string Source, string Root, bool Overwrite)> Imports { get; } = new();
    public HashSet<ArtType> FailInstall { get; } = new();
    public int ImportResult { get; set; } = 3;

    public static ArtOption Option(ArtType slot, string token) =>
        new(slot, new Uri(Base + token + ".png"), @"C:\cache\" + token + ".png");

    public FakeArtService WithVariations(ArtType slot, string prefix, int count)
    {
        Options[slot] = Enumerable.Range(0, count).Select(i => Option(slot, $"{prefix}_{i:00}")).ToList();
        return this;
    }

    public FakeArtService WithSingle(ArtType slot)
    {
        Options[slot] = [Option(slot, slot.ToString())];
        return this;
    }

    /// <summary>Slots that "could not be checked" (no internet); when set, <see cref="OptionsError"/> is thrown instead of answering.</summary>
    public HashSet<ArtType> Unreachable { get; } = new();
    public Exception? OptionsError { get; set; }

    public Task<IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>>> GetOptionsAsync(GameCode code, CancellationToken ct) =>
        OptionsError is { } e
            ? Task.FromException<IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>>>(e)
            : Task.FromResult<IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>>>(Options);

    public async Task<ArtCatalog.Lookup> LookupAsync(GameCode code, CancellationToken ct) =>
        new(await GetOptionsAsync(code, ct), Unreachable);

    public Task<string?> GetPreviewAsync(ArtOption option, CancellationToken ct)
    {
        PreviewRequests.Add(option);
        return Task.FromResult<string?>(option.CachePath);
    }

    /// <summary>What the preview of an image of the computer says; Untouched (the default) shows the image itself.</summary>
    public ArtConversion LocalConversion { get; set; } = new(140, 200, ArtFit.Untouched);
    public Exception? PrepareError { get; set; }
    /// <summary>When set, the preview of an image of the computer waits for it.</summary>
    public TaskCompletionSource? PrepareGate { get; set; }
    public List<(ArtType Slot, string Path)> Prepares { get; } = new();

    public static string AdjustedPreview(ArtType slot) => $@"C:\cache\previa-artes\{slot}.png";

    public async Task<LocalArtPreview> PrepareLocalAsync(ArtType slot, string imagePath, CancellationToken ct)
    {
        Prepares.Add((slot, imagePath));
        if (PrepareGate is { } gate) await gate.Task.WaitAsync(ct);
        if (PrepareError is { } e) throw e;
        return new LocalArtPreview(LocalConversion.Fit == ArtFit.Untouched ? imagePath : AdjustedPreview(slot), LocalConversion);
    }

    public IReadOnlyDictionary<ArtType, string> FindOnDrive(string artKey, string driveRoot) => OnDrive;

    /// <summary>When set, an install waits for it (honouring the token), so a test can close the window while it saves.</summary>
    public TaskCompletionSource? InstallGate { get; set; }

    public async Task<ArtResult> InstallAsync(string artKey, string driveRoot, IReadOnlyDictionary<ArtType, ArtOption> chosen, CancellationToken ct)
    {
        InstallKeys.Add(artKey);
        Installs.Add(chosen);
        if (InstallGate is { } gate) await gate.Task.WaitAsync(ct);
        var ok = chosen.Keys.Where(k => !FailInstall.Contains(k)).ToList();
        var bad = chosen.Keys.Where(FailInstall.Contains).ToList();
        return new ArtResult(ok, [], bad);
    }

    public Task InstallLocalAsync(string artKey, string driveRoot, ArtType slot, string imagePath)
    {
        InstallKeys.Add(artKey);
        LocalInstalls.Add((slot, imagePath));
        return Task.CompletedTask;
    }

    public int DeleteFromDrive(string artKey, string driveRoot, ArtType slot)
    {
        if (FailDelete.Contains(slot)) throw new IOException("locked");
        Deletes.Add((artKey, slot));
        return 1;
    }

    public int ImportFolder(string sourceArtFolder, string driveRoot, bool overwrite)
    {
        Imports.Add((sourceArtFolder, driveRoot, overwrite));
        return ImportResult;
    }
}

public sealed class FakeDialogs : IDialogService
{
    public Queue<string?> Images { get; } = new();
    public Queue<string?> Folders { get; } = new();
    public Queue<string?> SaveFiles { get; } = new();
    public List<(string Title, string SuggestedName, string Filter)> SavePicks { get; } = new();
    public Queue<IReadOnlyList<string>> IsoFiles { get; } = new();
    public Queue<OpticalDrive?> OpticalPicks { get; } = new();
    public List<IReadOnlyList<OpticalDrive>> OpticalOffered { get; } = new();
    public List<ArtPickerViewModel> OpenedPickers { get; } = new();
    public Queue<bool> Answers { get; } = new();
    public List<string> Questions { get; } = new();
    public List<DiskFailure> Failures { get; } = new();

    public Action? OnFailure { get; set; }

    public void ShowFailure(DiskFailure failure)
    {
        Failures.Add(failure);
        OnFailure?.Invoke();
    }

    public List<PS2Kit.App.Errors.ErrorInfo> Errors { get; } = new();

    public void ShowError(PS2Kit.App.Errors.ErrorInfo info) => Errors.Add(info);

    public OpticalDrive? PickOpticalDrive(IReadOnlyList<OpticalDrive> drives)
    {
        OpticalOffered.Add(drives);
        return OpticalPicks.Count > 0 ? OpticalPicks.Dequeue() : null;
    }

    public IReadOnlyList<string> PickIsoFiles() => IsoFiles.Count > 0 ? IsoFiles.Dequeue() : [];
    public string? PickFolder(string title) => Folders.Count > 0 ? Folders.Dequeue() : null;
    public string? PickSaveFile(string title, string suggestedName, string filter)
    {
        SavePicks.Add((title, suggestedName, filter));
        return SaveFiles.Count > 0 ? SaveFiles.Dequeue() : null;
    }

    public string? PickImage() => Images.Count > 0 ? Images.Dequeue() : null;

    public Queue<string?> Files { get; } = new();
    public List<(string Title, string Filter)> FilePicks { get; } = new();

    public string? PickFile(string title, string filter)
    {
        FilePicks.Add((title, filter));
        return Files.Count > 0 ? Files.Dequeue() : null;
    }
    public void ShowArtPicker(ArtPickerViewModel picker) => OpenedPickers.Add(picker);

    public bool Confirm(string message)
    {
        Questions.Add(message);
        return Answers.Count > 0 && Answers.Dequeue();
    }

    public Queue<bool> DangerAnswers { get; } = new();
    public List<string> DangerQuestions { get; } = new();
    public List<string> DangerConfirmTexts { get; } = new();

    public bool ConfirmDanger(string message, string confirmText)
    {
        DangerQuestions.Add(message);
        DangerConfirmTexts.Add(confirmText);
        return DangerAnswers.Count > 0 && DangerAnswers.Dequeue();
    }

    /// <summary>Every backup-cleanup window opened, in order.</summary>
    public List<BackupCleanupViewModel> CleanupWindows { get; } = new();

    /// <summary>What the cleanup window answers; null (the default) is "Agora não".</summary>
    public Func<BackupCleanupViewModel, IReadOnlyList<BackupEntry>?> OnPickBackups { get; set; } = _ => null;

    public List<string> OpenedFolders { get; } = new();

    /// <summary>The texts of the licenses window, one per opening.</summary>
    public List<string> LicensesShown { get; } = new();

    public void ShowLicenses(string text) => LicensesShown.Add(text);

    /// <summary>The two lists of the credits window, one pair per opening.</summary>
    public List<(IReadOnlyList<CreditRow> Downloaded, IReadOnlyList<CreditRow> Bundled)> CreditsShown { get; } = new();

    public void ShowCredits(IReadOnlyList<CreditRow> downloaded, IReadOnlyList<CreditRow> bundled) => CreditsShown.Add((downloaded, bundled));

    /// <summary>Every rename window opened, in order.</summary>
    public List<RenameViewModel> Renames { get; } = new();

    /// <summary>What the rename window answers; false (the default) is "Cancelar".</summary>
    public Func<RenameViewModel, bool> OnRename { get; set; } = _ => false;

    /// <summary>Every name-fix preview opened, in order.</summary>
    public List<NameFixesViewModel> NameFixWindows { get; } = new();

    /// <summary>What the name-fix preview answers; false (the default) is "Cancelar".</summary>
    public Func<NameFixesViewModel, bool> OnNameFixes { get; set; } = _ => false;

    public bool PickNameFixes(NameFixesViewModel vm)
    {
        NameFixWindows.Add(vm);
        return OnNameFixes(vm);
    }

    /// <summary>Every library-names preview opened, in order.</summary>
    public List<LibraryNamesViewModel> LibraryNameWindows { get; } = new();

    /// <summary>What the library-names preview answers; false (the default) is "Cancelar".</summary>
    public Func<LibraryNamesViewModel, bool> OnLibraryNames { get; set; } = _ => false;

    public bool PickLibraryNames(LibraryNamesViewModel vm)
    {
        LibraryNameWindows.Add(vm);
        return OnLibraryNames(vm);
    }

    /// <summary>Every "Converter ZSO para ISO" window opened, in order.</summary>
    public List<LibraryZsoViewModel> LibraryZsoWindows { get; } = new();

    /// <summary>What the ZSO window answers; false (the default) is "Cancelar".</summary>
    public Func<LibraryZsoViewModel, bool> OnLibraryZsos { get; set; } = _ => false;

    public bool PickLibraryZsos(LibraryZsoViewModel vm)
    {
        LibraryZsoWindows.Add(vm);
        return OnLibraryZsos(vm);
    }

    /// <summary>Every "Converter vários jogos" window opened, in order.</summary>
    public List<ConvertManyViewModel> ConvertManyWindows { get; } = new();

    /// <summary>What that window answers; false (the default) is "Cancelar".</summary>
    public Func<ConvertManyViewModel, bool> OnConvertMany { get; set; } = _ => false;

    public bool PickConversions(ConvertManyViewModel vm)
    {
        ConvertManyWindows.Add(vm);
        return OnConvertMany(vm);
    }

    /// <summary>Every hash window shown, in order.</summary>
    public List<HashViewModel> HashWindows { get; } = new();

    /// <summary>Runs while the hash window is "open" (the real one blocks until it is closed); the default does nothing.</summary>
    public Action<HashViewModel>? OnShowHash { get; set; }

    public void ShowHash(HashViewModel vm)
    {
        HashWindows.Add(vm);
        OnShowHash?.Invoke(vm);
    }

    /// <summary>Every leftovers window opened, in order.</summary>
    public List<LeftoversViewModel> LeftoverWindows { get; } = new();

    /// <summary>What the leftovers window answers; false (the default) is "Cancelar".</summary>
    public Func<LeftoversViewModel, bool> OnLeftovers { get; set; } = _ => false;

    public List<DriveCheckViewModel> DriveChecks { get; } = new();

    /// <summary>What the user does while the "Verificar pendrive" window is open (default: closes it).</summary>
    public Action<DriveCheckViewModel> OnDriveCheck { get; set; } = _ => { };

    /// <summary>Every repair window opened, in order.</summary>
    public List<UlRepairViewModel> UlRepairWindows { get; } = new();

    /// <summary>What the repair window answers; false (the default) is "Cancelar".</summary>
    public Func<UlRepairViewModel, bool> OnUlRepair { get; set; } = _ => false;

    public bool PickUlRepair(UlRepairViewModel vm)
    {
        UlRepairWindows.Add(vm);
        return OnUlRepair(vm);
    }

    /// <summary>Every memory cards window opened, in order.</summary>
    public List<MemoryCardsViewModel> MemoryCardWindows { get; } = new();

    /// <summary>What the user does while the memory cards window is open (default: closes it).</summary>
    public Action<MemoryCardsViewModel> OnMemoryCards { get; set; } = _ => { };

    /// <summary>Every "Correções prontas" window opened, in order.</summary>
    public List<Ps1FixesViewModel> Ps1FixesWindows { get; } = new();

    /// <summary>What the user does while the "Correções prontas" window is open (default: closes it).</summary>
    public Action<Ps1FixesViewModel> OnPs1Fixes { get; set; } = _ => { };

    public void ShowPs1Fixes(Ps1FixesViewModel vm)
    {
        Ps1FixesWindows.Add(vm);
        OnPs1Fixes(vm);
    }

    public void ShowMemoryCards(MemoryCardsViewModel vm)
    {
        MemoryCardWindows.Add(vm);
        OnMemoryCards(vm);
    }

    public void ShowDriveCheck(DriveCheckViewModel vm)
    {
        DriveChecks.Add(vm);
        // The screen has started the first reading: a person can only act once it is over (the buttons are off until then).
        Assert.True(SpinWait.SpinUntil(() => !vm.IsRunning, TimeSpan.FromSeconds(10)), "a primeira leitura não terminou");
        OnDriveCheck(vm);
    }

    public bool PickLeftovers(LeftoversViewModel vm)
    {
        LeftoverWindows.Add(vm);
        return OnLeftovers(vm);
    }

    /// <summary>Every report window shown, in order.</summary>
    public List<(string Title, IReadOnlyList<string> Lines)> Reports { get; } = new();

    public void ShowReport(string title, IReadOnlyList<string> lines) => Reports.Add((title, lines));

    public bool AskRename(RenameViewModel vm)
    {
        Renames.Add(vm);
        return OnRename(vm);
    }

    public IReadOnlyList<BackupEntry>? PickBackupsToDelete(BackupCleanupViewModel vm)
    {
        CleanupWindows.Add(vm);
        return OnPickBackups(vm);
    }

    public void OpenFolder(string path) => OpenedFolders.Add(path);

    /// <summary>Every "Configurar jogo" window opened, in order.</summary>
    public List<GameConfigViewModel> GameConfigWindows { get; } = new();

    /// <summary>What the "Configurar jogo" window answers; false (the default) is "Cancelar".</summary>
    public Func<GameConfigViewModel, bool> OnGameConfig { get; set; } = _ => false;

    public bool ShowGameConfig(GameConfigViewModel vm)
    {
        GameConfigWindows.Add(vm);
        return OnGameConfig(vm);
    }

    /// <summary>Every "Configurar jogo de PS1" window opened, in order.</summary>
    public List<Ps1ConfigViewModel> Ps1ConfigWindows { get; } = new();

    /// <summary>What the "Configurar jogo de PS1" window answers; false (the default) is "Cancelar".</summary>
    public Func<Ps1ConfigViewModel, bool> OnPs1Config { get; set; } = _ => false;

    public bool ShowPs1Config(Ps1ConfigViewModel vm)
    {
        Ps1ConfigWindows.Add(vm);
        return OnPs1Config(vm);
    }

    /// <summary>Every cheat editor opened, in order.</summary>
    public List<CheatEditorViewModel> CheatEditorWindows { get; } = new();

    /// <summary>What the cheat editor answers; false (the default) is "Cancelar".</summary>
    public Func<CheatEditorViewModel, bool> OnCheatEditor { get; set; } = _ => false;

    public bool ShowCheatEditor(CheatEditorViewModel vm)
    {
        CheatEditorWindows.Add(vm);
        return OnCheatEditor(vm);
    }
}

public sealed class FakeGamesBackend : IGamesBackend
{
    public List<InstalledGame> OnDrive { get; } = new();
    public List<PendingGame> ToPrepare { get; } = new();
    public List<(PendingGame Game, ISet<ArtType> EnabledArt)> Added { get; } = new();
    public List<bool> PrepareOldOpl { get; } = new();
    public List<bool> PrepareZso { get; } = new();
    public List<IReadOnlyList<string>> PreparePaths { get; } = new();
    public Func<PendingGame, Exception?> FailWith { get; set; } = _ => null;
    public string? Warning { get; set; }
    public ArtResult Art { get; set; } = new([ArtType.COV], [], []);
    public List<string> OrphanParts { get; } = new();
    public bool UlListLost { get; set; }
    public List<string> OrphanDeletes { get; } = new();

    /// <summary>When set, Prepare waits for it (honouring the token), so a test can act while ISOs are "being read".</summary>
    public TaskCompletionSource? PrepareGate { get; set; }
    public List<CancellationToken> PrepareTokens { get; } = new();

    /// <summary>When set, Add waits for it (honouring the token), so a test can act while a copy runs.</summary>
    public TaskCompletionSource? AddGate { get; set; }

    /// <summary>Runs while the drive is being read (off the UI thread), to make it slow.</summary>
    public Action? OnScan { get; set; }

    public ScanResult Scan(string root)
    {
        OnScan?.Invoke();
        return new(OnDrive.ToList(), 0, OrphanParts.ToList()) { UlListLost = UlListLost, UlRepairInterrupted = UlRepairInterrupted };
    }

    // ---- repair of ul.cfg

    /// <summary>What <see cref="ExamineUlAsync"/> answers (by default a plan with nothing to do).</summary>
    public Func<string, UlRepairPlan> UlPlan { get; set; } = root => new(root, null, [], 0, [], [], false);

    /// <summary>When set, <see cref="ExamineUlAsync"/> throws it.</summary>
    public Exception? UlExamineError { get; set; }

    /// <summary>When set, <see cref="RepairUlAsync"/> throws it and writes nothing.</summary>
    public Exception? UlRepairError { get; set; }

    public List<(UlRepairPlan Plan, IReadOnlyList<UlChoice> Choices)> UlRepairs { get; } = new();

    public UlUndoInfo? UlUndo { get; set; }

    /// <summary>When set, <see cref="UndoUlRepair"/> throws it.</summary>
    public Exception? UlUndoError { get; set; }

    public List<UlUndoInfo> UlUndos { get; } = new();

    public Task<UlRepairPlan> ExamineUlAsync(string root, CancellationToken ct) =>
        UlExamineError is { } e ? Task.FromException<UlRepairPlan>(e) : Task.FromResult(UlPlan(root));

    public Task<UlRepairResult> RepairUlAsync(UlRepairPlan plan, IReadOnlyList<UlChoice> choices, CancellationToken ct)
    {
        if (UlRepairError is { } e) return Task.FromException<UlRepairResult>(e);
        UlRepairs.Add((plan, choices));
        OrphanParts.Clear();
        return Task.FromResult(new UlRepairResult(choices.Count, Path.Combine(plan.Root, "PS2KIT", "ul", "20261217-101500")));
    }

    public UlUndoInfo? LatestUlRepair(string root) => UlUndo;

    public UlUndoResult UlUndoResult { get; set; } = new(false, null);

    public UlUndoResult UndoUlRepair(string root, UlUndoInfo info)
    {
        if (UlUndoError is { } e) throw e;
        UlUndos.Add(info);
        UlUndo = null;
        return UlUndoResult;
    }

    public bool UlRepairInterrupted { get; set; }

    /// <summary>What "Apagar sobras…" would delete; null: every orphan part (no whole game among them).</summary>
    public UlOrphanPlan? OrphanPlan { get; set; }

    public UlOrphanPlan PlanOrphanUlDelete(string root) =>
        OrphanPlan ?? new UlOrphanPlan(OrphanParts.ToList(), [], [], UlRepairInterrupted);

    public int DeleteOrphanUlParts(string root)
    {
        OrphanDeletes.Add(root);
        var n = OrphanParts.Count;
        OrphanParts.Clear();
        return n;
    }

    /// <summary>Packages of the folder left out quietly (no PS2 ISO inside), as the next reading reports them.</summary>
    public int SkippedPackages { get; set; }

    public async Task<PreparedGames> PrepareAsync(IEnumerable<string> paths, DriveTarget target, bool oldOpl, bool zso, CancellationToken ct)
    {
        PrepareOldOpl.Add(oldOpl);
        PreparePaths.Add(paths.ToList());
        PrepareZso.Add(zso);
        PrepareTokens.Add(ct);
        if (PrepareGate is { } gate) await gate.Task.WaitAsync(ct);
        return new PreparedGames(ToPrepare.Select(p => p with { OldOpl = oldOpl, Zso = zso }).ToList(), SkippedPackages);
    }

    // ---- ISO <-> ZSO conversion

    /// <summary>Why a game cannot be converted (null: it can); by default everything can.</summary>
    public Func<InstalledGame, string?> WhyCannotConvertFor { get; set; } = _ => null;

    /// <summary>Converts one game; the default swaps the extension in <see cref="OnDrive"/> and answers at once.</summary>
    public Func<InstalledGame, CancellationToken, Task<ConvertResult>>? OnConvert { get; set; }

    public List<InstalledGame> Converted { get; } = new();

    public string? WhyCannotConvert(DriveTarget target, InstalledGame game) => WhyCannotConvertFor(game);

    public StickConversion PlanConversion(DriveTarget target, InstalledGame game) =>
        new(game, !game.Path.EndsWith(".zso", StringComparison.OrdinalIgnoreCase), game.SizeBytes, WhyCannotConvertFor(game), null);

    public async Task<ConvertResult> ConvertAsync(DriveTarget target, InstalledGame game, IProgress<CopyProgress> progress,
        CancellationToken ct)
    {
        Converted.Add(game);
        if (OnConvert is { } custom) return await custom(game, ct);
        if (game.Storage == GameStorage.Ul)
        {
            // A split game goes back to one ISO in DVD/, named with its code.
            var iso = game with
            {
                Storage = GameStorage.IsoDvd,
                Path = Path.Combine(Path.GetDirectoryName(game.Path)!, "DVD", $"{game.Code?.Value}.{game.Title}.iso"),
            };
            var at = OnDrive.IndexOf(game);
            if (at >= 0) OnDrive[at] = iso;
            return new ConvertResult(iso.Path, null);
        }
        var ext = Path.GetExtension(game.Path).Equals(".iso", StringComparison.OrdinalIgnoreCase) ? ".zso" : ".iso";
        var moved = game with { Path = Path.ChangeExtension(game.Path, ext) };
        var i = OnDrive.IndexOf(game);
        if (i >= 0) OnDrive[i] = moved;
        return new ConvertResult(moved.Path, null);
    }

    /// <summary>Runs inside every Add (reports progress, waits…) before it is recorded.</summary>
    public Func<PendingGame, IProgress<CopyProgress>, CancellationToken, Task>? OnAdd { get; set; }

    public Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, ISet<ArtType> enabledArt,
        IProgress<CopyProgress> progress, CancellationToken ct)
    {
        if (OnAdd is { } hook) return AddWithHookAsync(hook, game, target, enabledArt, progress, ct);
        if (AddGate is { } gate) return GatedAddAsync(gate, game, target, enabledArt, ct);
        if (FailWith(game) is { } e) return Task.FromException<GameAddResult>(e);
        Added.Add((game, enabledArt));
        return Task.FromResult(new GameAddResult(Path.Combine(target.Root, "DVD", "x.iso"), Art, Warning));
    }

    private async Task<GameAddResult> AddWithHookAsync(Func<PendingGame, IProgress<CopyProgress>, CancellationToken, Task> hook, PendingGame game,
        DriveTarget target, ISet<ArtType> enabledArt, IProgress<CopyProgress> progress, CancellationToken ct)
    {
        await hook(game, progress, ct);
        Added.Add((game, enabledArt));
        return new GameAddResult(Path.Combine(target.Root, "DVD", "x.iso"), Art, Warning);
    }

    private async Task<GameAddResult> GatedAddAsync(TaskCompletionSource gate, PendingGame game, DriveTarget target,
        ISet<ArtType> enabledArt, CancellationToken ct)
    {
        await gate.Task.WaitAsync(ct);
        Added.Add((game, enabledArt));
        return new GameAddResult(Path.Combine(target.Root, "DVD", "x.iso"), Art, Warning);
    }

    // ---- network library (stage 12) ----

    /// <summary>Games that cannot get a second name in the network library (another disk): adding them needs the yes to copy.</summary>
    public Func<PendingGame, bool> MustCopy { get; set; } = _ => false;

    /// <summary>The yes to copy given to each add, in order.</summary>
    public List<bool> CopyAllowed { get; } = new();

    /// <summary>What the original of a game in the network library is, as the delete question tells.</summary>
    public PS2Kit.Core.Sharing.LinkState? LinkState { get; set; }

    public bool MustCopyToLibrary(PendingGame game, DriveTarget target) => MustCopy(game);

    public PS2Kit.Core.Sharing.LinkState? LinkStateOf(string root, InstalledGame game) => LinkState;

    public Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, ISet<ArtType> enabledArt,
        IProgress<CopyProgress> progress, CancellationToken ct, bool copyAllowed)
    {
        CopyAllowed.Add(copyAllowed);
        return AddAsync(game, target, enabledArt, progress, ct);
    }

    /// <summary>The title base: code → title.</summary>
    public Dictionary<string, string> Titles { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>When set, <see cref="TitlesAsync"/> fails with it (as when the base cannot be downloaded).</summary>
    public Exception? TitlesError { get; set; }

    public Task<ITitleLookup> TitlesAsync(CancellationToken ct) =>
        TitlesError is { } e ? Task.FromException<ITitleLookup>(e) : Task.FromResult<ITitleLookup>(new DictionaryTitles(Titles));

    private sealed class DictionaryTitles(Dictionary<string, string> titles) : ITitleLookup
    {
        public string? Find(GameCode code) => titles.GetValueOrDefault(code.Value);
    }

    public List<(InstalledGame Game, string FinalName)> Renames { get; } = new();

    /// <summary>When set, <see cref="Rename"/> throws it (for example a <see cref="StickEditException"/>) and changes nothing.</summary>
    public Exception? RenameError { get; set; }

    /// <summary>When set, throws what it returns for that game (null renames it); lets a test fail only some renames.</summary>
    public Func<InstalledGame, Exception?>? RenameErrorFor { get; set; }

    /// <summary>Records the rename and replaces the game in <see cref="OnDrive"/>, so the next scan sees the new name.</summary>
    public void Rename(string root, InstalledGame game, string finalName)
    {
        if (RenameError is { } e) throw e;
        if (RenameErrorFor?.Invoke(game) is { } e2) throw e2;
        Renames.Add((game, finalName));
        var renamed = game.Storage == GameStorage.Ul
            ? game with { Title = finalName }
            : game with
            {
                Path = Path.Combine(Path.GetDirectoryName(game.Path) ?? "", finalName),
                Title = TitleOf(game, finalName),
            };
        var i = OnDrive.IndexOf(game);
        if (i >= 0) OnDrive[i] = renamed;
    }

    /// <summary>The title a scan would read from the file name: no extension, no leading <c>CODE.</c>.</summary>
    private static string TitleOf(InstalledGame game, string finalName)
    {
        var title = Path.GetFileNameWithoutExtension(finalName);
        return game.Code is { } c && title.StartsWith(c.Value + ".", StringComparison.OrdinalIgnoreCase)
            ? title[(c.Value.Length + 1)..]
            : title;
    }

    public List<(string Path, IReadOnlyList<InstalledGame> Games)> SavedLists { get; } = new();

    /// <summary>When set, <see cref="SaveList"/> throws it and saves nothing.</summary>
    public Exception? SaveListError { get; set; }

    public void SaveList(string path, IReadOnlyList<InstalledGame> games)
    {
        if (SaveListError is { } e) throw e;
        SavedLists.Add((path, games));
    }

    /// <summary>What <see cref="FindLeftovers"/> finds.</summary>
    public List<Leftover> LeftoversFound { get; } = new();

    public List<IReadOnlyList<InstalledGame>> LeftoverSearches { get; } = new();

    /// <summary>The chosen items of each <see cref="DeleteLeftovers"/> call.</summary>
    public List<IReadOnlyList<Leftover>> LeftoverDeletes { get; } = new();

    /// <summary>What <see cref="DeleteLeftovers"/> reports as not deleted.</summary>
    public List<string> LeftoverFailures { get; } = new();

    /// <summary>When set, <see cref="FindLeftovers"/> throws it.</summary>
    public Exception? FindLeftoversError { get; set; }

    /// <summary>When set, answers the n-th (0-based) <see cref="FindLeftovers"/> call instead of <see cref="LeftoversFound"/>.</summary>
    public Func<int, IReadOnlyList<Leftover>>? OnFindLeftovers { get; set; }

    public IReadOnlyList<Leftover> FindLeftovers(string root, IReadOnlyList<InstalledGame> games)
    {
        LeftoverSearches.Add(games);
        if (FindLeftoversError is { } e) throw e;
        if (OnFindLeftovers is { } f) return f(LeftoverSearches.Count - 1);
        return LeftoversFound.ToList();
    }

    public IReadOnlyList<string> DeleteLeftovers(string root, IReadOnlyList<Leftover> chosen)
    {
        LeftoverDeletes.Add(chosen);
        return LeftoverFailures.ToList();
    }

    /// <summary>The MD5 of the stick copy; the default answers at once. Gets the token so a test can hold and cancel it.</summary>
    public Func<InstalledGame, CancellationToken, Task<string>> OnHash { get; set; } = (_, _) => Task.FromResult("aaaa");

    /// <summary>The MD5 of a file of the library.</summary>
    public Func<string, CancellationToken, Task<string>> OnHashFile { get; set; } = (_, _) => Task.FromResult("aaaa");

    /// <summary>The library ISO found for a game (null: none).</summary>
    public string? LibraryMatch { get; set; }

    /// <summary>When set, <see cref="FindInLibraryAsync"/> throws it.</summary>
    public Exception? LibraryError { get; set; }

    public List<(GameCode Code, long Size)> LibraryLookups { get; } = new();
    public List<string> HashedFiles { get; } = new();

    public Task<string> HashAsync(string root, InstalledGame game, IProgress<double>? progress, CancellationToken ct) => OnHash(game, ct);

    public Task<string?> FindInLibraryAsync(string root, InstalledGame game, CancellationToken ct)
    {
        LibraryLookups.Add((game.Code!.Value, game.SizeBytes));
        if (LibraryError is { } e) throw e;
        return Task.FromResult(LibraryMatch);
    }

    public Task<string> HashFileAsync(string path, IProgress<double>? progress, CancellationToken ct)
    {
        HashedFiles.Add(path);
        return OnHashFile(path, ct);
    }

    // ---- Redump list

    /// <summary>The list kept by the program (null: never chosen).</summary>
    public PS2Kit.Core.Redump.RedumpList? SavedRedump { get; set; }

    /// <summary>When set, <see cref="LoadRedumpAsync"/> throws it.</summary>
    public Exception? RedumpLoadError { get; set; }

    /// <summary>What importing a chosen file gives; the default refuses it as not a list.</summary>
    public Func<string, PS2Kit.Core.Redump.RedumpList> OnImportRedump { get; set; } =
        _ => throw new PS2Kit.Core.Redump.RedumpListException(PS2Kit.Core.Redump.RedumpListException.NotAListText);

    public List<string> RedumpImports { get; } = new();

    /// <summary>Size of the disc image of the game on the stick.</summary>
    public long ImageSize { get; set; } = 4_700_000_000;

    public Task<PS2Kit.Core.Redump.RedumpList?> LoadRedumpAsync(CancellationToken ct) =>
        RedumpLoadError is { } e ? Task.FromException<PS2Kit.Core.Redump.RedumpList?>(e) : Task.FromResult(SavedRedump);

    /// <summary>What "Baixar a lista" gives; null: it fails as with no internet.</summary>
    public PS2Kit.Core.Redump.RedumpList? DownloadedRedump { get; set; }
    public int RedumpDownloads { get; private set; }

    public Task<PS2Kit.Core.Redump.RedumpList> DownloadRedumpAsync(CancellationToken ct)
    {
        RedumpDownloads++;
        if (DownloadedRedump is null) return Task.FromException<PS2Kit.Core.Redump.RedumpList>(new System.Net.Http.HttpRequestException("sem internet"));
        SavedRedump = DownloadedRedump;
        return Task.FromResult(DownloadedRedump);
    }

    public Task<PS2Kit.Core.Redump.RedumpList> ImportRedumpAsync(string path, CancellationToken ct)
    {
        RedumpImports.Add(path);
        try
        {
            var list = OnImportRedump(path);
            SavedRedump = list;
            return Task.FromResult(list);
        }
        catch (Exception e) { return Task.FromException<PS2Kit.Core.Redump.RedumpList>(e); }
    }

    public long ImageBytes(string root, InstalledGame game) => ImageSize;

    // ---- Game configuration (CFG / VMC / CHT)

    /// <summary>The settings on the "stick", by game code.</summary>
    public Dictionary<string, GameSettings> Configs { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The memory cards on the "stick".</summary>
    public List<VmcEntry> Vmcs { get; } = new();

    public int CheatCount { get; set; }
    public Exception? LoadConfigError { get; set; }
    public Exception? SaveConfigError { get; set; }
    public Exception? CreateVmcError { get; set; }
    public List<(string Root, GameCode Code, GameSettings Settings)> ConfigSaves { get; } = new();
    public List<(string Root, GameCode Code)> ConfigRemoves { get; } = new();
    public List<(string Name, int SizeMb)> VmcCreates { get; } = new();

    public GameConfigData LoadConfig(string root, GameCode code)
    {
        if (LoadConfigError is { } e) throw e;
        return new GameConfigData(Configs.GetValueOrDefault(code.Value) ?? new GameSettings(), Vmcs.ToList(), CheatCount, false,
            Configs.ContainsKey(code.Value));
    }

    public void SaveConfig(string root, GameCode code, GameSettings s)
    {
        if (SaveConfigError is { } e) throw e;
        ConfigSaves.Add((root, code, s));
        Configs[code.Value] = s;
        SetHasConfig(code, true);
    }

    public void RemoveConfig(string root, GameCode code)
    {
        ConfigRemoves.Add((root, code));
        Configs.Remove(code.Value);
        SetHasConfig(code, false);
    }

    // ---- PS1 game configuration (CHEATS.TXT)

    /// <summary>What "Configurar…" reads for a PS1 game, by title; missing = no file.</summary>
    public Dictionary<string, Ps1Config> Ps1Configs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Exception? LoadPs1ConfigError { get; set; }
    public Exception? SavePs1ConfigError { get; set; }
    public List<(string Root, InstalledGame Game, Ps1Settings Settings)> Ps1ConfigSaves { get; } = new();

    // ---- Correções prontas de PS1 (stage 16): the real Core on the fake stick of the test, unless a test sets otherwise.

    public string? Ps1FixesFolder { get; set; }
    public List<string?> SavedPs1FixesFolders { get; } = new();
    public Ps1FixTable Ps1FixTable { get; set; } = Ps1FixTable.Empty;
    public Ps1FixStore Ps1FixStore { get; set; } = new(_ => long.MaxValue);
    public List<(string Root, InstalledGame Game, Ps1FixPlan Plan)> Ps1FixApplies { get; } = new();
    public int Ps1FixUndos { get; private set; }

    public string? LoadPs1FixesFolder() => Ps1FixesFolder;

    public void SavePs1FixesFolder(string? folder)
    {
        Ps1FixesFolder = folder;
        SavedPs1FixesFolders.Add(folder);
    }

    public Ps1FixPack ReadPs1FixPack(string folder, CancellationToken ct) => new Ps1FixPackReader().Read(folder, ct);

    public Ps1FixMatches MatchPs1Fixes(Ps1FixPack pack, InstalledGame game) => Ps1FixMatcher.Match(pack, game.Code, game.Title, Ps1FixTable);

    public Ps1FixStatus Ps1FixStatus(string root, InstalledGame game) => Ps1FixStore.Status(root, game);

    public Ps1FixPlan PlanPs1Fix(string root, InstalledGame game, Ps1FixMatch match) => Ps1FixStore.Plan(root, game, match);

    public void ApplyPs1Fix(string root, InstalledGame game, Ps1FixPlan plan, CancellationToken ct)
    {
        Ps1FixApplies.Add((root, game, plan));
        Ps1FixStore.Apply(root, game, plan, ct);
    }

    public IReadOnlyList<string> UndoPs1Fix(string root, InstalledGame game)
    {
        Ps1FixUndos++;
        return Ps1FixStore.Undo(root, game);
    }

    public Ps1Config LoadPs1Config(string root, InstalledGame game)
    {
        if (LoadPs1ConfigError is { } e) throw e;
        return Ps1Configs.GetValueOrDefault(game.Title) ?? new Ps1Config(Ps1Settings.Empty, false, false, false);
    }

    public void SavePs1Config(string root, InstalledGame game, Ps1Settings settings)
    {
        if (SavePs1ConfigError is { } e) throw e;
        Ps1ConfigSaves.Add((root, game, settings));
        Ps1Configs[game.Title] = new Ps1Config(settings, false, false, false);
        var has = Ps1CheatsFile.Build(settings).Length > 0;
        for (var i = 0; i < OnDrive.Count; i++)
            if (OnDrive[i].Path == game.Path) OnDrive[i] = OnDrive[i] with { HasConfig = has };
    }

    private void SetHasConfig(GameCode code, bool has)
    {
        for (var i = 0; i < OnDrive.Count; i++)
            if (OnDrive[i].Code is { } c && c.Value == code.Value) OnDrive[i] = OnDrive[i] with { HasConfig = has };
    }

    public Task<VmcEntry> CreateVmcAsync(string root, string name, int sizeMb, CancellationToken ct)
    {
        VmcCreates.Add((name, sizeMb));
        if (CreateVmcError is { } e) return Task.FromException<VmcEntry>(e);
        var entry = new VmcEntry(name, sizeMb, true, false);
        Vmcs.Add(entry);
        return Task.FromResult(entry);
    }

    public bool HasWideCheats { get; set; }
    public string WideCheatSource => "github.com/teste/cheats";
    public Func<CancellationToken, Task<WideCheatAnswer>> OnFindWide { get; set; } =
        _ => Task.FromResult(new WideCheatAnswer(WideCheatStatus.NotInBase));
    public Task<WideCheatAnswer> FindWideCheatAsync(InstalledGame game, CancellationToken ct) => OnFindWide(ct);

    public CheatParse CheatsOnStick { get; set; } = new([], 0);
    public List<(GameCode Code, string Title, IReadOnlyList<Cheat> Cheats)> CheatSaves { get; } = new();
    public List<GameCode> OldConfigs { get; } = new();
    public List<IReadOnlyList<GameCode>> Upgrades { get; } = new();

    public CheatParse LoadCheats(string root, GameCode code) => CheatsOnStick;

    public Exception? SaveCheatsError { get; set; }

    public void SaveCheats(string root, GameCode code, string title, IReadOnlyList<Cheat> cheats)
    {
        if (SaveCheatsError is { } e) throw e;
        CheatSaves.Add((code, title, cheats));
    }

    public Exception? FindOldConfigsError { get; set; }

    public IReadOnlyList<GameCode> FindOldConfigs(string root)
    {
        if (FindOldConfigsError is { } e) throw e;
        return OldConfigs.ToList();
    }

    public int UpgradeConfigs(string root, IReadOnlyList<GameCode> codes)
    {
        Upgrades.Add(codes);
        OldConfigs.RemoveAll(c => codes.Contains(c));
        return codes.Count;
    }

    public List<(InstalledGame Game, string Title)> Ps1Renames { get; } = new();

    /// <summary>When set, <see cref="RenamePs1"/> throws it (for example a <see cref="StickEditException"/>) and changes nothing.</summary>
    public Exception? RenamePs1Error { get; set; }

    /// <summary>Records the title and replaces the game in <see cref="OnDrive"/>, so the next scan shows it.</summary>
    public void RenamePs1(string root, InstalledGame game, string title)
    {
        if (RenamePs1Error is { } e) throw e;
        Ps1Renames.Add((game, title));
        var i = OnDrive.IndexOf(game);
        if (i >= 0) OnDrive[i] = game with { Title = title };
    }

    public List<(InstalledGame Game, IReadOnlyList<InstalledGame> All)> Plans { get; } = new();

    /// <summary>Builds the plan; the default deletes the game's own file.</summary>
    public Func<InstalledGame, DeletePlan>? PlanFor { get; set; }

    public DeletePlan PlanDelete(string root, InstalledGame game, IReadOnlyList<InstalledGame> all)
    {
        Plans.Add((game, all));
        return PlanFor?.Invoke(game) ?? new DeletePlan(game, [game.Path], [], [], null);
    }

    public List<DeletePlan> Deletes { get; } = new();

    /// <summary>What <see cref="Delete"/> reports as not deleted; the game still leaves <see cref="OnDrive"/> when empty.</summary>
    public List<string> DeleteFailures { get; } = new();

    /// <summary>Runs while the game is being deleted (off the UI thread).</summary>
    public Action? OnDelete { get; set; }

    public IReadOnlyList<string> Delete(string root, DeletePlan plan)
    {
        OnDelete?.Invoke();
        Deletes.Add(plan);
        if (DeleteFailures.Count == 0) OnDrive.Remove(plan.Game);
        return DeleteFailures.ToList();
    }

    public List<(string Root, IReadOnlyList<InstalledGame> Games)> Fills { get; } = new();
    public ArtFillReport FillReport { get; set; } = new(0, []);

    /// <summary>When set, the art filling waits for it (honouring the token), so a test can act while it runs.</summary>
    public TaskCompletionSource? FillGate { get; set; }

    /// <summary>When set, the art filling throws it (an unexpected failure, not a cancellation).</summary>
    public Exception? FillError { get; set; }

    public async Task<ArtFillReport> FillArtAsync(string root, IReadOnlyList<InstalledGame> games, IProgress<ArtFillProgress>? progress,
        CancellationToken ct)
    {
        Fills.Add((root, games));
        for (var i = 0; i < games.Count; i++) progress?.Report(new ArtFillProgress(i + 1, games.Count, games[i].Title));
        if (FillGate is { } gate) await gate.Task.WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (FillError is { } error) throw error;
        return FillReport;
    }
}

/// <summary>The CD/DVD readers of the test: never the real ones.</summary>
public sealed class FakeOpticalDrives : IOpticalDriveService
{
    public List<OpticalDrive> Drives { get; } = new();
    public IReadOnlyList<OpticalDrive> List() => Drives.ToList();
}

public sealed class FakeDriveService : IDriveService
{
    public List<DriveChoice> Drives { get; } = new();
    public Dictionary<string, DriveTarget> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> WithUlCfg { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Replaces the reading (it runs off the UI thread), to make it slow or fail.</summary>
    public Func<IReadOnlyList<DriveChoice>>? OnGetDrives { get; set; }

    public IReadOnlyList<DriveChoice> GetDrives() => OnGetDrives?.Invoke() ?? Drives.ToList();

    public DriveTarget GetTarget(string root) =>
        Targets.TryGetValue(root, out var t) ? t : throw new IOException("A unidade não está pronta.");

    public bool HasUlCfg(string root) => WithUlCfg.Contains(root);
}

public sealed class FakeAppsBackend : IAppsBackend
{
    public IReadOnlyList<AppRecipe> Catalog { get; set; } = [];
    public AppsSnapshot Snapshot { get; set; } = new([], [], null);
    public bool KitPresent { get; set; }

    /// <summary>When set, every writing call throws it before recording anything.</summary>
    public Exception? Error { get; set; }

    public string InstallText { get; set; } = "Instalei o Open PS2 Loader (04/12/2026) no pendrive.";

    /// <summary>When set, a reading throws it.</summary>
    public Exception? ReadError { get; set; }

    /// <summary>When set, a reading waits for it.</summary>
    public TaskCompletionSource? ReadGate { get; set; }

    /// <summary>When set, an install waits for it (after being recorded).</summary>
    public TaskCompletionSource? InstallGate { get; set; }

    public List<(string Root, bool CheckOnline, bool Force)> Reads { get; } = new();
    public List<(string Root, string AppId, bool WithLanguage)> Installs { get; } = new();
    public List<(string Root, string Path, string Name)> Locals { get; } = new();
    public List<(string Root, StickApp App)> Removes { get; } = new();
    public List<string> Kits { get; } = new();

    public int Writes => Installs.Count + Locals.Count + Removes.Count + Kits.Count;

    public async Task<AppsSnapshot> ReadAsync(string root, bool checkOnline, bool force, CancellationToken ct)
    {
        Reads.Add((root, checkOnline, force));
        if (ReadError is { } error) throw error;
        if (ReadGate is { } gate) await gate.Task;
        return Snapshot;
    }

    /// <summary>Fractions an install reports (before waiting for <see cref="InstallGate"/>).</summary>
    public List<double> InstallReports { get; } = new();

    /// <summary>When set, an install or a kit throws it (before recording anything) unless the newest was allowed for that call.</summary>
    public PS2Kit.Core.Apps.TestedGoneException? TestedGone { get; set; }

    /// <summary>How many installs and kits ran with the newest allowed (the user's "yes").</summary>
    public int NewestAllowed { get; private set; }

    /// <summary>How many installs and kits were asked for, refused ones included.</summary>
    public int Attempts { get; private set; }

    public async Task<string> InstallAsync(string root, string appId, bool withLanguage, IProgress<double>? progress, CancellationToken ct,
        bool newestIfTestedGone = false)
    {
        Attempts++;
        if (Error is { } e) throw e;
        if (TestedGone is { } gone && !newestIfTestedGone) throw gone;
        if (newestIfTestedGone) NewestAllowed++;
        Installs.Add((root, appId, withLanguage));
        foreach (var fraction in InstallReports) progress?.Report(fraction);
        if (InstallGate is { } gate) await gate.Task.WaitAsync(ct);
        return InstallText;
    }

    /// <summary>When set, an install of a local app waits for it (after being recorded).</summary>
    public TaskCompletionSource? LocalGate { get; set; }

    public async Task<string> InstallLocalAsync(string root, string elfPath, string name, CancellationToken ct)
    {
        if (Error is { } e) throw e;
        Locals.Add((root, elfPath, name));
        if (LocalGate is { } gate) await gate.Task;
        return $"Instalei o {name} no pendrive.";
    }

    public void Remove(string root, StickApp app)
    {
        if (Error is { } e) throw e;
        Removes.Add((root, app));
    }

    public Task<string> BuildKitAsync(string root, IProgress<double>? progress, CancellationToken ct, bool newestIfTestedGone = false)
    {
        Attempts++;
        if (Error is { } e) throw e;
        if (TestedGone is { } gone && !newestIfTestedGone) throw gone;
        if (newestIfTestedGone) NewestAllowed++;
        Kits.Add(root);
        return Task.FromResult("Kit do OPL gravado na pasta KIT-OPL do pendrive.");
    }

    public bool KitExists(string root) => KitPresent;

    /// <summary>What <see cref="FindLeftover"/> answers (null: no folder left in the root).</summary>
    public LeftoverFound? Leftover { get; set; }

    /// <summary>When set, deleting the leftover folder throws it before recording anything.</summary>
    public Exception? LeftoverError { get; set; }

    public List<(string Root, string AppId)> LeftoverLookups { get; } = new();
    public List<(string Root, string AppId)> LeftoversRemoved { get; } = new();

    public LeftoverFound? FindLeftover(string root, string appId)
    {
        LeftoverLookups.Add((root, appId));
        return Leftover;
    }

    public void RemoveLeftover(string root, string appId)
    {
        if (LeftoverError is { } e) throw e;
        LeftoversRemoved.Add((root, appId));
    }
}

public static class Sample
{
    public static readonly GameCode Code = new("SLUS_203.12");

    public static DiscInfo Disc(string code = "SLUS_203.12", long size = 1_000_000_000, DiscMedia media = DiscMedia.DVD) =>
        new(new GameCode(code), media, size, true, @"C:\isos\" + code + ".iso");

    public static PendingGame Pending(string title = "Final Fantasy X", string code = "SLUS_203.12", string? problem = null,
        bool duplicate = false, long size = 1_000_000_000)
    {
        var disc = Disc(code, size);
        return new PendingGame(disc.IsoPath, disc, title, DiscMedia.DVD, CopyMode.WholeIso, problem, duplicate ? disc.Code : null);
    }

    public static PendingGame Broken(string title = "Arquivo ruim") =>
        new(@"C:\isos\ruim.iso", null, title, DiscMedia.DVD, CopyMode.WholeIso, "Este arquivo não é uma ISO.", null);
}
