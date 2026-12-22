using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Sharing;

/// <summary>Where the other names of a game of the network library are.</summary>
public enum LinkState
{
    /// <summary>Another name of the same file is inside one of the games folders (the original).</summary>
    OriginalInGamesFolder,

    /// <summary>The file has other names, none of them in a games folder (the original went to the Recycle Bin, for example).</summary>
    OriginalElsewhere,

    /// <summary>The library name is the only one: the game came in by copy, or the original was removed.</summary>
    OnlyCopy,

    /// <summary>The file could not be read: nothing is known about its other names.</summary>
    Unknown,
}

/// <summary>
/// Second names (NTFS hard links) of games: the network library shows a game of the games folder without copying it.
/// A second name is the same file; the program never writes into it, only creates, renames and removes names. Removing a
/// name directly happens only after proving that another name of the same file stays in the games folder; anything else
/// goes to the Recycle Bin (see <see cref="RemoveSecondName"/>).
/// </summary>
[SupportedOSPlatform("windows")]
public static class GameLink
{
    /// <summary>Both exist on the same volume and that volume is NTFS (FAT32 and exFAT have no second names).</summary>
    public static bool CanLink(string original, string folder)
    {
        if (!File.Exists(original) || !Directory.Exists(folder)) return false;
        var a = VolumePath.PhysicalVolumeOf(original);
        var b = VolumePath.PhysicalVolumeOf(folder);
        if (a is null || !string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return false;
        var fs = new StringBuilder(32);
        return GetVolumeInformationW(a, null, 0, out _, out _, out _, fs, (uint)fs.Capacity)
            && string.Equals(fs.ToString(), "NTFS", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gives <paramref name="original"/> the new name <paramref name="link"/>. Never replaces a file: throws when it exists.</summary>
    public static void Create(string original, string link)
    {
        if (!CreateHardLinkW(link, original, 0)) throw Failure(Marshal.GetLastWin32Error());
        if (!IsSameFile(original, link)) throw new IOException(Texts.GameLink_Create);
    }

    /// <summary>Same volume and same file number: two names of one file. A copy with the same content is not.</summary>
    public static bool IsSameFile(string a, string b)
    {
        using var ha = OpenForInfo(a);
        using var hb = OpenForInfo(b);
        return !ha.IsInvalid && !hb.IsInvalid && Info(ha) is { } ia && Info(hb) is { } ib && ia.SameFile(ib);
    }

    /// <summary>How many names the file has; 0 when it cannot be told.</summary>
    public static int NameCount(string path)
    {
        using var h = OpenForInfo(path);
        return h.IsInvalid || Info(h) is not { } i ? 0 : (int)i.Links;
    }

    /// <summary>Where the other names of <paramref name="libraryName"/> are.</summary>
    public static LinkState StateOf(string libraryName, IEnumerable<string?> gamesFolders)
    {
        using var h = OpenForInfo(libraryName);
        if (h.IsInvalid || Info(h) is not { } info) return LinkState.Unknown;
        if (info.Links < 2) return LinkState.OnlyCopy;
        return OriginalIn(libraryName, info, RealFolders(gamesFolders)) is { } o ? Close(o, LinkState.OriginalInGamesFolder) : LinkState.OriginalElsewhere;
    }

    /// <summary>
    /// Removes the library name <paramref name="libraryName"/> only when the same file also has a name inside one of
    /// <paramref name="gamesFolders"/>; returns false and changes nothing otherwise (the caller then uses the Recycle Bin).
    /// The original is held open without sharing removal, so nobody can remove or rename it until the library name is gone;
    /// when it cannot be held so, false. The library name is marked for removal on an open handle, the proof is made again,
    /// and the mark is taken back when the proof fails; the name goes away when that handle closes, before the original is
    /// let go. A file Windows refuses to remove (read-only, no permission) gives false. Throws <see cref="IOException"/>
    /// when the file is in use.
    /// </summary>
    public static bool RemoveSecondName(string libraryName, IEnumerable<string?> gamesFolders) =>
        RemoveSecondName(libraryName, gamesFolders, null);

    /// <param name="whileHeld">Test seam: runs after the mark, while the original is held and before the name goes.</param>
    internal static bool RemoveSecondName(string libraryName, IEnumerable<string?> gamesFolders, Action<string>? whileHeld)
    {
        var folders = RealFolders(gamesFolders);
        SafeFileHandle? held = null;
        try
        {
            using (var h = CreateFileW(libraryName, Delete | ReadAttributes, ShareAll, 0, OpenExisting, OpenReparsePoint, 0))
            {
                if (h.IsInvalid) return Refused(Marshal.GetLastWin32Error());
                if (Info(h) is not { } info || info.Links < 2 || (info.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                string? originalPath;
                using (var found = OriginalIn(libraryName, info, folders))
                {
                    if (found is null) return false;
                    originalPath = FinalPath(found);
                }
                if (originalPath is null) return false;
                // Read access with no "share removal": from here on nobody can remove or rename the original.
                held = CreateFileW(originalPath, ReadData | ReadAttributes, ShareReadWrite, 0, OpenExisting, OpenReparsePoint, 0);
                if (held.IsInvalid || Info(held) is not { } kept || !kept.SameFile(info) || (kept.Attributes & FileAttributes.ReparsePoint) != 0
                    || !Inside(FinalPath(held), folders))
                    return false;

                if (!SetDelete(h, true)) return Refused(Marshal.GetLastWin32Error());
                // Proof again, after the mark: the original is the same file and still in the games folder. Windows stops
                // counting a name marked for removal, so at least one name must be left.
                if (Info(h) is { } now && now.Links >= 1 && Info(held) is { } o && o.SameFile(now) && Inside(FinalPath(held), folders))
                {
                    whileHeld?.Invoke(originalPath);
                    return true;   // the library name goes when h closes, here, while the original is still held
                }
                SetDelete(h, false);
                return false;
            }
        }
        finally { held?.Dispose(); }
    }

    /// <summary>Access denied (read-only file, no permission): false, the Recycle Bin is used. Anything else is thrown.</summary>
    private static bool Refused(int error) => error == AccessDenied ? false : throw Failure(error);

    /// <summary>A handle (no reading, no writing) to another name of the same file that sits in a games folder; null when none.</summary>
    private static SafeFileHandle? OriginalIn(string libraryName, FileId info, IReadOnlyList<string> folders)
    {
        if (folders.Count == 0) return null;
        var mount = new StringBuilder(1024);
        if (!GetVolumePathNameW(Path.GetFullPath(libraryName), mount, (uint)mount.Capacity)) return null;
        var self = FinalPathOf(libraryName);
        foreach (var name in NamesOf(libraryName))
        {
            var full = Path.Combine(mount.ToString(), name.TrimStart('\\'));
            if (self is not null && string.Equals(FinalPathOf(full), self, StringComparison.OrdinalIgnoreCase)) continue;
            var h = OpenForInfo(full);
            if (!h.IsInvalid && Info(h) is { } other && other.SameFile(info) && (other.Attributes & FileAttributes.ReparsePoint) == 0
                && Inside(FinalPath(h), folders))
                return h;
            h.Dispose();
        }
        return null;
    }

    private static LinkState Close(SafeFileHandle h, LinkState state)
    {
        h.Dispose();
        return state;
    }

    private static List<string> RealFolders(IEnumerable<string?> folders)
    {
        var list = new List<string>();
        foreach (var f in folders)
        {
            if (string.IsNullOrWhiteSpace(f)) continue;
            string full;
            try { full = Path.GetFullPath(f); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (Directory.Exists(full) && FinalPathOf(full) is { } real) list.Add(real);
        }
        return list;
    }

    private static bool Inside(string? path, IReadOnlyList<string> folders) =>
        path is not null && folders.Any(f => !string.Equals(path, f, StringComparison.OrdinalIgnoreCase) && NetworkLibrary.Within(path, f));

    /// <summary>Volume-relative names (<c>\Pasta\jogo.iso</c>) of every name of the file.</summary>
    private static List<string> NamesOf(string path)
    {
        var names = new List<string>();
        uint length = 1024;
        var buffer = new StringBuilder((int)length);
        using var find = FindFirstFileNameW(path, 0, ref length, buffer);
        if (find.IsInvalid) return names;
        names.Add(buffer.ToString());
        while (true)
        {
            length = 1024;
            buffer.Clear();
            buffer.EnsureCapacity((int)length);
            if (!FindNextFileNameW(find, ref length, buffer)) break;
            names.Add(buffer.ToString());
        }
        return names;
    }

    private static string? FinalPathOf(string path)
    {
        using var h = OpenForInfo(path);
        return h.IsInvalid ? null : FinalPath(h);
    }

    /// <summary>The path Windows gives the open file now, as <c>D:\…</c>; null when it has no drive letter path.</summary>
    private static string? FinalPath(SafeFileHandle h)
    {
        var buffer = new StringBuilder(1024);
        var n = GetFinalPathNameByHandleW(h, buffer, (uint)buffer.Capacity, 0);
        if (n == 0 || n >= buffer.Capacity) return null;
        var s = buffer.ToString();
        if (s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return null;
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s[4..];
        return s.Length >= 3 && s[1] == ':' ? s.TrimEnd('\\') : null;
    }

    private static SafeFileHandle OpenForInfo(string path) =>
        CreateFileW(path, ReadAttributes, ShareAll, 0, OpenExisting, OpenReparsePoint | BackupSemantics, 0);

    private readonly record struct FileId(uint Volume, ulong Index, uint Links, FileAttributes Attributes)
    {
        public bool SameFile(FileId other) => Volume == other.Volume && Index == other.Index;
    }

    private static FileId? Info(SafeFileHandle h) =>
        GetFileInformationByHandle(h, out var i)
            ? new FileId(i.VolumeSerialNumber, ((ulong)i.FileIndexHigh << 32) | i.FileIndexLow, i.NumberOfLinks, (FileAttributes)i.FileAttributes)
            : null;

    private static bool SetDelete(SafeFileHandle h, bool delete)
    {
        byte flag = delete ? (byte)1 : (byte)0;
        return SetFileInformationByHandle(h, FileDispositionInfo, ref flag, 1);
    }

    private static IOException Failure(int error) => new(new Win32Exception(error).Message, unchecked((int)0x80070000 | error));

    private const uint Delete = 0x00010000;
    private const uint ReadAttributes = 0x80;
    private const uint ShareAll = 0x7;
    private const uint ReadData = 0x1;
    private const uint ShareReadWrite = 0x3;
    private const int AccessDenied = 5;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint BackupSemantics = 0x02000000;
    private const int FileDispositionInfo = 4;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    private sealed class FindNameHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public FindNameHandle() : base(true) { }
        protected override bool ReleaseHandle() => FindClose(handle);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newName, string existing, nint security);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation info);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, ref byte info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern FindNameHandle FindFirstFileNameW(string fileName, uint flags, ref uint length, StringBuilder linkName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextFileNameW(FindNameHandle find, ref uint length, StringBuilder linkName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(nint find);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNameW(string fileName, StringBuilder volumePath, uint length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationW(string root, StringBuilder? name, uint nameLength, out uint serial,
        out uint maxComponent, out uint flags, StringBuilder fsName, uint fsNameLength);
}
