using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PS2Kit.Core.Games;

/// <summary>A CD/DVD reader of this computer. <paramref name="Letter"/> is like <c>E:</c>.</summary>
public sealed record OpticalDrive(string Letter, string Label, bool HasDisc);

/// <summary>The CD/DVD readers and a read-only stream over the disc in one of them. Nothing here ever writes.</summary>
public static class OpticalDrives
{
    private const uint IoctlDiskGetLengthInfo = 0x0007405C;

    public static IReadOnlyList<OpticalDrive> List()
    {
        var result = new List<OpticalDrive>();
        DriveInfo[] all;
        try { all = DriveInfo.GetDrives(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return result; }
        foreach (var d in all)
        {
            try
            {
                if (d.DriveType != DriveType.CDRom) continue;
                var letter = d.Name.TrimEnd('\\', '/');
                var ready = d.IsReady;
                result.Add(new OpticalDrive(letter, ready ? d.VolumeLabel : "", ready));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* skip a reader that will not answer */ }
        }
        return result;
    }

    /// <summary><c>\\.\E:</c>: the raw volume of a reader.</summary>
    public static bool IsDevicePath(string path) =>
        path is { Length: 6 } && path.StartsWith(@"\\.\", StringComparison.Ordinal) && char.IsAsciiLetter(path[4]) && path[5] == ':';

    public static string DevicePath(string letter) => @"\\.\" + char.ToUpperInvariant(letter[0]) + ":";

    /// <summary>Opens the disc for reading only; the stream length is the disc size and any range can be read.</summary>
    public static Stream Open(string devicePath)
    {
        var letter = devicePath.Length >= 6 ? devicePath.Substring(4, 2).ToUpperInvariant() : devicePath;
        if (!OperatingSystem.IsWindows() || !IsDevicePath(devicePath)) throw new DiscReadException(letter, null);

        SafeFileHandle? handle = null;
        try
        {
            handle = File.OpenHandle(devicePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = GetLength(handle);
            var stream = new FileStream(handle, FileAccess.Read, 0);
            return new SectorAlignedStream(stream, length, drive: letter);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        {
            handle?.Dispose();
            throw new DiscReadException(letter, e);
        }
        catch
        {
            handle?.Dispose();
            throw;
        }
    }

    private static long GetLength(SafeFileHandle handle)
    {
        if (!DeviceIoControl(handle, IoctlDiskGetLengthInfo, IntPtr.Zero, 0, out long length, sizeof(long), out _, IntPtr.Zero)
            || length <= 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return length;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr inBuffer, int inSize,
        out long outBuffer, int outSize, out int returned, IntPtr overlapped);
}
