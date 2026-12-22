using PS2Kit.App.Services;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Settings;

namespace PS2Kit.App.Tests.Fakes;

/// <summary>
/// The backend of the "Atualizar pendrive" screen for ViewModel tests: answers what it is told and records every call.
/// Nothing here touches a disk, a volume or the network.
/// </summary>
public sealed class FakeClientBackend : IClientBackend
{
    public AppSettings Settings { get; set; } = new(null);
    public List<AppSettings> Saved { get; } = [];

    /// <summary>What <see cref="ReadAsync"/> answers; when null, <see cref="ReadError"/> (or an IOException) is thrown.</summary>
    public StickReading? Reading { get; set; }
    public Exception? ReadError { get; set; }
    public TaskCompletionSource? ReadGate { get; set; }
    public List<string> Reads { get; } = [];

    public IReadOnlyList<LibraryGame> Library { get; set; } = [];
    public Exception? LibraryError { get; set; }
    public TaskCompletionSource? LibraryGate { get; set; }

    /// <summary>Reported to the progress of a library load before it waits for <see cref="LibraryGate"/>.</summary>
    public (int Done, int Total)? LibraryProgress { get; set; }
    public List<string> LibraryLoads { get; } = [];

    public IReadOnlyList<BackupDrive> BackupDrives { get; set; } = [];
    public List<(string StickRoot, long NeededBytes, long LargestFileBytes)> BackupDriveRequests { get; } = [];

    public StickDisk Disk { get; set; } = new(null, "Nenhum disco nos testes.");
    public List<string> DiskRequests { get; } = [];

    /// <summary>What <see cref="FormatStep"/> hands back (the same instance every time).</summary>
    public FakeFormatStepApp Step { get; set; } = new();
    public List<(DiskChoice Disk, ProfileId Profile)> FormatSteps { get; } = [];

    public JobState? Pending { get; set; }

    /// <summary>What a start or a resume ends with; <see cref="JobError"/> is thrown instead when set.</summary>
    public JobOutcome Outcome { get; set; } = new JobOutcome.Finished(new JobReport([], [], [], [], null));
    public Exception? JobError { get; set; }
    public TaskCompletionSource? JobGate { get; set; }

    /// <summary>Reported to the progress of a start or a resume before it ends.</summary>
    public JobProgress? ProgressToReport { get; set; }

    /// <summary>When true, a start or a resume runs the format step it was handed (before <see cref="JobGate"/>), as the real job does.</summary>
    public bool CallsFormat { get; set; }
    public List<FormatStepOutcome> FormatResults { get; } = [];
    public List<(ClientPlan Plan, string? BackupRoot, IFormatStep? Format)> Starts { get; } = [];
    public List<(string StickRoot, IFormatStep? Format)> Resumes { get; } = [];
    public CancellationToken JobToken { get; private set; }
    public int Discards { get; private set; }

    /// <summary>Thrown by <see cref="Discard"/> when set (the job then stays).</summary>
    public Exception? DiscardError { get; set; }

    /// <summary>The thread <see cref="Discard"/> ran on.</summary>
    public int DiscardThread { get; private set; }

    /// <summary>What <see cref="UnreadableJob"/> answers.</summary>
    public UnreadableJob? Unreadable { get; set; }

    public IReadOnlyList<BackupEntry> Cleanup { get; set; } = [];
    public int CleanupRequests { get; private set; }
    public BackupCleanupResult CleanupResult { get; set; } = new(0, 0, []);
    public List<IReadOnlyList<BackupEntry>> Deleted { get; } = [];

    /// <summary>What <see cref="PlanLibraryNamesAsync"/> answers; the gate holds it before the answer.</summary>
    public LibraryNamePlan LibraryPlan { get; set; } = new([], []);
    public TaskCompletionSource? PlanGate { get; set; }
    public Exception? PlanError { get; set; }
    public List<string> PlanRequests { get; } = [];

    public LibraryRenameReport RenameReport { get; set; } = new([], []);
    public List<(string Folder, IReadOnlyList<LibraryRename> Chosen)> RenameCalls { get; } = [];

    public LibraryRenameReport UndoReport { get; set; } = new([], []);
    public List<string> UndoCalls { get; } = [];
    public int UndoCountValue { get; set; }

