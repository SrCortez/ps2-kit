using System.Buffers.Binary;
using System.Text;

namespace PS2Kit.Core.GameConfig;

/// <summary>What <see cref="VmcImage.Read"/> found in a valid virtual memory card file.</summary>
public sealed record VmcInfo(string Name, int SizeMb);

/// <summary>One virtual memory card on the stick, as listed for the user.</summary>
public sealed record VmcEntry(string Name, int SizeMb, bool Valid, bool Fragmented);

/// <summary>
/// Writes and reads the virtual memory card image OPL uses (<c>VMC/&lt;name&gt;.bin</c>): a fully formatted PS2 memory card
/// without ECC, 1 KiB clusters, written front to back in one go (so it can land in a single extent on the stick).
/// </summary>
public static class VmcImage
{
    /// <summary>Sizes offered to the user, in MB.</summary>
    public static readonly int[] Sizes = [8, 16, 32, 64];

    private const int ClusterSize = 1024;
    private const int PageSize = 512;
    private const int PagesPerCluster = 2;
    private const int BlockPages = 16;
    private const int ClustersPerBlock = BlockPages / PagesPerCluster;       // 8
    private const int FatEntriesPerCluster = ClusterSize / 4;                // 256
    private const int FirstIfcCluster = BlockPages / 2;                      // 8
    private const int SuperblockSize = 384;
    private const string Magic = "Sony PS2 Memory Card Format ";
    private const string Version = "1.2.0.0";
    private const uint Free = 0x7FFFFFFF;

    /// <summary>Writes the whole formatted image (<paramref name="sizeMb"/> MB) to <paramref name="s"/>, sequentially.</summary>
    public static async Task WriteAsync(Stream s, int sizeMb, DateTime now, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sizeMb, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sizeMb, 1024);

        var clusters = sizeMb * 1024;
        var fatLength = (clusters * 4 - 1) / ClusterSize + 1;
        var ifcLength = (fatLength * 4 - 1) / ClusterSize + 1;
        if (ifcLength > 32) { ifcLength = 32; fatLength = FatEntriesPerCluster * 32; }

        var firstFat = FirstIfcCluster + ifcLength;
        var allocOffset = firstFat + fatLength;
        var allocatableEnd = (clusters / ClustersPerBlock - 2) * ClustersPerBlock;   // the last 2 blocks are backups
        var allocEnd = allocatableEnd - allocOffset;
        // The formatter writes FAT clusters only while there is allocatable space left; any extra one stays erased (0xFF).
        var fatWritten = Math.Min(fatLength, (allocatableEnd - allocOffset + FatEntriesPerCluster - 1) / FatEntriesPerCluster);

        var erased = new byte[16 * ClusterSize];
        Array.Fill(erased, (byte)0xFF);
        var cluster = new byte[ClusterSize];

