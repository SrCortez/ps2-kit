using System.Buffers.Binary;
using System.Text;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>
/// Test-only card maker and reader. It starts from the empty card of <see cref="VmcImage"/> and writes saves with offsets
/// written here, never with the program's own memory card code (McEntry, McCard, McCardEditor): a misunderstanding of the
/// format in the program must not be repeated by the test. The content is invented.
/// </summary>
internal sealed class CardBuilder
{
    public const int Cluster = 1024;
    public static readonly DateTimeOffset Made = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    public byte[] Bytes { get; }

    private CardBuilder(byte[] bytes) => Bytes = bytes;

    public static async Task<CardBuilder> NewAsync(int mb)
    {
        using var ms = new MemoryStream();
        await VmcImage.WriteAsync(ms, mb, Made.UtcDateTime, CancellationToken.None);
        return new CardBuilder(ms.ToArray());
    }

    public static CardBuilder From(byte[] bytes) => new((byte[])bytes.Clone());

    // ---- superblock ----
    public int Clusters => (int)U32(48);
    public int AllocOffset => (int)U32(52);
    public int AllocEnd => (int)U32(56);
    public int Limit => Math.Min(AllocEnd, Clusters / 1000 * 1000 + 1);

    public uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(offset));
    public void SetU32(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Bytes.AsSpan(offset), value);
    public ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(offset));
    public void SetU16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Bytes.AsSpan(offset), value);

    // ---- FAT ----
    public int FatEntryOffset(int rel)
    {
        int i = rel / 256;
        int ifc = (int)U32(80 + i / 256 * 4);
        int fatCluster = (int)U32(ifc * Cluster + i % 256 * 4);
        return fatCluster * Cluster + rel % 256 * 4;
    }

    public uint Fat(int rel) => U32(FatEntryOffset(rel));
    public void SetFat(int rel, uint value) => SetU32(FatEntryOffset(rel), value);
    public int Abs(int rel) => (AllocOffset + rel) * Cluster;

    public List<int> Chain(int first)
    {
        var list = new List<int>();
        for (int c = first; ; )
        {
            list.Add(c);
            var v = Fat(c);
            if (v == 0xFFFFFFFF) return list;
            c = (int)(v & 0x7FFFFFFF);
            if (list.Count > AllocEnd) throw new InvalidOperationException("cycle in the test card");
        }
    }

    private int Allocate()
    {
        for (int c = 1; c < Limit; c++)
            if ((Fat(c) & 0x80000000) == 0) { SetFat(c, 0xFFFFFFFF); return c; }
        throw new InvalidOperationException("test card full");
    }

    private List<int> AllocateChain(int count)
    {
        var list = new List<int>();
        for (int i = 0; i < count; i++)
        {
            var c = Allocate();
            if (list.Count > 0) SetFat(list[^1], 0x80000000u | (uint)c);
            list.Add(c);
        }
        return list;
    }

    // ---- entries ----
    public static ulong Date(DateTimeOffset when)
    {
        var t = when.ToOffset(TimeSpan.FromHours(9));
        var b = new byte[8];
        b[1] = (byte)t.Second; b[2] = (byte)t.Minute; b[3] = (byte)t.Hour; b[4] = (byte)t.Day; b[5] = (byte)t.Month;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), (ushort)t.Year);
        return BitConverter.ToUInt64(b);
    }

    public void WriteEntry(int at, ushort mode, uint length, uint cluster, uint dirEntry, ulong date, string name, uint attributes = 0)
    {
        Bytes.AsSpan(at, 512).Clear();
        SetU16(at, mode);
        SetU32(at + 4, length);
        BinaryPrimitives.WriteUInt64LittleEndian(Bytes.AsSpan(at + 8), date);
        SetU32(at + 16, cluster);
        SetU32(at + 20, dirEntry);
        BinaryPrimitives.WriteUInt64LittleEndian(Bytes.AsSpan(at + 24), date);
        SetU32(at + 32, attributes);
        Encoding.ASCII.GetBytes(name, Bytes.AsSpan(at + 64));
    }

    public string NameAt(int at)
    {
        var raw = Bytes.AsSpan(at + 64, 32);
        var end = raw.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? raw : raw[..end]);
    }

    public int RootLength => (int)U32(Abs(0) + 4);

    /// <summary>Byte offset of the entry <paramref name="index"/> of a folder whose chain starts at <paramref name="first"/>.</summary>
    public int EntryOffset(int first, int index) => Abs(Chain(first)[index / 2]) + index % 2 * 512;

    public int RootEntry(string folder)
    {
        for (int i = 2; i < RootLength; i++)
        {
            var at = EntryOffset(0, i);
            if ((U16(at) & 0x8000) != 0 && NameAt(at) == folder) return at;
        }
        throw new InvalidOperationException("no such save in the test card");
    }

    public int FolderCluster(string folder) => (int)U32(RootEntry(folder) + 16);

    public int FileEntry(string folder, string name)
    {
        var root = RootEntry(folder);
        int first = (int)U32(root + 16), count = (int)U32(root + 4);
        for (int i = 2; i < count; i++)
        {
            var at = EntryOffset(first, i);
            if ((U16(at) & 0x8000) != 0 && NameAt(at) == name) return at;
        }
        throw new InvalidOperationException("no such file in the test card");
    }

    public int FileCluster(string folder, string name) => (int)U32(FileEntry(folder, name) + 16);

    /// <summary>Adds a save at the end of the root (growing it when needed). Returns its index in the root.</summary>
    public int AddSave(string folder, (string Name, byte[] Data)[] files, DateTimeOffset when)
    {
        var date = Date(when);
        var data = files.Select(f => AllocateChain((f.Data.Length + Cluster - 1) / Cluster)).ToList();
        for (int i = 0; i < files.Length; i++)
            for (int k = 0; k < data[i].Count; k++)
            {
                var n = Math.Min(Cluster, files[i].Data.Length - k * Cluster);
                Bytes.AsSpan(Abs(data[i][k]), Cluster).Clear();
                files[i].Data.AsSpan(k * Cluster, n).CopyTo(Bytes.AsSpan(Abs(data[i][k])));
            }

        int rootIndex = RootLength;
        var rootChain = Chain(0);
        if (rootIndex / 2 >= rootChain.Count)
        {
            var grown = Allocate();
            SetFat(rootChain[^1], 0x80000000u | (uint)grown);
            Bytes.AsSpan(Abs(grown), Cluster).Clear();
        }

        var dir = AllocateChain((files.Length + 2 + 1) / 2);
        foreach (var c in dir) Bytes.AsSpan(Abs(c), Cluster).Clear();
        int Entry(int index) => Abs(dir[index / 2]) + index % 2 * 512;
        WriteEntry(Entry(0), 0x8427, 0, 0, (uint)rootIndex, date, ".");
        WriteEntry(Entry(1), 0x8427, 0, 0, 0, date, "..");
        for (int i = 0; i < files.Length; i++)
            WriteEntry(Entry(i + 2), 0x8497, (uint)files[i].Data.Length, data[i].Count > 0 ? (uint)data[i][0] : 0xFFFFFFFF, 0, date, files[i].Name);

        WriteEntry(EntryOffset(0, rootIndex), 0x8427, (uint)(files.Length + 2), (uint)dir[0], 0, date, folder);
        SetU32(Abs(0) + 4, (uint)(rootIndex + 1));
        return rootIndex;
    }

    /// <summary>Deletes like a console does: the root entry loses 0x8000 and the clusters lose bit 31 (the old links stay).</summary>
    public void DeleteSave(string folder)
    {
        var at = RootEntry(folder);
        var clusters = new List<int>();
        int first = (int)U32(at + 16), count = (int)U32(at + 4);
        clusters.AddRange(Chain(first));
        for (int i = 2; i < count; i++)
        {
            var e = EntryOffset(first, i);
            if (U32(e + 4) > 0) clusters.AddRange(Chain((int)U32(e + 16)));
        }
        foreach (var c in clusters) SetFat(c, Fat(c) & 0x7FFFFFFF);
        SetU16(at, (ushort)(U16(at) & 0x7FFF));
    }

    /// <summary>The bytes of a file, read with this builder's own offsets.</summary>
    public byte[] ReadFile(string folder, string name)
    {
        var at = FileEntry(folder, name);
        var length = (int)U32(at + 4);
        var data = new byte[length];
        if (length == 0) return data;
        var chain = Chain((int)U32(at + 16));
        for (int k = 0; k * Cluster < length; k++)
            Bytes.AsSpan(Abs(chain[k]), Math.Min(Cluster, length - k * Cluster)).CopyTo(data.AsSpan(k * Cluster));
        return data;
    }

    /// <summary>Folder names of the live saves of the root, in order.</summary>
    public List<string> SaveNames()
    {
        var list = new List<string>();
        for (int i = 2; i < RootLength; i++)
        {
            var at = EntryOffset(0, i);
            if ((U16(at) & 0x8020) == 0x8020) list.Add(NameAt(at));
        }
        return list;
    }

    /// <summary>A synthetic icon.sys: <c>PS2D</c>, line break at 6, title at 192 in Shift-JIS.</summary>
    public static byte[] Icon(string line1, string line2)
    {
        var sjis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        var b = new byte[964];
        Encoding.ASCII.GetBytes("PS2D", b);
        var first = sjis.GetBytes(line1);
        var second = sjis.GetBytes(line2);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), (ushort)first.Length);
        first.CopyTo(b, 192);
        second.CopyTo(b, 192 + first.Length);
        return b;
    }

    public static byte[] Data(int length, int seed)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }
}
