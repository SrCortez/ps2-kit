namespace PS2Kit.Core.Formatting;

/// <summary>What the screen may do about a failure, without reading its words.</summary>
public enum FailureKind
{
    Other,
    /// <summary>The disk has the classic PS2 format (APA): nothing was erased, and the screen may offer to erase it too.</summary>
    ApaFound,
}

/// <summary>
/// An error for the user: what happened, what is safe, what to do. <paramref name="Details"/> is the only part that may
/// hold technical text from Windows.
/// </summary>
public sealed record DiskFailure(string What, string Safe, string Do, string Details)
{
    /// <summary>
    /// True only when it is certain that nothing at all was written to the disk: what <see cref="Safe"/> says, for code.
    /// </summary>
    public bool Untouched { get; init; }

    public FailureKind Kind { get; init; }

    /// <summary>
    /// Only with <see cref="FailureKind.ApaFound"/>: the SHA-256 of the first 512 bytes of the disk that was refused
    /// (<see cref="ApaHeader.Mark"/>). The yes of the person is tied to it, not to the identity of the disk: another disk
    /// with the same identity and another block 0 stops again.
    /// </summary>
    public string? ApaMark { get; init; }
}

public sealed class DiskFormatException(DiskFailure failure, Exception? inner = null) : Exception(failure.What, inner)
{
    public DiskFailure Failure { get; } = failure;
}
