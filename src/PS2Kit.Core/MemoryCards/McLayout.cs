using System.Buffers.Binary;
using System.Text;

namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// The numbers of the superblock, already checked against each other: nothing here is assumed from the card size.
/// <see cref="UsableEnd"/> (relative to <see cref="AllocOffset"/>, exclusive) is where the console stops allocating:
/// <c>Clusters / 1000 * 1000 + 1</c> clusters counted from <see cref="AllocOffset"/>, skipping bad blocks, never past
/// <see cref="AllocEnd"/>; <see cref="UsableClusters"/> is how many were counted.
/// </summary>
internal sealed record McLayout(int Clusters, int AllocOffset, int AllocEnd, int BackupBlock1, int BackupBlock2,
    IReadOnlyList<int> IndirectClusters, IReadOnlyList<int> BadBlocks, int UsableEnd, int UsableClusters)
{
    public const int ClusterSize = 1024, PageSize = 512, ClustersPerBlock = 8, PagesPerBlock = 16;
    public const int FatEntriesPerCluster = ClusterSize / 4;
    private const string Magic = "Sony PS2 Memory Card Format ";
    private const string Version = "1.2.0.0";
    private const uint Empty = 0xFFFFFFFF;

    /// <summary>FAT clusters needed to cover <see cref="AllocEnd"/> entries.</summary>
    public int FatClusters => (AllocEnd + FatEntriesPerCluster - 1) / FatEntriesPerCluster;

    public bool IsBadCluster(int relative) => BadBlocks.Contains((AllocOffset + relative) / ClustersPerBlock);

    /// <summary>
    /// Reads the first page. Throws <see cref="MemoryCardProblem.NotFormatted"/> (all 0xFF), <see cref="MemoryCardProblem.NotAMemoryCard"/>,
    /// <see cref="MemoryCardProblem.UnsupportedLayout"/>, <see cref="MemoryCardProblem.UnsupportedSize"/> or <see cref="MemoryCardProblem.CardDamaged"/>.
    /// </summary>
    public static McLayout Read(ReadOnlySpan<byte> firstPage)
    {
        if (firstPage.Length < PageSize) throw Fail(MemoryCardProblem.NotAMemoryCard, "shorter than a page");
        var page = firstPage[..PageSize];
        if (!page.ContainsAnyExcept((byte)0xFF)) throw Fail(MemoryCardProblem.NotFormatted, "first page erased");
        if (!page[..Magic.Length].SequenceEqual(Encoding.ASCII.GetBytes(Magic))) throw Fail(MemoryCardProblem.NotAMemoryCard, "no signature");
        if (!page.Slice(28, Version.Length).SequenceEqual(Encoding.ASCII.GetBytes(Version))) throw Fail(MemoryCardProblem.UnsupportedLayout, "version");

        int pageSize = BinaryPrimitives.ReadUInt16LittleEndian(page[40..]);
        int pagesPerCluster = BinaryPrimitives.ReadUInt16LittleEndian(page[42..]);
        int pagesPerBlock = BinaryPrimitives.ReadUInt16LittleEndian(page[44..]);
        if (pageSize != PageSize || pagesPerCluster != 2 || pagesPerBlock != PagesPerBlock || page[336] != 2 || (page[337] & 0x10) != 0)
            throw Fail(MemoryCardProblem.UnsupportedLayout, "geometry, type or erase flag");

        var clusters = BinaryPrimitives.ReadUInt32LittleEndian(page[48..]);
        if (clusters is < 1024 or > 65536 || clusters % 1024 != 0) throw Fail(MemoryCardProblem.UnsupportedSize, $"clusters {clusters}");
        int blocks = (int)clusters / ClustersPerBlock;

        var allocOffset = BinaryPrimitives.ReadUInt32LittleEndian(page[52..]);
        var allocEnd = BinaryPrimitives.ReadUInt32LittleEndian(page[56..]);
        var root = BinaryPrimitives.ReadUInt32LittleEndian(page[60..]);
        var backup1 = BinaryPrimitives.ReadUInt32LittleEndian(page[64..]);
        var backup2 = BinaryPrimitives.ReadUInt32LittleEndian(page[68..]);
        if (allocOffset < 2 || allocOffset >= clusters || allocEnd < 1 || allocEnd >= clusters || root != 0)
            throw Fail(MemoryCardProblem.CardDamaged, "alloc_offset, alloc_end or root");
        if (backup1 >= blocks || backup2 >= blocks || backup1 == backup2)
            throw Fail(MemoryCardProblem.CardDamaged, "backup blocks");
        if ((long)allocOffset + allocEnd > Math.Min(backup1, backup2) * (long)ClustersPerBlock)
            throw Fail(MemoryCardProblem.CardDamaged, "allocatable area over the backup blocks");

        int fatClusters = ((int)allocEnd + FatEntriesPerCluster - 1) / FatEntriesPerCluster;
        int indirectNeeded = (fatClusters + FatEntriesPerCluster - 1) / FatEntriesPerCluster;
        if (indirectNeeded > 32) throw Fail(MemoryCardProblem.CardDamaged, "indirect FAT too long");
        var indirect = new List<int>(indirectNeeded);
        for (int i = 0; i < indirectNeeded; i++)
        {
            var c = BinaryPrimitives.ReadUInt32LittleEndian(page[(80 + i * 4)..]);
            if (c < 1 || c >= allocOffset || indirect.Contains((int)c)) throw Fail(MemoryCardProblem.CardDamaged, "indirect FAT cluster");
            indirect.Add((int)c);
        }

        var bad = new List<int>();
        for (int i = 0; i < 32; i++)
        {
            var b = BinaryPrimitives.ReadUInt32LittleEndian(page[(208 + i * 4)..]);
            if (b == Empty) continue;
            if (b >= blocks) throw Fail(MemoryCardProblem.CardDamaged, "bad block out of the card");
            if (!bad.Contains((int)b)) bad.Add((int)b);
        }

        int limit = (int)clusters / 1000 * 1000 + 1, counted = 0, usableEnd = 0;
        for (int rel = 0; rel < allocEnd && counted < limit; rel++)
        {
            usableEnd = rel + 1;
            if (!bad.Contains((int)((allocOffset + rel) / ClustersPerBlock))) counted++;
        }

        return new McLayout((int)clusters, (int)allocOffset, (int)allocEnd, (int)backup1, (int)backup2, indirect, bad, usableEnd, counted);
    }

    private static MemoryCardException Fail(MemoryCardProblem p, string detail) => new(p, "Superblock: " + detail);
}
