using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PS2Kit.Core.Disks;

/// <summary>Compares volume paths written in different ways (<c>g:</c>, <c>G:\</c>, <c>\??\G:\</c>, <c>\\?\Volume{...}\</c>).</summary>
internal static class VolumePath
{
    private const string VolumePrefix = @"\\?\Volume{";

    /// <summary>The volume part of a path, always ending in a backslash; null when the path has no clear root.</summary>
    public static string? RootOf(string? path)
    {
        if (Normalize(path) is not { } full) return null;
        var root = Path.GetPathRoot(full);
        // "\" alone means "the current drive", which says nothing.
        return string.IsNullOrEmpty(root) || root == @"\" ? null : WithSlash(root);
    }

    /// <summary>Like <see cref="RootOf"/>, but only for paths that start with <c>X:\</c> or <c>\\?\Volume{...}\</c>.</summary>
    public static string? LocalRootOf(string? path)
    {
        if (Normalize(path) is not { } full || RootOf(full) is not { } root) return null;
        // "H:file" is relative to the current folder of H:, so the backslash must be in the path itself.
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
        var letter = root.Length == 3 && char.IsAsciiLetter(root[0]) && root[1] == ':';
        var volume = root.StartsWith(VolumePrefix, StringComparison.OrdinalIgnoreCase) && root.EndsWith(@"}\", StringComparison.Ordinal);
        return letter || volume ? root : null;
    }

    /// <summary>True when the path goes below its root, as the access path of a volume mounted in a folder does.</summary>
    public static bool IsFolder(string path) =>
        Normalize(path) is { } full && !WithSlash(full).Equals(RootOf(path), StringComparison.OrdinalIgnoreCase);

    private static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim().Replace('/', '\\');
        if (p.StartsWith(@"\??\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal))
            p = @"\\?\" + p[4..];
        // \\?\G:\ and G:\ are the same volume.
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal) && p.Length >= 6 && p[5] == ':') p = p[4..];
        return p;
    }

    private static string WithSlash(string path) => path.EndsWith('\\') ? path : path + '\\';

    /// <summary>
    /// The <c>\\?\Volume{...}\</c> that really holds an existing folder, following SUBST letters, mounted folders and
    /// links. Null when it cannot be told, which includes every network path.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static string? PhysicalVolumeOf(string folder)
    {
        using var handle = CreateFileW(folder, 0, FileShareAll, 0, OpenExisting, BackupSemantics, 0);
        if (handle.IsInvalid) return null;

        var buffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, VolumeNameGuid);
        if (length == 0) return null;
        if (length >= buffer.Capacity)
        {
            buffer = new StringBuilder((int)length + 1);
            length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, VolumeNameGuid);
            if (length == 0 || length >= buffer.Capacity) return null;
        }
        var final = buffer.ToString();
        return final.StartsWith(VolumePrefix, StringComparison.OrdinalIgnoreCase) ? RootOf(final) : null;
    }

    private const uint FileShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const uint VolumeNameGuid = 0x1;

    /// <summary>Called with access 0: it only asks about the folder, it cannot read or write.</summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);
}
