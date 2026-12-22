using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Client;

/// <param name="Percent">0 to 100 within the current stage.</param>
public sealed record JobProgress(JobStage Stage, string Text, double Percent);

/// <summary>Something that could not be done; <paramref name="Message"/> is pt-BR and says what to do.</summary>
public sealed record ItemFailure(string Name, string Message);

/// <param name="Fragmented">
/// Games that ended up in more pieces than the OPL likes. A PS1 game is listed as its OPL title followed by
/// " (PS1)" (its VCD is in more than one piece: a warning, not a failure).
/// </param>
/// <param name="ArtMissing">Games still without a front cover.</param>
/// <param name="BackupFolder">Where the safety backup is, when there is one.</param>
public sealed record JobReport(
    IReadOnlyList<InstalledGame> Games, IReadOnlyList<string> Fragmented, IReadOnlyList<ItemFailure> Failures,
    IReadOnlyList<string> ArtMissing, string? BackupFolder)
{
    /// <summary>OPL titles of the PS1 games written by the job.</summary>
    public IReadOnlyList<string> Ps1Added { get; init; } = [];

    /// <summary>
    /// The stick is exFAT and got PS1 games: the <c>POPSTARTER</c> folder at its root must be copied once to the
    /// PS2 memory card (with wLaunchELF), so the PS1 launcher can read exFAT.
    /// </summary>
    public bool Ps1NeedsMemoryCardCopy { get; init; }

    /// <summary>
    /// Games of this run that got the art of the same game under another code (a translation that changed the code; see
    /// <see cref="PS2Kit.Core.Art.ArtByTitle"/>), with where it came from in pt-BR.
    /// </summary>
    public IReadOnlyList<(string Title, string From)> ArtBorrowed { get; init; } = [];

    /// <summary>
    /// Games of this run that got art made for the mod in our list (see <see cref="PS2Kit.Core.Art.ArtByTitle"/>), with where it came
    /// from in pt-BR.
    /// </summary>
    public IReadOnlyList<(string Title, string From)> ArtMadeFor { get; init; } = [];
}

/// <summary>How a run of the job ended. Every message is pt-BR and says what to do next.</summary>
public abstract record JobOutcome
{
    private JobOutcome() { }

    public sealed record Finished(JobReport Report) : JobOutcome;

    /// <summary>The backup is safe; the stick waits for "Formatar" / "Formatar de novo".</summary>
    public sealed record WaitingForFormat(string Message) : JobOutcome
    {
        /// <summary>The four parts of the formatting failure that left the job waiting; null when it was not a failure (declined, interrupted).</summary>
        public PS2Kit.Core.Formatting.DiskFailure? Failure { get; init; }
    }

    /// <summary>The job stopped and is saved; "Continuar" picks it up.</summary>
    public sealed record Stopped(string Message) : JobOutcome;
}
