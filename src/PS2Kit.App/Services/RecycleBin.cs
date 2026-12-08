using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using PS2Kit.Core.Library;

namespace PS2Kit.App.Services;

/// <summary>
/// The Windows Recycle Bin. A file must never be deleted for good on the way:
/// <c>Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(..., SendToRecycleBin)</c> was not used because it asks the shell
/// for FOF_SILENT | FOF_NOCONFIRMATION without FOF_WANTNUKEWARNING, and then a file the shell cannot recycle (network drive,
/// file larger than the bin) is deleted permanently with no question. So: a drive with no Recycle Bin (network, UNC) is
/// refused before anything, and the rest goes through <c>SHFileOperation</c> with FOF_ALLOWUNDO | FOF_WANTNUKEWARNING
/// (Windows asks the user before any permanent delete). Any doubt afterwards (error, aborted, file still there) is an
/// <see cref="IOException"/>. Touches the real disk, so only <see cref="WhyNot"/> is tested.
/// The shell call always runs on the screen thread (STA) with the main window as owner, so that Windows' "delete for
/// good?" question is modal over the program and cannot hide behind it; a call from another thread (the "Desfazer" runs
/// off the screen thread) waits there until it is done.
/// </summary>
/// <param name="owner">The window that owns Windows' questions (the main window); <see cref="IntPtr.Zero"/> when there is none.</param>
public sealed class RecycleBin(Func<IntPtr>? owner = null) : IRecycleBin
{
    public void Send(string path)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess() || dispatcher.HasShutdownStarted)
        {
            SendHere(path);
            return;
        }
        ExceptionDispatchInfo? failure = null;
        dispatcher.Invoke(() =>
        {
            try { SendHere(path); }
            catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
        });
        failure?.Throw();
    }

    private void SendHere(string path)
    {
        var full = Path.GetFullPath(path);
        if (WhyNot(full, root => new DriveInfo(root).DriveType) is { } why) throw new IOException(why);

        var op = new ShFileOpStruct
        {
            hwnd = owner?.Invoke() ?? IntPtr.Zero,
            wFunc = FoDelete,
            pFrom = full + "\0",   // the marshaler adds the second null: the list ends with two
            fFlags = FofAllowUndo | FofNoConfirmation | FofWantNukeWarning,
        };
        var result = SHFileOperation(ref op);
        if (Outcome(result, op.fAnyOperationsAborted, File.Exists(full)) is { } failed) throw new IOException(failed);
    }

    private const int ErrorCancelled = 1223;

    /// <summary>
    /// The pt-BR line for what the shell did; null when the file went to the Recycle Bin. When Windows asked (a file that
    /// does not fit in the bin would be deleted for good) and the user answered "Não", it says so instead of blaming Windows.
    /// </summary>
    /// <param name="result">What <c>SHFileOperation</c> returned (0 = no error; 1223 = cancelled by the user).</param>
    /// <param name="aborted"><c>fAnyOperationsAborted</c>.</param>
    /// <param name="stillThere">True when the file is still in the folder.</param>
    internal static string? Outcome(int result, bool aborted, bool stillThere)
    {
        if (result == 0 && !aborted && !stillThere) return null;
        var declined = stillThere && (result == ErrorCancelled || (result == 0 && aborted));
        return declined ? Strings.Zso_RecycleDeclined : Strings.Zso_NotRecycled;
    }

    /// <summary>The pt-BR reason a file on this path cannot go to the Recycle Bin (network drive or UNC path); null when it can.</summary>
    /// <param name="driveType">What Windows says of a drive root (<c>D:\</c>).</param>
    public static string? WhyNot(string path, Func<string, DriveType> driveType)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return Strings.Zso_NoRecycleBin;
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return Strings.Zso_NoRecycleBin;
        try
        {
            return driveType(root) == DriveType.Network ? Strings.Zso_NoRecycleBin : null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Strings.Zso_NoRecycleBin;
        }
    }

    private const uint FoDelete = 0x0003;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofWantNukeWarning = 0x4000;

    // Default packing: the program runs as a 64-bit process (AnyCPU, no Prefer32Bit in .NET).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct lpFileOp);
}