    public async Task<LibraryNamePlan> PlanLibraryNamesAsync(string folder, CancellationToken ct)
    {
        PlanRequests.Add(folder);
        if (PlanGate is { } gate) await gate.Task.WaitAsync(ct);
        return PlanError is { } e ? throw e : LibraryPlan;
    }

    public Task<LibraryRenameReport> RenameLibraryAsync(string folder, IReadOnlyList<LibraryRename> chosen, CancellationToken ct)
    {
        RenameCalls.Add((folder, chosen));
        return Task.FromResult(RenameReport);
    }

    public int LibraryUndoCount(string folder) => UndoCountValue;

    public bool OtherUndo { get; set; }
    public bool LibraryHasOtherUndo(string folder) => OtherUndo;

    public Task<LibraryRenameReport> UndoLibraryRenamesAsync(string folder, CancellationToken ct)
    {
        UndoCalls.Add(folder);
        return Task.FromResult(UndoReport);
    }

    // ---- Converter ZSO do acervo ----

    public int ZsoCount { get; set; }
    public IReadOnlyList<LibraryZso> ZsoPlan { get; set; } = [];
    public Exception? ZsoPlanError { get; set; }
    public List<string> ZsoPlanRequests { get; } = [];
    public long ZsoFreeBytes { get; set; } = 100L * 1024 * 1024 * 1024;

    /// <summary>What a conversion answers. A cancelled one (through <see cref="ZsoGate"/>) answers with <c>Cancelled</c>, as the Core does.</summary>
    public ZsoConvertReport ZsoReport { get; set; } = new([], [], false);
    public TaskCompletionSource? ZsoGate { get; set; }
    public ZsoConvertProgress? ZsoProgressToReport { get; set; }
    public CancellationToken ZsoToken { get; private set; }
    public List<(string Folder, IReadOnlyList<LibraryZso> Chosen)> ZsoConverts { get; } = [];

    public List<IReadOnlyList<ZsoConversion>> ZsoRecycles { get; } = [];
    public IReadOnlyList<string> ZsoRecycleFailures { get; set; } = [];

    public int ZsoUndoCountValue { get; set; }
    public ZsoUndoReport ZsoUndo { get; set; } = new(0, []);
    public List<string> ZsoUndoCalls { get; } = [];

    public IReadOnlyList<string> ZsoLeftovers { get; set; } = [];

    /// <summary>When true, deleting leftovers deletes none (they stay listed).</summary>
    public bool ZsoLeftoversStay { get; set; }
    public int ZsoLeftoverDeletes { get; private set; }

    /// <summary>When set, answers the count instead of <see cref="ZsoCount"/> (it may block, to test a slow disk).</summary>
    public Func<int>? ZsoCounter { get; set; }

    public int LibraryZsoCount(string folder) => ZsoCounter?.Invoke() ?? ZsoCount;

    // ---- Conferir as cópias do acervo
    public List<LibraryCopySum> CopySums { get; set; } = [];
    public LibraryCopyReport? CopyReport { get; set; }
    public List<string> CopyChecks { get; } = new();
    /// <summary>When set, the round waits for it (to test the progress and Cancelar).</summary>
    public TaskCompletionSource? CopyGate { get; set; }
    public PS2Kit.Core.Redump.RedumpList? Redump { get; set; }
    public Exception? RedumpError { get; set; }
    public List<string> RedumpImports { get; } = new();
    public PS2Kit.Core.Redump.RedumpList? RedumpImported { get; set; }

    public async Task<LibraryCopyReport> CheckLibraryCopiesAsync(string folder, IProgress<LibraryCopyProgress>? progress, CancellationToken ct)
    {
        CopyChecks.Add(folder);
        progress?.Report(new LibraryCopyProgress(1, 2, "Jogo", 0.5));
        if (CopyGate is { } gate) await gate.Task.WaitAsync(ct).ContinueWith(_ => { });
        if (ct.IsCancellationRequested) return new LibraryCopyReport(CopySums, 0, [], true);
        return CopyReport ?? new LibraryCopyReport(CopySums, CopySums.Count, [], false);
    }

