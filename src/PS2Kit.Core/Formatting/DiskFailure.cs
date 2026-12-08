namespace PS2Kit.Core.Formatting;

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
}

public sealed class DiskFormatException(DiskFailure failure, Exception? inner = null) : Exception(failure.What, inner)
{
    public DiskFailure Failure { get; } = failure;
}
