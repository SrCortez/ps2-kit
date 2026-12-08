using PS2Kit.App.Services;

namespace PS2Kit.App.Errors;

/// <summary>
/// The two things a screen does with an exception it did not expect: write it to the record and tell the user in four parts.
/// A screen never builds text from the exception itself: only <see cref="ErrorText"/> does.
/// </summary>
public static class ErrorReporter
{
    /// <summary>Writes the record and returns the four parts (for a list item that offers "Ver detalhes").</summary>
    public static ErrorInfo Record(Exception e, string what)
    {
        var info = ErrorText.For(e, what);
        ErrorLog.Default.Write(info, e);
        return info;
    }

    /// <summary>
    /// The short line of a list item that failed (a game of the queue): what happened and what to do, with the four parts kept for its
    /// "Ver detalhes". An exception with a message of ours says it all by itself. The record is written.
    /// </summary>
    public static (string Text, ErrorInfo Info) Line(Exception e, string what)
    {
        var info = Record(e, what);
        return (ErrorText.HasOwnText(e) ? info.Do : $"{what} {info.Do}", info);
    }

    /// <summary>Writes the record and opens the error window.</summary>
    public static ErrorInfo Show(IDialogService dialogs, Exception e, string what)
    {
        var info = Record(e, what);
        dialogs.ShowError(info);
        return info;
    }

    /// <summary>
    /// The "what to do" sentence of an exception whose message is already ours (a <see cref="Core.Games.StickEditException"/> and the like),
    /// or the translator's sentence for any other. Nothing is recorded: these are expected refusals, not failures.
    /// </summary>
    public static string DoText(Exception e) => ErrorText.For(e, "").Do;

    /// <summary>
    /// The text of a banner for an exception the screen knew could happen: <paramref name="text"/> (already in Portuguese, with its
    /// own advice) plus what the translator knows to do about it. An exception with a message of ours says it all by itself.
    /// The failure is written to the record, with the exception, so nothing is lost.
    /// </summary>
    public static string Banner(Exception e, string text) => Banner(e, text, out _);

    /// <summary>
    /// A banner for a read or load that failed: the usual causes (disk, access, a refusal of ours) stay on the banner; anything else is
    /// not expected, so it also opens the error window (and is recorded once). The banner text is the same either way.
    /// </summary>
    public static string BannerOrWindow(IDialogService dialogs, Exception e, string text)
    {
        if (e is IOException or UnauthorizedAccessException or ArgumentException || ErrorText.HasOwnText(e)) return Banner(e, text);
        Show(dialogs, e, text);
        return text;
    }

    /// <summary>Same, also giving the four parts for a "Ver detalhes" next to the text.</summary>
    public static string Banner(Exception e, string text, out ErrorInfo info)
    {
        info = Record(e, text);
        if (ErrorText.HasOwnText(e)) return info.Do;
        // The advice is not said twice when the screen's own text already ends with it.
        return info.Do == Strings.Error_DoUnknown || text.Contains(info.Do, StringComparison.Ordinal) ? text : $"{text} {info.Do}";
    }
}
