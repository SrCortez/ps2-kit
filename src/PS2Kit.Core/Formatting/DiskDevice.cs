using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Formatting;

/// <summary>
/// The Windows calls on disk and volume handles. It decides nothing: whoever writes with it proves first, on the same
/// handle, which disk it is (<see cref="WindowsDiskOps"/>). Every failed call is an <see cref="IOException"/>.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class DiskDevice
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 0x3;
    private const uint OpenExisting = 3;
    private const uint WriteThrough = 0x80000000;
    private const uint NoBuffering = 0x20000000;

    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint IoctlStorageGetDeviceNumber = 0x002D1080;
    private const uint IoctlDiskGetLengthInfo = 0x0007405C;
    private const uint IoctlDiskGetDriveLayoutEx = 0x00070050;
    private const uint IoctlDiskIsWritable = 0x00070024;
    private const uint IoctlDiskCreateDisk = 0x0007C058;
    private const uint IoctlDiskSetDriveLayoutEx = 0x0007C054;
    private const uint IoctlDiskDeleteDriveLayout = 0x0007C100;
    private const uint IoctlDiskUpdateProperties = 0x00070140;
    private const uint IoctlVolumeGetVolumeDiskExtents = 0x00560000;
    private const uint FsctlLockVolume = 0x00090018;
    private const uint FsctlDismountVolume = 0x00090020;

    private const int FileProcessIdsUsingFileInformation = 47;

    private const int ErrorInvalidFunction = 1;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorNoMoreFiles = 18;
    private const int ErrorNotSupported = 50;
    private const uint DriveTypeCdRom = 5;
    private const int FileDeviceDisk = 7;

    public enum Access { Query, Read, ReadWrite }

    // ---- disk

    /// <summary>For writing there is no Windows cache in either direction: <see cref="ReadAt"/> asks the device.</summary>
    public static SafeFileHandle OpenDisk(int number, Access access) =>
        Open(string.Create(CultureInfo.InvariantCulture, $@"\\.\PhysicalDrive{number}"), access, access == Access.ReadWrite ? NoBuffering : 0);

    /// <summary>Needs <see cref="Access.Read"/> or more: the length is not given to a query-only handle.</summary>
    public static DiskFacts ReadFacts(SafeFileHandle disk)
    {
        var (bus, serial) = ReadDescriptor(disk);
        var length = Control(disk, IoctlDiskGetLengthInfo, null, 8, "ler o tamanho do disco");
        if (length.Length != 8) throw new IOException("O Windows não informou o tamanho do disco.");
        return new(bus, serial, BitConverter.ToInt64(length), ReadTable(disk));
    }

    public static (int BusType, string? Serial) ReadDescriptor(SafeFileHandle disk) =>
        // STORAGE_PROPERTY_QUERY all zero = StorageDeviceProperty, PropertyStandardQuery.
        DiskNative.ParseDescriptor(Control(disk, IoctlStorageQueryProperty, new byte[12], 4096, "ler a descrição do disco"));

    public static DiskTable ReadTable(SafeFileHandle disk) =>
        DiskNative.ParseTable(Control(disk, IoctlDiskGetDriveLayoutEx, null, 65536, "ler a tabela de partições"));

    public static void RequireWritable(SafeFileHandle disk) => Control(disk, IoctlDiskIsWritable, null, 0, "confirmar que o disco aceita gravação");

    public static void CreateDisk(SafeFileHandle disk, byte[] createDisk) =>
        Control(disk, IoctlDiskCreateDisk, createDisk, 0, "iniciar a tabela de partições");

    public static void SetLayout(SafeFileHandle disk, byte[] layout) =>
        // The output is optional; the size of the input is the one that matters.
        Control(disk, IoctlDiskSetDriveLayoutEx, layout, 0, "gravar a tabela de partições");

    public static void UpdateProperties(SafeFileHandle disk) =>
        Control(disk, IoctlDiskUpdateProperties, null, 0, "avisar o Windows sobre a nova tabela");

    /// <summary>
    /// IOCTL_DISK_DELETE_DRIVE_LAYOUT: Windows forgets the table. Only on a disk already proved, with its volumes locked.
    /// </summary>
    public static void DeleteTable(SafeFileHandle disk) => Control(disk, IoctlDiskDeleteDriveLayout, null, 0, "apagar a tabela de partições antiga");

    /// <summary>
    /// Writes at an absolute position, from memory aligned for any sector size. Windows refuses (access denied) a write over
    /// a mounted volume that nobody locked or dismounted.
    /// </summary>
    public static void WriteAt(SafeFileHandle disk, long offset, byte[] data)
    {
        const int alignment = 4096;
        var memory = Marshal.AllocHGlobal(data.Length + alignment);
        try
        {
            var aligned = (memory + alignment - 1) / alignment * alignment;
            Marshal.Copy(data, 0, aligned, data.Length);
            // The position goes in the call itself, never in a file pointer that could have stayed at 0.
            var at = new Overlapped { Offset = offset };
            if (!WriteFile(disk, aligned, data.Length, out var written, ref at)) throw Error("gravar no disco");
            if (written != data.Length) throw new IOException($"O disco gravou só {written} de {data.Length} bytes.");
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    /// <summary>Reads at an absolute position, into memory aligned for any sector size.</summary>
    public static byte[] ReadAt(SafeFileHandle disk, long offset, int count)
    {
        const int alignment = 4096;
        var memory = Marshal.AllocHGlobal(count + alignment);
        try
        {
            var aligned = (memory + alignment - 1) / alignment * alignment;
            var at = new Overlapped { Offset = offset };
            if (!ReadFile(disk, aligned, count, out var got, ref at)) throw Error("ler o disco");
            if (got != count) throw new IOException($"O disco devolveu só {got} de {count} bytes.");
            var data = new byte[count];
            Marshal.Copy(aligned, data, 0, count);
            return data;
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    public static void Flush(SafeFileHandle disk)
    {
        if (!FlushFileBuffers(disk)) throw Error("descarregar a gravação no disco");
    }

    // ---- volume. "path" is always \\?\Volume{guid}\ , never a drive letter.

    public static SafeFileHandle OpenVolume(string path, Access access) => Open(path.TrimEnd('\\'), access);

    /// <summary>To read the sectors of the volume from the device, not from the Windows cache.</summary>
    public static SafeFileHandle OpenVolumeUncached(string path) => Open(path.TrimEnd('\\'), Access.Read, NoBuffering);

    public static List<VolumeExtent> ReadExtents(SafeFileHandle volume) =>
        DiskNative.ParseExtents(Control(volume, IoctlVolumeGetVolumeDiskExtents, null, 8192, "descobrir em que disco está a partição"));

    public static bool TryLock(SafeFileHandle volume, out IOException? error)
    {
        error = DeviceIoControl(volume, FsctlLockVolume, null, 0, null, 0, out _, 0) ? null : Error("reservar a partição");
        return error is null;
    }

    public static void Dismount(SafeFileHandle lockedVolume) => Control(lockedVolume, FsctlDismountVolume, null, 0, "desmontar a partição");

    /// <summary>
    /// Every volume with a piece on this disk. CD drives and volumes that are no disk at all are skipped; a volume that
    /// cannot say where it lives is an error, because it could be here.
    /// </summary>
    public static Dictionary<string, List<VolumeExtent>> VolumesOnDisk(int number)
    {
        var result = new Dictionary<string, List<VolumeExtent>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in AllVolumes())
        {
            if (GetDriveTypeW(path) == DriveTypeCdRom) continue;
            using var volume = CreateFileW(path.TrimEnd('\\'), 0, ShareReadWrite, 0, OpenExisting, 0, 0);
            if (volume.IsInvalid)
            {
                var error = Error("consultar uma partição");
                if ((error.HResult & 0xFFFF) is ErrorFileNotFound or ErrorPathNotFound) continue; // unplugged meanwhile
                throw error;
            }
            List<VolumeExtent> extents;
            try
            {
                extents = ReadExtents(volume);
            }
            catch (IOException e)
            {
                if (IsElsewhere(volume, number, e)) continue;
                throw;
            }
            if (extents.Any(x => x.Disk == number)) result.Add(path, extents);
        }
        return result;
    }

    /// <summary>For a volume without extents: true only when it surely is not on the disk.</summary>
    private static bool IsElsewhere(SafeFileHandle volume, int number, IOException extentsError)
    {
        var b = new byte[12]; // STORAGE_DEVICE_NUMBER: type, number, partition
        if (DeviceIoControl(volume, IoctlStorageGetDeviceNumber, null, 0, b, b.Length, out var got, 0) && got == b.Length)
            return BitConverter.ToInt32(b) != FileDeviceDisk || BitConverter.ToInt32(b, 4) != number;
        // Neither question makes sense to it: a virtual file system, not a piece of a disk.
        return (extentsError.HResult & 0xFFFF) is ErrorInvalidFunction or ErrorNotSupported;
    }

    private static List<string> AllVolumes()
    {
        var name = new StringBuilder(260);
        var find = FindFirstVolumeW(name, name.Capacity);
        if (find == -1) throw Error("listar as partições");
        try
        {
            var all = new List<string>();
            do all.Add(name.ToString());
            while (FindNextVolumeW(find, name, name.Capacity));
            if (Marshal.GetLastPInvokeError() != ErrorNoMoreFiles) throw Error("listar as partições");
            return all;
        }
        finally
        {
            FindVolumeClose(find);
        }
    }

    /// <summary>Disks that hold the Windows folder. Never empty: an unknown answer is an error.</summary>
    public static List<int> WindowsDisks()
    {
        var path = VolumePath.PhysicalVolumeOf(Environment.SystemDirectory)
            ?? throw new IOException("Não consegui descobrir em que partição está o Windows.");
        using var volume = OpenVolume(path, Access.Query);
        var disks = ReadExtents(volume).Select(e => e.Disk).ToList();
        return disks.Count > 0 ? disks : throw new IOException("Não consegui descobrir em que disco está o Windows.");
    }

    /// <summary>
    /// The 1 to 3 other programs that have this volume (or file) open; empty when there are more, or when Windows does not
    /// say. It only reads, and never throws: it runs while another error is being explained. The asking handle itself is
    /// not in the answer.
    /// </summary>
    public static IReadOnlyList<string> ProgramsUsing(SafeFileHandle handle)
    {
        try
        {
            return DiskNative.FewPrograms(ProcessesUsing(handle), Environment.ProcessId, NameOf);
        }
        catch (Exception)
        {
            return []; // only a help for the user: the error being explained is the one that matters
        }

        static string? NameOf(long id)
        {
            try
            {
                using var process = Process.GetProcessById(checked((int)id));
                return process.ProcessName;
            }
            catch (Exception)
            {
                return null; // ended meanwhile, or protected
            }
        }
    }

    /// <summary>Ids of the processes with another handle to the same volume or file.</summary>
    internal static List<long> ProcessesUsing(SafeFileHandle handle)
    {
        var data = new byte[65536];
        var status = NtQueryInformationFile(handle, new byte[16], data, data.Length, FileProcessIdsUsingFileInformation);
        return status == 0 ? DiskNative.ParseProcessIds(data) : throw new IOException($"O Windows não disse quem usa a partição (0x{status:X8}).");
    }

    public static IReadOnlyList<string> ProgramsUsing(string volumePath)
    {
        try
        {
            using var volume = OpenVolume(volumePath, Access.Read);
            return ProgramsUsing(volume);
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Null when Windows has not recognized a file system there yet.</summary>
    public static (string Label, string FileSystem, int ClusterBytes, uint Serial)? ReadFileSystem(string path, out IOException? error)
    {
        var label = new StringBuilder(261);
        var fileSystem = new StringBuilder(261);
        error = null;
        if (!GetVolumeInformationW(path, label, label.Capacity, out var serial, out _, out _, fileSystem, fileSystem.Capacity)
            || !GetDiskFreeSpaceW(path, out var perCluster, out var sector, out _, out _))
        {
            error = Error("ler o sistema de arquivos");
            return null;
        }
        return (label.ToString(), fileSystem.ToString(), checked((int)(perCluster * sector)), serial);
    }

    // ---- drive letters

    /// <summary><c>G:\</c> or null.</summary>
    public static string? LetterOf(string volumePath)
    {
        var names = new char[4096];
        if (!GetVolumePathNamesForVolumeNameW(volumePath, names, names.Length, out var length)) throw Error("ler a letra da unidade");
        return new string(names, 0, length).Split('\0').FirstOrDefault(n => n.Length == 3 && n[1] == ':');
    }

    /// <summary>The <c>\\?\Volume{guid}\</c> behind a letter or mounted folder; null when there is none.</summary>
    public static string? VolumeOf(string root)
    {
        var name = new StringBuilder(260);
        return GetVolumeNameForVolumeMountPointW(root, name, name.Capacity) ? name.ToString() : null;
    }

    public static bool IsLetterFree(char letter) => (GetLogicalDrives() >> (char.ToUpperInvariant(letter) - 'A') & 1) == 0;

    public static bool TrySetLetter(string root, string volumePath, out IOException? error)
    {
        error = SetVolumeMountPointW(root, volumePath) ? null : Error("dar uma letra à unidade");
        return error is null;
    }

    public static bool TryRemoveLetter(string root) => DeleteVolumeMountPointW(root);

    // ---- plumbing

    private static SafeFileHandle Open(string name, Access access, uint moreFlags = 0)
    {
        var (rights, flags) = access switch
        {
            Access.Query => (0u, 0u),
            Access.Read => (GenericRead, 0u),
            _ => (GenericRead | GenericWrite, WriteThrough),
        };
        var handle = CreateFileW(name, rights, ShareReadWrite, 0, OpenExisting, flags | moreFlags, 0);
        if (!handle.IsInvalid) return handle;
        var error = Error("abrir o disco");
        handle.Dispose();
        throw error;
    }

    /// <summary>Returns only the bytes Windows filled in.</summary>
    private static byte[] Control(SafeFileHandle handle, uint code, byte[]? input, int outputSize, string action)
    {
        var output = outputSize == 0 ? null : new byte[outputSize];
        if (!DeviceIoControl(handle, code, input, input?.Length ?? 0, output, outputSize, out var got, 0)) throw Error(action);
        return output is null ? [] : output[..got];
    }

    /// <summary>Must be called right after the failed call.</summary>
    private static IOException Error(string action)
    {
        var code = Marshal.GetLastPInvokeError();
        return new IOException($"Não consegui {action}: {Marshal.GetPInvokeErrorMessage(code)} (erro do Windows {code})",
            unchecked((int)0x80070000) | code);
    }

    /// <summary>OVERLAPPED: with a synchronous handle it only says where to write.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Overlapped
    {
        public nint Internal;
        public nint InternalHigh;
        public long Offset;
        public nint Event;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint code, byte[]? input, int inputSize, [Out] byte[]? output, int outputSize, out int returned, nint overlapped);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool WriteFile(SafeFileHandle file, nint buffer, int count, out int written, ref Overlapped at);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool ReadFile(SafeFileHandle file, nint buffer, int count, out int read, ref Overlapped at);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool FlushFileBuffers(SafeFileHandle file);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int NtQueryInformationFile(SafeFileHandle file, [Out] byte[] status, [Out] byte[] data, int length, int infoClass);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern nint FindFirstVolumeW(StringBuilder name, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool FindNextVolumeW(nint find, StringBuilder name, int length);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool FindVolumeClose(nint find);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetDriveTypeW(string root);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool GetVolumeInformationW(
        string root, StringBuilder label, int labelLength, out uint serial, out uint maxName, out uint flags, StringBuilder fileSystem, int fileSystemLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool GetDiskFreeSpaceW(string root, out uint sectorsPerCluster, out uint bytesPerSector, out uint free, out uint total);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool GetVolumePathNamesForVolumeNameW(string volume, [Out] char[] names, int length, out int returned);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string root, StringBuilder volume, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool SetVolumeMountPointW(string root, string volume);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool DeleteVolumeMountPointW(string root);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetLogicalDrives();
}
