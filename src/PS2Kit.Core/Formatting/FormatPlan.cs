using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Formatting;

/// <summary>Numbers of one formatting, computed from the disk. Pure arithmetic: touches nothing.</summary>
/// <param name="UseGpt">Only for a goal that allows it, and only when MBR cannot reach the end of the disk.</param>
public sealed record FormatPlan(FormatProfile Profile, long OffsetBytes, long PartitionBytes, int ClusterBytes, bool UseOwnFat32, bool UseGpt = false)
{
    private const long MiB = 1_048_576;
    /// <summary>
    /// Above this size some versions of Windows may refuse to format FAT32 (build 26300 did 64 GB in our measurement). Our own
    /// writer only knows 512-byte sectors, so FAT32 above this on another sector size is refused.
    /// </summary>
    private const long WindowsFat32Limit = 34_359_738_368;
    /// <summary>exFAT is not offered below 512 MiB of partition: such drives are not useful for games.</summary>
    private const long ExFatMinPartition = 512 * MiB;
    /// <summary>
    /// Up to this partition the internal PS2 hard disk gets 32 KB clusters, above it 128 KB: what Windows is expected to choose
    /// by default for exFAT, the "Default" the OPL manual asks for. Not measured yet (docs/medicoes/2026-12-17-cluster-padrao-exfat.md).
    /// </summary>
    private const long SmallExFatPartition = 34_359_738_368;
    private const int SmallExFatCluster = 32768;
    private const int MinFat32Clusters = 65525;
    private const int ReservedSectors = 32;
    private const int MinCluster = 4096;

    /// <summary>Size of the temporary FAT32 that an exFAT partition carries until Windows formats over it. Never above the partition.</summary>
    private const long TemporaryFat32 = ExFatMinPartition;

    /// <summary>
    /// The FAT32 written before the partition table exists: the final one, or for exFAT a small temporary one. Null when the
    /// sector is not of 512 bytes: there Windows formats the new partition directly.
    /// </summary>
    internal Fat32Layout? EarlyFat32(int sectorSize) =>
        sectorSize != Fat32Layout.SectorSize ? null
        : Fat32Layout.Compute(UseOwnFat32 ? PartitionBytes : TemporaryFat32, UseOwnFat32 ? ClusterBytes : MinCluster);

    /// <summary>
    /// The only exception to "never force" (decided by the owner of the project on 02/12/2026): the Windows Format that puts
    /// exFAT over the provisional FAT32 of this very formatting. That volume is ours, new and empty, so nothing of the user
    /// can be lost in it. See docs/formatacao.md.
    /// </summary>
    /// <param name="provisionalIsThere">The volume was just read and carries the serial this formatting wrote.</param>
    internal bool MayForceFormat(int sectorSize, bool provisionalIsThere) =>
        Profile.FileSystem == "exFAT" && sectorSize == Fat32Layout.SectorSize && provisionalIsThere;

    public static FormatPlan Create(DiskInfo d, FormatProfile p)
    {
        // Fail closed: a sector size we do not know is never guessed.
        var sector = d.LogicalSectorSize;
        if (sector != 512 && sector != 4096)
            throw new NotSupportedException(
                Texts.FormatPlan_Create);

        // The PS2 reads its hard disk in blocks of 512 bytes (ps2sdk, atad): with 4096 it would not find the partition.
        if (p.AllowsGpt && sector != 512)
            throw new NotSupportedException(
                Texts.FormatPlan_Create2);
        if (p.AllowsGpt && d.SizeBytes > p.MaxDiskBytes)
            throw new NotSupportedException(DiskPolicy.Over16Tb);

        // 1 MiB offset + 1 MiB free at the end + at least 1 MiB of partition. Checked before any subtraction
        // so a negative size can never overflow.
        if (d.SizeBytes < 3 * MiB)
            throw new NotSupportedException(Texts.FormatPlan_Create3);

        // Largest whole number of MiB after the 1 MiB offset that leaves 1 MiB free at the end.
        var partition = checked((d.SizeBytes - 2 * MiB) / MiB * MiB);

        // MBR keeps start and length in 32 bits, counted in sectors; the end must fit as well. A disk of exactly 2 TiB is still MBR.
        var pastMbr = (MiB + partition) / sector > uint.MaxValue;
        if (pastMbr && !p.AllowsGpt)
            throw new NotSupportedException(
                Texts.FormatPlan_Create4);

        var fat32 = p.FileSystem == "FAT32";
        if (!fat32 && partition < ExFatMinPartition)
            throw new NotSupportedException(
                Texts.FormatPlan_Create5);

        var own = fat32 && sector == 512;
        if (fat32 && !own && partition > WindowsFat32Limit)
            throw new NotSupportedException(
                Texts.FormatPlan_Create6);

        var cluster = p.ClusterBytes;
        if (p.Id == ProfileId.Ps2HddExFat && partition <= SmallExFatPartition) cluster = SmallExFatCluster;
        if (fat32)
        {
            while (cluster > MinCluster && Fat32Clusters(partition, cluster, sector) < MinFat32Clusters) cluster /= 2;
            if (Fat32Clusters(partition, cluster, sector) < MinFat32Clusters)
                throw new NotSupportedException(
                    TextFormat.With(Texts.FormatPlan_Create7, MinFat32Mib(sector)));
        }

        // GPT: 1 MiB at the start holds its 34 sectors, and the 1 MiB left free at the end its 33-sector copy.
        return new FormatPlan(p, MiB, partition, cluster, own, UseGpt: pastMbr);
    }

    /// <summary>Smallest partition, in whole MiB, the FAT32 estimate accepts with the smallest cluster.</summary>
    private static long MinFat32Mib(int sector)
    {
        var mib = 1L;
        while (Fat32Clusters(mib * MiB, MinCluster, sector) < MinFat32Clusters) mib++;
        return mib;
    }

    /// <summary>
    /// Clusters left for data, estimated on the safe side: the FAT is sized for every cluster the whole partition could
    /// hold (more than will exist), then 32 reserved sectors (the usual FAT32 value, assumed here) and two FATs are
    /// taken off before dividing. If the writer ever reserves more than 32, the tightest accepted cases still hold:
    /// by this same estimate the margin over 65525 clusters is about 1070 extra reserved sectors for the smallest
    /// partition accepted with 4 KB clusters (257 MiB), about 1690 at 2 GiB + 1 MiB (32 KB clusters), and about 1160
    /// to 1340 for the 8 KB and 16 KB minimums (512-byte sectors). The real FAT is smaller than the estimate, so the
    /// true margin is larger.
    /// </summary>
    private static long Fat32Clusters(long partitionBytes, int cluster, int sector)
    {
        var upper = partitionBytes / cluster;
        var fatSectors = ((upper + 2) * 4 + sector - 1) / sector;
        var usable = partitionBytes / sector - ReservedSectors - 2 * fatSectors;
        return usable / (cluster / sector);
    }
}