    public IReadOnlyList<LibraryCopySum> KnownLibraryCopies(IReadOnlyList<LibraryGame> games) =>
        CopySums.Where(s => games.Any(g => string.Equals(g.Path, s.Path, StringComparison.OrdinalIgnoreCase))).ToList();

    // The PS1 folder and its list (a second list, kept apart from the PS2 one).
    public List<LibraryCopySum> Ps1CopySums { get; set; } = [];
    public List<Ps1CopyState> Ps1CopyStates { get; set; } = [];
    public List<string> Ps1CopyChecks { get; } = new();
    public PS2Kit.Core.Redump.RedumpList? Ps1List { get; set; }
    public PS2Kit.Core.Redump.RedumpList? Ps1Downloaded { get; set; }
    /// <summary>The list a download gives (PS2); null: the download fails as with no internet.</summary>
    public PS2Kit.Core.Redump.RedumpList? Downloaded { get; set; }
    public List<string> RomListDownloads { get; } = new();

    public async Task<LibraryCopyReport> CheckPs1CopiesAsync(string folder, IProgress<LibraryCopyProgress>? progress, CancellationToken ct)
    {
        Ps1CopyChecks.Add(folder);
        await Task.Yield();
        return new LibraryCopyReport(Ps1CopySums, Ps1CopySums.Count, [], ct.IsCancellationRequested);
    }

    public IReadOnlyList<Ps1CopyState> KnownPs1Copies(IReadOnlyList<Ps1Game> games) => Ps1CopyStates;

    public PS2Kit.Core.Redump.RedumpList? LoadRomList(PS2Kit.Core.Redump.RomListKind kind) =>
        kind == PS2Kit.Core.Redump.RomListKind.Ps1 ? Ps1List : RedumpError is { } e ? throw e : Redump;

    public PS2Kit.Core.Redump.RedumpList ImportRomList(PS2Kit.Core.Redump.RomListKind kind, string path)
    {
        RedumpImports.Add(path);
        if (RedumpError is { } e) throw e;
        if (kind == PS2Kit.Core.Redump.RomListKind.Ps1) return Ps1List = RedumpImported ?? throw new InvalidOperationException("RedumpImported not set");
        return Redump = RedumpImported ?? throw new InvalidOperationException("RedumpImported not set");
    }

    public async Task<PS2Kit.Core.Redump.RedumpList> DownloadRomListAsync(PS2Kit.Core.Redump.RomListKind kind, CancellationToken ct)
    {
        RomListDownloads.Add(kind.Key);
        await Task.Yield();
        if (kind == PS2Kit.Core.Redump.RomListKind.Ps1)
            return Ps1List = Ps1Downloaded ?? throw new System.Net.Http.HttpRequestException("sem internet");
        return Redump = Downloaded ?? throw new System.Net.Http.HttpRequestException("sem internet");
    }

    public long LibraryFreeBytes(string folder) => ZsoFreeBytes;

    public Task<IReadOnlyList<LibraryZso>> PlanLibraryZsosAsync(string folder, CancellationToken ct)
    {
        ZsoPlanRequests.Add(folder);
        return ZsoPlanError is { } e ? Task.FromException<IReadOnlyList<LibraryZso>>(e) : Task.FromResult(ZsoPlan);
    }

    public async Task<ZsoConvertReport> ConvertLibraryZsosAsync(string folder, IReadOnlyList<LibraryZso> chosen,
        IProgress<ZsoConvertProgress> p, CancellationToken ct)
    {
        ZsoConverts.Add((folder, chosen));
        ZsoToken = ct;
        if (ZsoProgressToReport is { } shown) p.Report(shown);
        if (ZsoGate is { } gate)
        {
            try { await gate.Task.WaitAsync(ct); }
            catch (OperationCanceledException) { return ZsoReport with { Cancelled = true }; }
        }
        return ZsoReport;
    }

    public IReadOnlyList<string> RecycleLibraryZsos(string folder, IReadOnlyList<ZsoConversion> done)
    {
        ZsoRecycles.Add(done);
        return ZsoRecycleFailures;
    }

    public int LibraryZsoUndoCount(string folder) => ZsoUndoCountValue;

