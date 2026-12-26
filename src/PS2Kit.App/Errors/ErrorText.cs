using System.Net.Http;
using PS2Kit.Core.Art;
using PS2Kit.Core.Check;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;
using PS2Kit.Core.Cso;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Packages;
using PS2Kit.Core.Redump;
using PS2Kit.Core.Zso;
using PS2Kit.Core.Themes;

namespace PS2Kit.App.Errors;

/// <summary>Turns an exception into the four parts for the user: what was happening (the caller's phrase), and what to do.</summary>
public static class ErrorText
{
    public static ErrorInfo For(Exception e, string what) => new(what, "", DoFor(e), DetailsOf(e));

    /// <summary>Type, message, stack and the inner exceptions (often the real cause): the only part that keeps the technical text.</summary>
    internal static string DetailsOf(Exception e) => e.ToString().TrimEnd();

    /// <summary>
    /// True when the exception was thrown by this program's own code, whose messages are in Portuguese: the BCL and WPF throw the
    /// same types with English messages, and those must stay in the details.
    /// </summary>
    private static bool ThrownByOurCode(Exception e) =>
        e.TargetSite?.DeclaringType?.Assembly.GetName().Name is "PS2Kit.Core" or "PS2Kit.App";

    /// <summary>True when the exception's message is already ours, in Portuguese, and says what to do.</summary>
    internal static bool HasOwnText(Exception e) =>
        e is StickEditException or CheckFixException or AppDownloadException or ThemeLabException or ZsoTooLargeException or DiscReadException or ArtConvertException or InvalidIsoException or InvalidZsoException or InvalidCsoException or PackageException or RedumpListException or PS2Kit.Core.Copy.SourceChangedException or PS2Kit.Core.Copy.WriteNotKeptException
        || e is PS2Kit.Core.Snes.TranslationException or PS2Kit.Core.Snes.TranslationCatalogException
        || (e is InvalidOperationException or InvalidDataException or IOException && !string.IsNullOrWhiteSpace(e.Message) && ThrownByOurCode(e));

    // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL, as .NET reports them.
    private const uint DiskFull = 0x80070070, HandleDiskFull = 0x80070027;

    /// <summary>True when Windows refused the write because the drive has no room left.</summary>
    internal static bool IsDiskFull(Exception e) => (uint)e.HResult is DiskFull or HandleDiskFull;

    private static string DoFor(Exception e)
    {
        if (HasOwnText(e)) return e.Message;

        switch ((uint)e.HResult)
        {
            case DiskFull or HandleDiskFull: return Strings.Error_DoDiskFull;
            case 0x80070020 or 0x80070021: return Strings.Error_DoInUse;
            case 0x80070015 or 0x8007001F or 0x80070079 or 0x800701B1: return Strings.Error_DoStickGone;
        }

        return e switch
        {
            DriveNotFoundException => Strings.Error_DoStickGone,
            UnauthorizedAccessException => Strings.Error_DoNoPermission,
            PathTooLongException => Strings.Error_DoPathTooLong,
            HttpRequestException => Strings.Error_DoInternet,
            TaskCanceledException { CancellationToken.IsCancellationRequested: false } => Strings.Error_DoInternet,
            _ => Strings.Error_DoUnknown,
        };
    }
}
