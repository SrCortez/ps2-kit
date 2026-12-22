using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.Errors;

/// <summary>
/// The sentence of a <see cref="MemoryCardException"/>: <c>Mc_Err</c> + the name of its problem, from Strings.resx. The
/// exception's own message is a technical detail and never reaches the screen.
/// </summary>
internal static class MemoryCardText
{
    /// <param name="writesOn">False where the writes are hidden (<see cref="PendingFeatures.MemoryCardWrites"/>): a sentence that
    /// sends to a hidden button is swapped for one ending in <c>Read</c>.</param>
    public static string For(MemoryCardException e, bool writesOn = true)
    {
        var key = "Mc_Err" + e.Problem;
        var text = (writesOn ? null : Strings.ResourceManager.GetString(key + "Read", Strings.Culture))
            ?? Strings.ResourceManager.GetString(key, Strings.Culture) ?? Strings.Error_DoUnknown;
        return e.Problem switch
        {
            MemoryCardProblem.CardFull => string.Format(Format.Culture, text, e.Needed.ToString("N0", Format.Culture), e.Available.ToString("N0", Format.Culture)),
            MemoryCardProblem.StickFull => string.Format(Format.Culture, text, e.Needed.ToString("N0", Format.Culture)),
            _ => text,
        };
    }
}
