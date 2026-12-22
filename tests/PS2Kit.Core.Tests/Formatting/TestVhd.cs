using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>
/// Runs only when the process is elevated AND <c>PS2KIT_TESTE_VHD=1</c>: an ordinary <c>dotnet test</c> never attaches
/// anything. Use scripts/testar-formatacao-vhd.ps1.
/// </summary>
internal sealed class VhdFactAttribute : FactAttribute
{
    public VhdFactAttribute()
    {
        if (!Runs) Skip = SkipText;
    }

    internal const string SkipText = "Só roda num terminal de administrador com PS2KIT_TESTE_VHD=1 (scripts/testar-formatacao-vhd.ps1).";
    internal static bool Runs => OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess && Environment.GetEnvironmentVariable("PS2KIT_TESTE_VHD") == "1";
}

/// <summary>The same rule as <see cref="VhdFactAttribute"/>, for a test with cases.</summary>
internal sealed class VhdTheoryAttribute : TheoryAttribute
{
    public VhdTheoryAttribute()
    {
        if (!VhdFactAttribute.Runs) Skip = VhdFactAttribute.SkipText;
    }
}

/// <summary>
/// A dynamic VHD (or VHDX, for disks above 2 TB) in a new temporary folder, attached without permanent lifetime: closing
/// the handle detaches it, even if the test process dies. The disk number comes only from this handle.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class TestVhd : IDisposable
{
    private readonly string _folder;
    private readonly string _file;
    private SafeFileHandle? _handle;

    public long Size { get; }
    /// <summary>VHDX instead of VHD: the VHD format stops at 2 TB, and the goal "HD interno do PS2" goes up to 16 TB.</summary>
    public bool IsVhdx { get; }
    public int Number { get; private set; } = -1;
    public DiskLog Log { get; }

    /// <summary>What could not be removed; null when everything went away. Set by <see cref="Dispose"/>.</summary>
    public string? Leftover { get; private set; }

    public TestVhd(long size, bool vhdx = false)
    {
        Size = size;
        IsVhdx = vhdx;
        _folder = Path.Combine(Path.GetTempPath(), $"ps2kit-teste-vhd-{Guid.NewGuid():N}");
        _file = Path.Combine(_folder, vhdx ? "teste.vhdx" : "teste.vhd");
        Log = new DiskLog(Path.Combine(_folder, "discos.log"));
    }

    public void Attach()
    {
        if (Directory.Exists(_folder)) throw new InvalidOperationException("The folder of the VHD already exists.");
        Directory.CreateDirectory(_folder);

        // VIRTUAL_STORAGE_TYPE: VHD (2) or VHDX (3), Microsoft.
        var type = new byte[20];
        BinaryPrimitives.WriteInt32LittleEndian(type, IsVhdx ? 3 : 2);
        new Guid("EC984AEC-A0F9-47E9-901F-71415A66345B").TryWriteBytes(type.AsSpan(4));

        // CREATE_VIRTUAL_DISK_PARAMETERS (64-bit), with room for the larger versions of the union. The VHD keeps version 1,
        // as measured since 02/12/2026. The VHDX goes with version 2, whose access mask must be NONE [não conferido: never
        // run, the run needs an administrator]: size @24, block size @32 (0 = default), logical sector @36, physical @40.
        var create = new byte[256];
        BinaryPrimitives.WriteInt32LittleEndian(create, IsVhdx ? 2 : 1);
        BinaryPrimitives.WriteInt64LittleEndian(create.AsSpan(24), Size);
        BinaryPrimitives.WriteInt32LittleEndian(create.AsSpan(36), 512);
        if (IsVhdx) BinaryPrimitives.WriteInt32LittleEndian(create.AsSpan(40), 512);
        const int accessAll = 0x003F0000, accessNone = 0;
        Check(CreateVirtualDisk(type, _file, IsVhdx ? accessNone : accessAll, 0, 0, 0, create, 0, out _handle), "CreateVirtualDisk");

        // ATTACH_VIRTUAL_DISK_PARAMETERS version 1; flags 0 = with drive letter, not permanent, not read-only.
        var attach = new byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(attach, 1);
        Check(AttachVirtualDisk(_handle, 0, 0, 0, attach, 0), "AttachVirtualDisk");
        Number = PhysicalNumber();
        RequireMine();
    }

    private int PhysicalNumber()
    {
        if (_handle is null || _handle.IsInvalid || _handle.IsClosed) throw new InvalidOperationException("The VHD is not attached.");
        var path = new StringBuilder(260);
        var bytes = path.Capacity * 2;
        Check(GetVirtualDiskPhysicalPath(_handle, ref bytes, path), "GetVirtualDiskPhysicalPath");
        var match = PhysicalDrive().Match(path.ToString());
        if (!match.Success) throw new InvalidOperationException("Unexpected path of the VHD: " + path);
        return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Called before every operation that writes. For a moment after a new table the disk may be missing from the
    /// catalog, or not be readable yet (TimeoutException in the end); any wrong value is an InvalidOperationException at once.
    /// </summary>
    public DiskInfo RequireMine()
    {
        IOException? error = null;
        for (var i = 0; ; i++)
        {
            if (Number < 0 || PhysicalNumber() != Number) throw new InvalidOperationException("The number of the VHD changed.");
            List<DiskInfo> found = [];
            try
            {
                found = new WmiDiskCatalog().List().Where(d => d.Number == Number && !d.PartitionsUnread).ToList();
            }
            catch (IOException e)
            {
                error = e; // WMI failed this time: the same as not being there yet
            }
            if (found.Count > 1) throw new InvalidOperationException("Two disks with the number of the VHD.");
            if (found.Count == 1)
            {
                var d = found[0];
                if (d.BusType != 15 || d.SizeBytes != Size || d.IsSystem is not false || d.IsBoot is not false)
                    throw new InvalidOperationException($"Disk {Number} is not the VHD of this test: {Short(d)}");
                return d;
            }
            if (i == 40) throw new TimeoutException("The VHD is not in the catalog.", error);
            Thread.Sleep(500);
        }
    }

    /// <summary>The text ends up in a published result: no serial, no UniqueId.</summary>
    private static string Short(DiskInfo d) => $"number {d.Number}, bus {d.BusType}, {d.SizeBytes} bytes";

    /// <summary>The catalog once it settles on what the test is waiting for.</summary>
    public DiskInfo WaitFor(Func<DiskInfo, bool> ready)
    {
        for (var i = 0; ; i++)
        {
            var d = RequireMine();
            if (ready(d)) return d;
            if (i == 40)
                throw new TimeoutException($"The catalog did not settle: {Short(d)}, VolumesComplete {d.VolumesComplete}, " +
                                                    $"Volumes.Count {d.Volumes.Count}, LayoutId {d.LayoutId ?? "null"}");
            Thread.Sleep(500);
        }
    }

    /// <summary>Bytes the file takes on the disk of the PC now. A dynamic disk only grows with what is written in it.</summary>
    public long FileBytes => new FileInfo(_file).Length;

    public void Dispose()
    {
        try
        {
            _handle?.Dispose(); // detaches
            if (!Directory.Exists(_folder)) return;
            for (var i = 0; File.Exists(_file); i++)
            {
                try { File.Delete(_file); }
                catch (Exception e) when (i < 20 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(500); }
            }
            File.Delete(Log.FilePath);
            Directory.Delete(_folder, recursive: false);
        }
        catch (Exception e)
        {
            Leftover = $"SOBROU a pasta {_folder} ({e.Message}). Reinicie o PC, o que desanexa o VHD, e apague essa pasta.";
        }
    }

    private static void Check(int error, string call)
    {
        if (error != 0) throw new Win32Exception(error, $"{call}: {new Win32Exception(error).Message}");
    }

    [GeneratedRegex(@"^\\\\\.\\PhysicalDrive(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PhysicalDrive();

    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CreateVirtualDisk(
        byte[] type, string path, int access, nint security, int flags, int providerFlags, byte[] parameters, nint overlapped, out SafeFileHandle handle);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    private static extern int AttachVirtualDisk(SafeFileHandle handle, nint security, int flags, int providerFlags, byte[] parameters, nint overlapped);

    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetVirtualDiskPhysicalPath(SafeFileHandle handle, ref int sizeBytes, StringBuilder path);
}
