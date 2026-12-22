using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Sharing;

/// <summary>
/// What Windows says of a folder, for <see cref="NetworkLibrary"/>. Only asks: nothing is opened for reading or writing.
/// Any doubt answers on the side of a refusal (unknown disk, link, read-only).
/// </summary>
/// <param name="disks">The disk catalog; the bus of the disk tells an internal disk from a USB or SD one.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsFolderFacts(IDiskCatalog disks) : IFolderFacts
{
    // MSFT_Disk.BusType of disks inside the PC: SCSI, ATA, RAID, SAS, SATA, NVMe. USB (7), SD (12), MMC (13) and the rest are not.
    private static readonly int[] InternalBuses = [1, 3, 8, 10, 11, 17];

    public DriveType TypeOf(string root) => new DriveInfo(root).DriveType;

    public string? PhysicalVolumeOf(string folder) => VolumePath.PhysicalVolumeOf(folder);

    public string? RealPathOf(string folder)
    {
        using var handle = CreateFileW(folder, 0, FileShareAll, 0, OpenExisting, BackupSemantics, 0);
        if (handle.IsInvalid) return null;
        var buffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (length == 0 || length >= buffer.Capacity) return null;
        var final = buffer.ToString();
        if (final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return null;
        if (final.StartsWith(@"\\?\", StringComparison.Ordinal)) final = final[4..];
        return final.Length >= 3 && final[1] == ':' ? final : null;
    }

    public bool IsLink(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            // Cloud placeholders (OneDrive) carry their own marks besides the reparse point.
            return (attributes & LinkMarks) != 0;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true;   // cannot be told: treated as a link, which refuses
        }
    }

    public DiskPlace PlaceOf(string folder)
    {
        if (PhysicalVolumeOf(folder) is not { } volume) return DiskPlace.Unknown;
        try
        {
            var owners = disks.List().Where(d => d.Volumes.Any(v => v.AccessPaths.Prepend(v.Root ?? "")
                .Any(p => string.Equals(VolumePath.RootOf(p), volume, StringComparison.OrdinalIgnoreCase)))).ToList();
            if (owners.Count == 0) return DiskPlace.Unknown;
            if (owners.Any(d => d.BusType is 7 or 12 or 13)) return DiskPlace.External;
            return owners.All(d => d.BusType is { } bus && InternalBuses.Contains(bus)) ? DiskPlace.Internal : DiskPlace.Unknown;
        }
        catch (Exception)
        {
            return DiskPlace.Unknown;
        }
    }

    public bool Exists(string folder) => Directory.Exists(folder);

    public InsideProblem? ProblemInside(string folder) => FindProblemInside(folder);

    /// <summary>
    /// Walks every folder below <paramref name="folder"/> without entering links: the first entry (file or folder) that is a
    /// link or a cloud placeholder, or the first folder that cannot be listed. Only reads names and attributes.
    /// </summary>
    public static InsideProblem? FindProblemInside(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0 };
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options))
                {
                    if ((entry.Attributes & LinkMarks) != 0) return new InsideProblem(entry.FullName, false);
                    if ((entry.Attributes & FileAttributes.Directory) != 0) pending.Push(entry.FullName);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return new InsideProblem(dir, true);
            }
        }
        return null;
    }

    // A reparse point (junction, mount point, symbolic link) and the marks of cloud placeholders (OneDrive).
    private const FileAttributes LinkMarks = FileAttributes.ReparsePoint | (FileAttributes)0x400000 | (FileAttributes)0x40000;

    public IReadOnlyList<string> Entries(string folder) =>
        Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e)).ToList();

    /// <summary>
    /// Asks Windows for the right to add files and folders to the folder (an open of the folder itself, which creates nothing).
    /// The read-only mark of a folder means nothing to Windows, so it is not looked at.
    /// </summary>
    public bool IsReadOnly(string folder)
    {
        using var handle = CreateFileW(folder, AddFile | AddSubdirectory, FileShareAll, 0, OpenExisting, BackupSemantics, 0);
        return handle.IsInvalid;
    }

    private const uint AddFile = 0x2;
    private const uint AddSubdirectory = 0x4;

    private const uint FileShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;

    /// <summary>Called with access 0: it only asks about the folder, it cannot read or write.</summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);
}
