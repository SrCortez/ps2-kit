namespace PS2Kit.Core.Client;

/// <summary>
/// Why a file operation failed, in words the technician can read. The text of an exception thrown by Windows or by .NET
/// (English or the language of Windows, technical, with the full path) never goes to the screen: it becomes one of the
/// fixed reasons below. Only a message written by this program, already in Portuguese, passes as it is.
/// This is the only file of this folder allowed to read an exception's message.
/// </summary>
public static class IoReason
{
    /// <summary>The reason when nothing more specific is known. It says what to do, since the sentence around it may not.</summary>
    public static string Unknown => Texts.IoReason_Unknown;

    /// <summary>A whole sentence for a failure that is not about files and has no message of ours.</summary>
    public static string Unexpected => Texts.IoReason_Unexpected;

    /// <summary>
    /// The message, when it was written by this program: the exception's type is ours, or it was thrown by our own
    /// code (the BCL throws the same types with English messages). Null otherwise, and when in doubt.
    /// </summary>
    public static string? OwnText(Exception e)
    {
        if (string.IsNullOrWhiteSpace(e.Message)) return null;
        return IsOurs(e.GetType().Assembly.GetName().Name) || IsOurs(ThrowerOf(e)) ? e.Message : null;
    }

    private static bool IsOurs(string? assembly) => assembly is not null && assembly.StartsWith("PS2Kit.", StringComparison.Ordinal);

    private static string? ThrowerOf(Exception e)
    {
        try { return e.TargetSite?.DeclaringType?.Assembly.GetName().Name; }
        catch (Exception) { return null; }   // no metadata for the stack: unknown, so not ours
    }

    /// <summary>
    /// A fixed pt-BR reason by type and Windows error code, written to fit after "Não consegui …: " (lower case, no
    /// final period). Never the exception's own text.
    /// </summary>
    public static string Of(Exception e)
    {
        switch ((uint)e.HResult)
        {
            case 0x80070070 or 0x80070027:
                return Texts.IoReason_Of;
            case 0x80070020 or 0x80070021:
                return Texts.IoReason_Of2;
            case 0x80070013:
                return Texts.IoReason_Of3;
            case 0x80070015 or 0x8007001F or 0x80070037 or 0x80070079 or 0x800701B1:
                return Texts.IoReason_Of4;
            case 0x80070017 or 0x8007045D:
                return Texts.IoReason_Of5;
            case 0x800700CE:
                return Texts.IoReason_Of6;
        }

        return e switch
        {
            UnauthorizedAccessException => Texts.IoReason_Of7,
            PathTooLongException => Texts.IoReason_Of6,
            DriveNotFoundException => Texts.IoReason_Of4,
            DirectoryNotFoundException => Texts.IoReason_Of8,
            FileNotFoundException => Texts.IoReason_Of9,
            HttpRequestException => Texts.IoReason_Of10,
            _ => Unknown,
        };
    }
}