    public bool ZsoOtherUndo { get; set; }
    public bool LibraryZsoHasOtherUndo(string folder) => ZsoOtherUndo;

    public Task<ZsoUndoReport> UndoLibraryZsosAsync(string folder, CancellationToken ct)
    {
        ZsoUndoCalls.Add(folder);
        return Task.FromResult(ZsoUndo);
    }

    public IReadOnlyList<string> LibraryZsoLeftovers(string folder) => ZsoLeftovers;

    public int DeleteLibraryZsoLeftovers(string folder)
    {
        ZsoLeftoverDeletes++;
        if (ZsoLeftoversStay) return 0;
        var n = ZsoLeftovers.Count;
        ZsoLeftovers = [];
        return n;
    }

    public AppSettings LoadSettings() => Settings;

    /// <summary>When set, saving the settings fails with it (a read-only data folder).</summary>
    public Exception? SaveFails { get; set; }

    public void SaveSettings(AppSettings s)
    {
        if (SaveFails is { } fail) throw fail;
        Saved.Add(s);
        Settings = s;
    }

    public async Task<StickReading> ReadAsync(string root, CancellationToken ct)
    {
        Reads.Add(root);
        if (ReadGate is { } gate) await gate.Task.WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        return Reading ?? throw (ReadError ?? new IOException("A unidade não está pronta. Confira se o pendrive está conectado e tente de novo."));
    }

    /// <summary>What <see cref="TitlesAsync"/> answers; <see cref="TitlesError"/> is thrown instead when set.</summary>
    public ITitleLookup? Titles { get; set; }
    public Exception? TitlesError { get; set; }
    public int TitleLoads { get; private set; }

    public Task<ITitleLookup> TitlesAsync(CancellationToken ct)
    {
        TitleLoads++;
        if (TitlesError is { } e) throw e;
        return Task.FromResult(Titles ?? new NoTitleLookup());
    }

    private sealed class NoTitleLookup : ITitleLookup
    {
        public string? Find(GameCode code) => null;
    }

    public async Task<IReadOnlyList<LibraryGame>> LoadLibraryAsync(string folder, IProgress<(int Done, int Total)> p, CancellationToken ct)
    {
        LibraryLoads.Add(folder);
        if (LibraryProgress is { } shown) p.Report(shown);
        if (LibraryGate is { } gate) await gate.Task.WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (LibraryError is { } e) throw e;
        p.Report((Library.Count, Library.Count));
        return Library;
    }

    public IReadOnlyList<Ps1Game> Ps1Library { get; set; } = [];
    public Exception? Ps1LibraryError { get; set; }
    public List<string> Ps1Loads { get; } = [];

    public Task<IReadOnlyList<Ps1Game>> LoadPs1LibraryAsync(string folder, IProgress<(int Done, int Total)> p, CancellationToken ct)
    {
        Ps1Loads.Add(folder);
        ct.ThrowIfCancellationRequested();
        if (Ps1LibraryError is { } e) throw e;
        p.Report((Ps1Library.Count, Ps1Library.Count));
        return Task.FromResult(Ps1Library);
    }

    public Task<IReadOnlyList<BackupDrive>> ListBackupDrivesAsync(string stickRoot, long neededBytes, long largestFileBytes)
    {
        BackupDriveRequests.Add((stickRoot, neededBytes, largestFileBytes));
        return Task.FromResult(BackupDrives);
    }

    public Task<StickDisk> FindStickDiskAsync(string stickRoot)
    {
        DiskRequests.Add(stickRoot);
        return Task.FromResult(Disk);
    }

    public IFormatStep FormatStep(DiskChoice disk, ProfileId profile)
    {
        FormatSteps.Add((disk, profile));
        return Step;
    }

    public JobState? PendingJob() => Pending;

    public UnreadableJob? UnreadableJob() => Unreadable;

    public async Task<JobOutcome> StartAsync(ClientPlan plan, string? backupRoot, IFormatStep? format, IProgress<JobProgress> p, CancellationToken ct)
    {
        Starts.Add((plan, backupRoot, format));
        return await RunAsync(format, p, ct);
    }

    public async Task<JobOutcome> ResumeAsync(string stickRoot, IFormatStep? format, IProgress<JobProgress> p, CancellationToken ct)
    {
        Resumes.Add((stickRoot, format));
        return await RunAsync(format, p, ct);
    }

