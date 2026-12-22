namespace PS2Kit.Core.Copy;

/// <summary>
/// The game file is no longer the one read when it was put on the list (its disc image has another size): the copy is
/// refused before anything is written, so a cut copy is never registered as complete.
/// </summary>
public sealed class SourceChangedException() : IOException(Text)
{
    public static string Text => Texts.SourceChangedException_Text;
}
