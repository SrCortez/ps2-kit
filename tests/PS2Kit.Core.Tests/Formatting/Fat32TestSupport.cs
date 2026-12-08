using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>What the native FatFs wrote (tools/fatfs-referencia/gerar-fixtures.ps1), only the non-zero sectors.</summary>
internal sealed record FatFsFixture(
    long Sectors, uint Hidden, int Cluster, string Label, uint Serial, long LastSector, SortedDictionary<long, byte[]> NonZero)
{
    public static string[] Lines(string name)
    {
        using var s = typeof(FatFsFixture).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Fixture not found: " + name);
        using var r = new StreamReader(s);
        return r.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToArray();
    }

    public static FatFsFixture Load(string name)
    {
        var head = new Dictionary<string, string>();
        var sectors = new SortedDictionary<long, byte[]>();
        byte[]? current = null;
        foreach (var line in Lines($"fatfs-{name}.txt"))
        {
            var (key, value) = (line[..line.IndexOf(' ')], line[(line.IndexOf(' ') + 1)..]);
            if (key == "setor") sectors.Add(long.Parse(value, CultureInfo.InvariantCulture), current = new byte[512]);
            else if (current is null) head.Add(key, value);
            else Convert.FromHexString(value).CopyTo(current, int.Parse(key, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }
        return new(long.Parse(head["setores"], CultureInfo.InvariantCulture), uint.Parse(head["ocultos"], CultureInfo.InvariantCulture),
            int.Parse(head["cluster"], CultureInfo.InvariantCulture), head["rotulo"],
            uint.Parse(head["serie"], CultureInfo.InvariantCulture),
            long.Parse(head["ultimo-setor-gravado"], CultureInfo.InvariantCulture), sectors);
    }

    /// <summary>Sectors 0..LastSector of the stream must be exactly what FatFs wrote over a zero-filled file.</summary>
    public void AssertSame(Stream volume)
    {
        var found = new SortedDictionary<long, byte[]>();
        var buffer = new byte[1 << 20];
        volume.Position = 0;
        for (long lba = 0; lba <= LastSector;)
        {
            var n = (int)Math.Min(buffer.Length / 512, LastSector - lba + 1);
            volume.ReadExactly(buffer, 0, n * 512);
            if (buffer.AsSpan(0, n * 512).ContainsAnyExcept((byte)0))
                for (var i = 0; i < n; i++)
                    if (buffer.AsSpan(i * 512, 512).ContainsAnyExcept((byte)0))
                        found.Add(lba + i, buffer.AsSpan(i * 512, 512).ToArray());
            lba += n;
        }
        Assert.Equal(NonZero.Keys, found.Keys);
        foreach (var (lba, bytes) in NonZero)
            Assert.True(bytes.AsSpan().SequenceEqual(found[lba]), $"Sector {lba} differs from FatFs.");
    }
}

/// <summary>A temp file marked sparse BEFORE it gets its size; deleted when closed, unless the caller keeps it.</summary>
internal static class SparseFile
{
    public static FileStream Create(long length, bool keep = false)
    {
        var path = Path.Combine(Path.GetTempPath(), "ps2kit-fat32-" + Guid.NewGuid().ToString("N") + ".img");
        var fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 0,
            keep ? FileOptions.None : FileOptions.DeleteOnClose);
        try
        {
            if (!DeviceIoControl(fs.SafeFileHandle, 0x000900C4 /* FSCTL_SET_SPARSE */, 0, 0, 0, 0, out _, 0))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            fs.SetLength(length);
            return fs;
        }
        catch
        {
            fs.Dispose();
            File.Delete(path);
            throw;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint code, nint input, int inputLength, nint output, int outputLength, out int returned, nint overlapped);
}

/// <summary>Needs NTFS in the temp folder and room for the FATs (zeros written to a sparse file do take space).</summary>
internal class SparseTheoryAttribute : TheoryAttribute
{
    public SparseTheoryAttribute() : this(1) { }

    protected SparseTheoryAttribute(int freeGiB)
    {
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetTempPath())!);
        if (!OperatingSystem.IsWindows() || drive.DriveFormat != "NTFS") Skip = "A pasta temporária não fica num disco NTFS (arquivo esparso).";
        else if (drive.AvailableFreeSpace < (long)freeGiB << 30) Skip = $"Menos de {freeGiB} GB livres no disco da pasta temporária.";
    }
}

/// <summary>Writes hundreds of MB of zeros to the temp folder: only on request.</summary>
internal sealed class BigSparseTheoryAttribute : SparseTheoryAttribute
{
    public BigSparseTheoryAttribute() : base(3)
    {
        if (Environment.GetEnvironmentVariable("PS2KIT_TESTES_GRANDES") != "1")
            Skip = "Grava cerca de 0,8 GB na pasta temporária. Para rodar: variável de ambiente PS2KIT_TESTES_GRANDES=1.";
    }
}

internal static class SevenZip
{
    public static string? Find() =>
        new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432") }
            .Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.Combine(d!, "7-Zip"))
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            .Select(d => Path.Combine(d, "7z.exe")).FirstOrDefault(File.Exists);
}

