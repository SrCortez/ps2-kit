namespace PS2Kit.Core.MemoryCards;

/// <summary>Why a memory card, a save or a write was refused. The app turns each one into its own sentence (<c>Mc_Err</c> + name).</summary>
public enum MemoryCardProblem
{
    NotAMemoryCard, Ps1Card, NotFormatted, UnsupportedSize, SizeMismatch, UnsupportedLayout, CardDamaged,
    InterruptedWrite, HasDamagedSaves, BadChecksum, SaveDamaged, SaveHasFolders, SaveFileUnknown, SaveFileDamaged,
    SaveFileBadName, SaveExists, CardFull, Fragmented, StickFull, CardChanged, ReadBackFailed, WriteFailed,
    PcWriteFailed, NoPrevious, SwapPending, NameTakenByFile, CheckFailed,
}

/// <summary>
/// A refusal of the memory card code. <see cref="Exception.Message"/> is a technical detail for the record only: the screen
/// shows the sentence of <see cref="Problem"/>. <see cref="Needed"/> and <see cref="Available"/> are KB for
/// <see cref="MemoryCardProblem.CardFull"/> and MB for <see cref="MemoryCardProblem.StickFull"/>; 0 otherwise.
/// </summary>
public sealed class MemoryCardException(MemoryCardProblem problem, string detail, long needed = 0, long available = 0,
    Exception? inner = null) : Exception(detail, inner)
{
    public MemoryCardProblem Problem { get; } = problem;
    public long Needed { get; } = needed;
    public long Available { get; } = available;
}