        // Cluster 0: superblock, rest of the cluster erased.
        Array.Fill(cluster, (byte)0xFF);
        var sb = cluster.AsSpan(0, SuperblockSize);
        sb.Clear();
        Encoding.ASCII.GetBytes(Magic + Version, sb);
        BinaryPrimitives.WriteInt16LittleEndian(sb[40..], PageSize);
        BinaryPrimitives.WriteUInt16LittleEndian(sb[42..], PagesPerCluster);
        BinaryPrimitives.WriteUInt16LittleEndian(sb[44..], BlockPages);
        BinaryPrimitives.WriteUInt32LittleEndian(sb[48..], (uint)clusters);
        BinaryPrimitives.WriteUInt32LittleEndian(sb[52..], (uint)allocOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(sb[56..], (uint)allocEnd);
        BinaryPrimitives.WriteUInt32LittleEndian(sb[60..], 0);                                      // rootdir_cluster
        BinaryPrimitives.WriteUInt32LittleEndian(sb[64..], (uint)(clusters / ClustersPerBlock - 1)); // backup_block1
        BinaryPrimitives.WriteUInt32LittleEndian(sb[68..], (uint)(clusters / ClustersPerBlock - 2)); // backup_block2
        for (var i = 0; i < 32; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(sb[(80 + i * 4)..], i < ifcLength ? (uint)(FirstIfcCluster + i) : 0xFFFFFFFF);
            BinaryPrimitives.WriteUInt32LittleEndian(sb[(208 + i * 4)..], 0xFFFFFFFF);              // bad_block_list
        }
        sb[336] = 2;     // cardtype
        sb[337] = 0x2B;  // cardflags
        BinaryPrimitives.WriteUInt32LittleEndian(sb[340..], ClusterSize);
        BinaryPrimitives.WriteUInt32LittleEndian(sb[344..], FatEntriesPerCluster);
        BinaryPrimitives.WriteUInt32LittleEndian(sb[348..], ClustersPerBlock);
        BinaryPrimitives.WriteUInt32LittleEndian(sb[352..], 1);                                     // cardform: fully formatted
        BinaryPrimitives.WriteUInt32LittleEndian(sb[368..], (uint)(clusters / 1000 * 1000 + 1));    // max_allocatable_clusters
        BinaryPrimitives.WriteUInt32LittleEndian(sb[380..], 0xFFFFFFFF);                            // unknown5
        await s.WriteAsync(cluster, ct);

        // Clusters 1..7 stay erased.
        await WriteErasedAsync(s, erased, FirstIfcCluster - 1, ct);

        // Indirect FAT clusters: absolute numbers of the FAT clusters, unused slots zero.
        var ifc = new uint[ifcLength * FatEntriesPerCluster];
        for (var j = 0; j < fatLength; j++) ifc[j] = (uint)(firstFat + j);
        for (var z = 0; z < ifcLength; z++)
        {
            cluster.AsSpan().Clear();
            for (var k = 0; k < FatEntriesPerCluster; k++)
                BinaryPrimitives.WriteUInt32LittleEndian(cluster.AsSpan(k * 4), ifc[z * FatEntriesPerCluster + k]);
            await s.WriteAsync(cluster, ct);
        }

        // FAT clusters: every allocatable cluster free, entry 0 (the root directory) ends its chain, the tail past the end is zero.
        for (var f = 0; f < fatLength; f++)
        {
            ct.ThrowIfCancellationRequested();
            if (f >= fatWritten)
            {
                await s.WriteAsync(erased.AsMemory(0, ClusterSize), ct);
                continue;
            }
            cluster.AsSpan().Clear();
            var count = Math.Min(FatEntriesPerCluster, allocEnd - f * FatEntriesPerCluster);
            for (var k = 0; k < count; k++) BinaryPrimitives.WriteUInt32LittleEndian(cluster.AsSpan(k * 4), Free);
            if (f == 0) BinaryPrimitives.WriteUInt32LittleEndian(cluster, 0xFFFFFFFF);
            await s.WriteAsync(cluster, ct);
        }

        // Root directory: "." and ".." (512 bytes each, the rest zero).
        cluster.AsSpan().Clear();
        WriteDirEntry(cluster.AsSpan(0, 512), 0x8427, ".", now);
        WriteDirEntry(cluster.AsSpan(512, 512), 0xA426, "..", now);
        await s.WriteAsync(cluster, ct);

        // Everything else is erased.
        await WriteErasedAsync(s, erased, clusters - allocOffset - 1, ct);
        await s.FlushAsync(ct);
    }

    private static async Task WriteErasedAsync(Stream s, byte[] erased, int clusters, CancellationToken ct)
    {
        var left = (long)clusters * ClusterSize;
        while (left > 0)
        {
            ct.ThrowIfCancellationRequested();
            var n = (int)Math.Min(left, erased.Length);
            await s.WriteAsync(erased.AsMemory(0, n), ct);
            left -= n;
        }
    }

    private static void WriteDirEntry(Span<byte> e, ushort mode, string name, DateTime now)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(e, mode);
        BinaryPrimitives.WriteUInt32LittleEndian(e[4..], 2);       // length: number of entries
        WriteDate(e.Slice(8, 8), now);                              // created
        WriteDate(e.Slice(24, 8), now);                             // modified
        Encoding.ASCII.GetBytes(name, e[64..]);
    }

    /// <summary>Memory card timestamp: reserved, second, minute, hour, day, month (all decimal), year as u16.</summary>
    private static void WriteDate(Span<byte> d, DateTime t)
    {
        d[1] = (byte)t.Second;
        d[2] = (byte)t.Minute;
        d[3] = (byte)t.Hour;
        d[4] = (byte)t.Day;
        d[5] = (byte)t.Month;
        BinaryPrimitives.WriteUInt16LittleEndian(d[6..], (ushort)t.Year);
    }

    /// <summary>The card's name and size, or null when the file is not a virtual memory card OPL would accept.</summary>
    public static VmcInfo? Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = fs.Length;
            if (length < 1048576 || length % 1048576 != 0 || length > 1024L * 1048576) return null;
            var sb = new byte[SuperblockSize];
            fs.ReadExactly(sb);
            if (Encoding.ASCII.GetString(sb, 0, 27) != Magic[..27]) return null;
            if (sb[336] != 2) return null;
            long pageSize = BinaryPrimitives.ReadInt16LittleEndian(sb.AsSpan(40));
            long pagesPerCluster = BinaryPrimitives.ReadUInt16LittleEndian(sb.AsSpan(42));
            long clusters = BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(48));
            if (pageSize * pagesPerCluster * clusters != length) return null;
            return new VmcInfo(Path.GetFileNameWithoutExtension(path), (int)(length / 1048576));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return null;
        }
    }
}