internal sealed class SevenZipFactAttribute : FactAttribute
{
    public SevenZipFactAttribute()
    {
        if (SevenZip.Find() is null) Skip = "O 7-Zip não está instalado neste computador.";
        else Skip = new SparseTheoryAttribute().Skip;
    }
}

/// <summary>In-memory volume full of old data (0xFF) that records every operation and can fail or call back on one of them.</summary>
internal sealed class RecordingVolume : Stream
{
    private readonly MemoryStream _data;
    private int _index;

    public RecordingVolume(long length)
    {
        _data = new MemoryStream();
        _data.SetLength(length);
        _data.GetBuffer().AsSpan(0, (int)length).Fill(0xFF);
    }

    /// <summary>'W' with the byte offset and the length in bytes, or 'F' (zeros) for a flush.</summary>
    public List<(char Op, long Offset, int Length)> Log { get; } = [];
    public Action<int>? BeforeOperation { get; set; }
    /// <summary>The operation with this index leaves half of its data behind and throws.</summary>
    public int FailAt { get; set; } = -1;

    public byte[] Sector(long lba) => _data.GetBuffer().AsSpan((int)(lba * 512), 512).ToArray();

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        var index = _index++;
        BeforeOperation?.Invoke(index);
        Log.Add(('W', _data.Position, buffer.Length));
        if (index == FailAt)
        {
            _data.Write(buffer[..(buffer.Length / 2)]);
            throw new IOException("Pendrive arrancado.");
        }
        _data.Write(buffer);
    }

    public override void Flush()
    {
        var index = _index++;
        BeforeOperation?.Invoke(index);
        Log.Add(('F', 0, 0));
        if (index == FailAt) throw new IOException("Pendrive arrancado.");
    }

    public override int Read(byte[] buffer, int offset, int count) => _data.Read(buffer, offset, count);
    public override long Seek(long offset, SeekOrigin origin) => _data.Seek(offset, origin);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => true;
    public override long Length => _data.Length;
    public override long Position { get => _data.Position; set => _data.Position = value; }
}

/// <summary>
/// Reads the written bytes back the way a driver does, sharing no code with the program: everything is derived from
/// the boot sector, nothing from Fat32Layout.
/// </summary>
internal sealed record MiniFat32(
    long Total, int SectorsPerCluster, int Reserved, uint FatSectors, uint Hidden, uint Serial, long DataStart, long Clusters, string Label)
{
    public static MiniFat32 Read(Stream volume)
    {
        byte[] At(long lba)
        {
            var b = new byte[512];
            volume.Position = lba * 512;
            volume.ReadExactly(b);
            return b;
        }
        static ushort U16(byte[] b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o));
        static uint U32(byte[] b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));

        var boot = At(0);
        Assert.Equal(0xAA55, U16(boot, 510));
        Assert.Equal(512, U16(boot, 11));
        Assert.Equal(2, boot[16]);
        Assert.Equal(0, U16(boot, 17));
        Assert.Equal(0, U16(boot, 19));
        Assert.Equal(0, U16(boot, 22));
        Assert.Equal("FAT32   "u8.ToArray(), boot[82..90]);

        long total = U32(boot, 32);
        int perCluster = boot[13], reserved = U16(boot, 14);
        var fat = U32(boot, 36);
        var data = reserved + 2L * fat;
        var clusters = (total - data) / perCluster;
        Assert.InRange(clusters, 65525, 0x0FFFFFF5);
        Assert.True(fat * 128L >= clusters + 2, "The FAT is too small for the clusters.");
        Assert.Equal(0, data % perCluster);

        int infoAt = U16(boot, 48), backupAt = U16(boot, 50);
        Assert.Equal(boot, At(backupAt));
        var info = At(infoAt);
        Assert.Equal(info, At(backupAt + infoAt));
        Assert.Equal(0x41615252u, U32(info, 0));
        Assert.Equal(0x61417272u, U32(info, 484));
        Assert.Equal(clusters - 1, U32(info, 488));
        Assert.Equal(0xAA550000u, U32(info, 508));

        var root = U32(boot, 44);
        Assert.Equal(2u, root);
        foreach (var start in new long[] { reserved, reserved + fat })
        {
            var head = At(start);
            Assert.Equal(0x0FFFFFF8u, U32(head, 0) & 0x0FFFFFFF);
            Assert.Equal(0x0FFFFFFFu, U32(head, 4) & 0x0FFFFFFF);
            Assert.Equal(0x0FFFFFFFu, U32(head, 8) & 0x0FFFFFFF);
            Assert.False(head.AsSpan(12).ContainsAnyExcept((byte)0));
        }

        var dir = At(data + (root - 2) * perCluster);
        var label = dir[11] == 0x08 ? System.Text.Encoding.ASCII.GetString(dir, 0, 11).TrimEnd() : "";
        return new(total, perCluster, reserved, fat, U32(boot, 28), U32(boot, 67), data, clusters, label);
    }
}