    private async Task<JobOutcome> RunAsync(IFormatStep? format, IProgress<JobProgress> p, CancellationToken ct)
    {
        JobToken = ct;
        if (ProgressToReport is { } progress) p.Report(progress);
        if (CallsFormat && format is not null) FormatResults.Add(await format.RunAsync(new Progress<FormatProgress>(), ct));
        if (JobGate is { } gate) await gate.Task.WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        return JobError is { } e ? throw e : Outcome;
    }

    public void Discard()
    {
        DiscardThread = Environment.CurrentManagedThreadId;
        if (DiscardError is not null) throw DiscardError;
        Discards++;
        Pending = null;
    }

    public IReadOnlyList<BackupEntry> BackupsForCleanup()
    {
        CleanupRequests++;
        return Cleanup;
    }

    public BackupCleanupResult DeleteBackups(IReadOnlyList<BackupEntry> chosen)
    {
        Deleted.Add(chosen);
        return CleanupResult;
    }
}

/// <summary>A format step for App tests: answers <see cref="Outcome"/> (or throws <see cref="Error"/>), after <see cref="Gate"/> when set.</summary>
public sealed class FakeFormatStepApp : IFormatStep
{
    public FormatStepOutcome Outcome { get; set; } = new FormatStepOutcome.Formatted(@"G:\");
    public Exception? Error { get; set; }
    public TaskCompletionSource? Gate { get; set; }
    public int Calls { get; private set; }
    public IProgress<FormatProgress>? Progress { get; private set; }

    public async Task<FormatStepOutcome> RunAsync(IProgress<FormatProgress> progress, CancellationToken ct)
    {
        Calls++;
        Progress = progress;
        if (Gate is { } gate) await gate.Task.WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        return Error is { } e ? throw e : Outcome;
    }
}

/// <summary>Volume facts by root; a root not set throws as a drive that is not ready. Never reads a real volume.</summary>
public sealed class FakeClientVolumes : IVolumeReader
{
    public Dictionary<string, StickFacts> Facts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Asked { get; } = [];

    public FakeClientVolumes With(string root, long freeBytes, string label = "USB", uint? serial = 1, TargetFileSystem fs = TargetFileSystem.ExFat)
    {
        Facts[root] = new StickFacts(root, label, fs, freeBytes * 2, freeBytes, serial);
        return this;
    }

    public StickFacts Read(string root)
    {
        lock (Asked) Asked.Add(root);
        return Facts.TryGetValue(root, out var f)
            ? f
            : throw new IOException($"A unidade {root} não está pronta. Confira se o pendrive está conectado e tente de novo.");
    }
}

/// <summary>Disk numbers by exact root; anything else is "unknown".</summary>
public sealed class FakeClientDisks : IDiskOfPath
{
    public Dictionary<string, int> Numbers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int? DiskNumberOf(string path) => Numbers.TryGetValue(path, out var n) ? n : null;
}

/// <summary>Never expected to be called by the backend tests: any call fails the test.</summary>
public sealed class UnusedGameAdder : IGameAdder
{
    public Task<IReadOnlyList<PendingGame>> PrepareAsync(IReadOnlyList<string> isoPaths, DriveTarget target,
        IReadOnlyDictionary<string, string>? titles, CancellationToken ct) =>
        throw new InvalidOperationException("não devia adicionar jogos neste teste");

    public Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, IProgress<CopyProgress> progress, CancellationToken ct) =>
        throw new InvalidOperationException("não devia adicionar jogos neste teste");
}

/// <summary>Never expected to be called by the backend tests: any call fails the test.</summary>
public sealed class UnusedArtFiller : IArtFiller
{
    public Task<ArtResult> FillMissingAsync(GameCode code, string driveRoot, IReadOnlySet<ArtType> missing, CancellationToken ct) =>
        throw new InvalidOperationException("não devia baixar artes neste teste");

    public Task<IReadOnlyList<ArtType>> ApplyAsync(GameCode code, string driveRoot, ManualArt art, CancellationToken ct) =>
        throw new InvalidOperationException("não devia gravar artes neste teste");
}
