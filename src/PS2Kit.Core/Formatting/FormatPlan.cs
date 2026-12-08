using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Formatting;

/// <summary>Numbers of one formatting, computed from the disk. Pure arithmetic: touches nothing.</summary>
public sealed record FormatPlan(FormatProfile Profile, long OffsetBytes, long PartitionBytes, int ClusterBytes, bool UseOwnFat32)
{
    private const long MiB = 1_048_576;
    /// <summary>
    /// Above this size some versions of Windows may refuse to format FAT32 (build 26300 did 64 GB in our measurement). Our own
    /// writer only knows 512-byte sectors, so FAT32 above this on another sector size is refused.
    /// </summary>
    private const long WindowsFat32Limit = 34_359_738_368;
    /// <summary>exFAT is not offered below 512 MiB of partition: such drives are not useful for games.</summary>
    private const long ExFatMinPartition = 512 * MiB;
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
                "Não consegui identificar o tamanho de setor deste disco. Desconecte e conecte de novo, ou use outro.");

        // 1 MiB offset + 1 MiB free at the end + at least 1 MiB of partition. Checked before any subtraction
        // so a negative size can never overflow.
        if (d.SizeBytes < 3 * MiB)
            throw new NotSupportedException("O disco é pequeno demais para formatar. Use um pendrive ou cartão maior.");

        // Largest whole number of MiB after the 1 MiB offset that leaves 1 MiB free at the end.
        var partition = checked((d.SizeBytes - 2 * MiB) / MiB * MiB);

        // MBR keeps start and length in 32 bits, counted in sectors; the end must fit as well.
        if ((MiB + partition) / sector > uint.MaxValue)
            throw new NotSupportedException(
                "Este disco é grande demais para o formato que o PS2 entende (limite de 2 TB). Use um disco de até 2 TB.");

        var fat32 = p.FileSystem == "FAT32";
        if (!fat32 && partition < ExFatMinPartition)
            throw new NotSupportedException(
                "Este pendrive é pequeno demais para o exFAT. Use um pendrive de pelo menos 512 MB, ou escolha FAT32.");

        var own = fat32 && sector == 512;
        if (fat32 && !own && partition > WindowsFat32Limit)
            throw new NotSupportedException(
                "Este disco usa setores de 4 KB e o FAT32 acima de 32 GB só funciona com setores de 512 bytes. " +
                "Escolha exFAT ou use um disco menor, de até 32 GB.");

        var cluster = p.ClusterBytes;
        if (fat32)
        {
            while (cluster > MinCluster && Fat32Clusters(partition, cluster, sector) < MinFat32Clusters) cluster /= 2;
            if (Fat32Clusters(partition, cluster, sector) < MinFat32Clusters)
                throw new NotSupportedException(
                    $"Este pendrive é pequeno demais para o FAT32. Use um pendrive de pelo menos {MinFat32Mib(sector)} MB, ou escolha exFAT.");
        }

        return new FormatPlan(p, MiB, partition, cluster, own);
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
