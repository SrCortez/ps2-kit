using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Client;

/// <summary>
/// The formatting of the stick being updated. In the program it is the unchanged path of the Formatar screen (screen confirmation,
/// administrator request, <c>IFormatClient</c>); in tests a fake.
/// </summary>
public interface IFormatStep
{
    /// <exception cref="OperationCanceledException">Cancelled in time: nothing was erased (the same contract as <c>IFormatClient</c>).</exception>
    Task<FormatStepOutcome> RunAsync(IProgress<FormatProgress> progress, CancellationToken ct);
}

public abstract record FormatStepOutcome
{
    private FormatStepOutcome() { }

    /// <param name="NewRoot">Root of the freshly formatted volume (the letter may change).</param>
    public sealed record Formatted(string NewRoot) : FormatStepOutcome;

    /// <summary>The user said no (to the confirmation or to Windows): nothing was touched.</summary>
    public sealed record Declined : FormatStepOutcome;

    /// <summary>See <see cref="DiskFailure.Untouched"/> to know whether the stick may have been erased.</summary>
    public sealed record Failed(DiskFailure Failure) : FormatStepOutcome;
}

/// <summary>Adds new games to a drive the same way the Jogos screen does.</summary>
public interface IGameAdder
{
    Task<IReadOnlyList<PendingGame>> PrepareAsync(IReadOnlyList<string> isoPaths, DriveTarget target,
        IReadOnlyDictionary<string, string>? titles, CancellationToken ct);
    Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, IProgress<CopyProgress> progress, CancellationToken ct);
}

/// <summary>Puts art on a drive: the automatic pick for what is missing, or what the technician chose by hand.</summary>
public interface IArtFiller
{
    Task<ArtResult> FillMissingAsync(GameCode code, string driveRoot, IReadOnlySet<ArtType> missing, CancellationToken ct);

    /// <summary>
    /// The same, and when the art source has nothing for the code, the art of the game with the same <paramref name="title"/>
    /// under another code (<see cref="ArtByTitle"/>; <see cref="ArtResult.BorrowedFrom"/> says which). Without that support
    /// it is the call above.
    /// </summary>
    Task<ArtResult> FillMissingAsync(GameCode code, string? title, string driveRoot, IReadOnlySet<ArtType> missing, CancellationToken ct) =>
        FillMissingAsync(code, driveRoot, missing, ct);
    Task<IReadOnlyList<ArtType>> ApplyAsync(GameCode code, string driveRoot, ManualArt art, CancellationToken ct);
}

/// <summary>
/// What the stick says about a PS1 game written before a crash: the code of disc 1 (null when unknown), whether a VCD
/// is in more than one piece, and whether its cover (<c>ART\XX.&lt;name&gt;.ELF_COV.png</c> or <c>.jpg</c>) is there.
/// </summary>
public sealed record Ps1Inspection(GameCode? Code, bool Fragmented, bool HasCover);

/// <summary>Writes PS1 games to a drive in the POPStarter layout, with their art keyed by the launcher name.</summary>
public interface IPs1Adder
{
    /// <summary>The four PS1 files, downloaded once and checked.</summary>
    /// <exception cref="Ps1AssetException">A file could not be downloaded or did not match (pt-BR message).</exception>
    Task<Ps1AssetSet> EnsureAssetsAsync(CancellationToken ct);

    /// <summary>The files every PS1 game needs, once per drive (in exFAT also the exFAT drivers).</summary>
    Task WriteSharedAsync(string root, Ps1AssetSet a, bool exFat, CancellationToken ct);

    Task<Ps1Written> InstallAsync(Ps1Game g, string root, Ps1AssetSet a, IProgress<CopyProgress> p, CancellationToken ct);

    /// <summary>
    /// Reads a game that is already on the stick. Reads only; what cannot be read comes back as "unknown" (no code, not
    /// fragmented, no cover). Never throws.
    /// </summary>
    Ps1Inspection Inspect(Ps1Game g, string root);

    /// <summary>Every art type by the automatic pick, written as <c>ART\{artKey}_{type}</c>. Only cancellation throws.</summary>
    Task<ArtResult> FillArtAsync(GameCode code, string artKey, string root, CancellationToken ct);
}

/// <summary>Everything the job runner needs from the outside world, so tests never touch a real disk.</summary>
/// <param name="Ps1">Null when the program has no PS1 support wired: a plan with PS1 games then fails them.</param>
public sealed record ClientPorts(
    IVolumeReader Volumes, IDiskOfPath Disks, Func<string, int> CountExtents, IGameAdder Games, IArtFiller Art, Func<DateTime> UtcNow,
    IPs1Adder? Ps1 = null)
{
    /// <summary>
    /// Told about every exception whose own text was kept off the screen (a fixed pt-BR reason was shown instead), so
    /// the program can write it to its error record. Must not throw.
    /// </summary>
    public Action<Exception>? OnHiddenError { get; init; }
}
