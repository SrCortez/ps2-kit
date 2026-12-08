using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Client;

/// <summary>
/// The real <see cref="IDiskOfPath"/>: the volume that really holds the path (<see cref="VolumePath.PhysicalVolumeOf"/>,
/// which follows SUBST letters, mounted folders and links) and then the disk of that volume
/// (<c>IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS</c>, asked with access 0: it cannot read or write). Anything that does not
/// map to exactly one disk is null, "unknown", which the backup rules refuse: network paths, volumes spread over more
/// than one disk, errors. Only reads; no automated test calls it (it would look at the disks of this PC).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDiskOfPath : IDiskOfPath
{
    private const uint IoctlVolumeGetVolumeDiskExtents = 0x00560000;
    private const uint FileShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const int MaxExtents = 32;

    // VOLUME_DISK_EXTENTS: DWORD count, 4 bytes of padding, then DISK_EXTENT[] (DWORD disk, padding, two LARGE_INTEGER).
    private const int HeaderBytes = 8;
    private const int ExtentBytes = 24;

    public int? DiskNumberOf(string path)
    {
        try
        {
            if (VolumePath.PhysicalVolumeOf(path) is not { } volume) return null;
            // The device is the volume name without its last backslash (with it, the root folder would be opened).
            using var handle = CreateFileW(volume.TrimEnd('\\'), 0, FileShareAll, 0, OpenExisting, 0, 0);
            if (handle.IsInvalid) return null;

            var size = HeaderBytes + MaxExtents * ExtentBytes;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!DeviceIoControl(handle, IoctlVolumeGetVolumeDiskExtents, 0, 0, buffer, (uint)size, out var returned, 0))
                    return null;   // includes ERROR_MORE_DATA: more extents than any single-disk volume would have
                if (returned < HeaderBytes) return null;
                var count = Marshal.ReadInt32(buffer, 0);
                if (count < 1 || count > MaxExtents || returned < HeaderBytes + count * ExtentBytes) return null;

                int? disk = null;
                for (var i = 0; i < count; i++)
                {
                    var number = Marshal.ReadInt32(buffer, HeaderBytes + i * ExtentBytes);
                    if (disk is not null && disk != number) return null;   // spread over more than one disk
                    disk = number;
                }
                return disk;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or ExternalException
                                       or EntryPointNotFoundException or NotSupportedException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint code, nint inBuffer, uint inSize, nint outBuffer, uint outSize, out uint returned, nint overlapped);
}
