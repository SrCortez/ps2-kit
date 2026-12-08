using PS2Kit.Core.Disks;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

public class FormatPlanTests
{
    private const long MiB = 1_048_576;
    private const long GiB = 1_073_741_824;
    private const long TwoTb = 2_199_023_255_552;

    private static DiskInfo Disk(long size, int sector = 512) =>
        new(4, "Pendrive", "S1", "ID1", 7, size, false, false, false, sector, []) { VolumesComplete = true };

    private static FormatProfile P(ProfileId id) => FormatProfile.All.Single(p => p.Id == id);

    [Fact]
    public void Profiles_have_the_exact_values()
    {
        Assert.Equal(3, FormatProfile.All.Count);

        var exfat = P(ProfileId.Ps2ExFat);
        Assert.Equal("exFAT", exfat.FileSystem);
        Assert.Equal((byte)0x07, exfat.MbrType);
        Assert.Equal(32768, exfat.ClusterBytes);
        Assert.Equal("PS2", exfat.Label);
        Assert.Equal(OplLayout.Folders, exfat.Folders);
        Assert.False(exfat.Folders is string[]);

        var fat = P(ProfileId.Ps2Fat32);
        Assert.Equal("FAT32", fat.FileSystem);
        Assert.Equal((byte)0x0C, fat.MbrType);
        Assert.Equal(32768, fat.ClusterBytes);
        Assert.Equal("PS2", fat.Label);
        Assert.Equal(OplLayout.Folders, fat.Folders);
        Assert.False(fat.Folders is string[]);

        var ps3 = P(ProfileId.Ps3Fat32);
        Assert.Equal("FAT32", ps3.FileSystem);
        Assert.Equal((byte)0x0C, ps3.MbrType);
        Assert.Equal(32768, ps3.ClusterBytes);
        Assert.Equal("PS3", ps3.Label);
        Assert.Equal(["PS3ISO", "PS2ISO", "PSXISO", "GAMES", "PKG"], ps3.Folders);

        foreach (var p in FormatProfile.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.DoesNotContain("pronto para PS2", p.Name, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(8, 32768)]
    [InlineData(64, 32768)]
    [InlineData(1, 8192)]
    public void Fat32_with_512_byte_sectors_is_always_ours(int gib, int cluster)
    {
        var plan = FormatPlan.Create(Disk(gib * GiB), P(ProfileId.Ps2Fat32));
        Assert.Equal(cluster, plan.ClusterBytes);
        Assert.True(plan.UseOwnFat32);
        var early = plan.EarlyFat32(512)!;
        Assert.Equal((plan.PartitionBytes, cluster), (early.TotalSectors * 512L, early.SectorsPerCluster * 512));
    }

    [Fact]
    public void Partition_is_whole_mebibytes_leaving_one_free_at_the_end()
    {
        var plan = FormatPlan.Create(Disk(8 * GiB + 500_000), P(ProfileId.Ps2Fat32));
        Assert.Equal(MiB, plan.OffsetBytes);
        Assert.Equal(8 * GiB - 2 * MiB, plan.PartitionBytes);
        Assert.Equal(0, plan.PartitionBytes % MiB);
    }

    [Fact]
    public void Disk_of_exactly_2_tb_gives_a_valid_mbr_plan()
    {
        var plan = FormatPlan.Create(Disk(TwoTb), P(ProfileId.Ps2ExFat));
        Assert.Equal(TwoTb - 2 * MiB, plan.PartitionBytes);
        Assert.True(plan.OffsetBytes / 512 <= uint.MaxValue);
        Assert.True(plan.PartitionBytes / 512 <= uint.MaxValue);
        Assert.True((plan.OffsetBytes + plan.PartitionBytes) / 512 <= uint.MaxValue);
        Assert.Equal(2048, plan.OffsetBytes / 512);
        Assert.Equal((TwoTb - 2 * MiB) / 512, plan.PartitionBytes / 512);
        Assert.Equal(TwoTb - MiB, plan.OffsetBytes + plan.PartitionBytes);
        Assert.False(plan.UseOwnFat32);
    }

    [Fact]
    public void Disk_over_the_mbr_limit_is_refused_in_portuguese()
    {
        var ex = Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(TwoTb + 4 * MiB), P(ProfileId.Ps2ExFat)));
        Assert.Contains("2 TB", ex.Message);
    }

    [Fact]
    public void Exfat_keeps_32k_even_on_a_small_drive()
    {
        Assert.Equal(32768, FormatPlan.Create(Disk(1 * GiB), P(ProfileId.Ps2ExFat)).ClusterBytes);
    }

    [Theory]
    [InlineData(2 * GiB + 2 * MiB, 16384)]   // partition exactly 2 GiB: 32 KB gives about 65520 clusters, not enough
    [InlineData(2 * GiB + 4 * MiB, 32768)]   // partition 2 GiB + 2 MiB: 32 KB gives enough clusters
    [InlineData(4 * GiB, 32768)]
    [InlineData(GiB / 2, 4096)]
    [InlineData(GiB, 8192)]
    public void Cluster_boundaries(long diskBytes, int cluster)
    {
        Assert.Equal(cluster, FormatPlan.Create(Disk(diskBytes), P(ProfileId.Ps2Fat32)).ClusterBytes);
    }

    [Fact]
    public void Drive_too_small_for_fat32_is_refused()
    {
        var ex = Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(64 * MiB), P(ProfileId.Ps2Fat32)));
        Assert.Contains("pequeno", ex.Message);
    }

    [Fact]
    public void Disk_smaller_than_the_margins_is_refused()
    {
        Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(2 * MiB), P(ProfileId.Ps2ExFat)));
    }

    [Fact]
    public void Own_fat32_refuses_4k_sector_disks()
    {
        var ex = Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(64 * GiB, 4096), P(ProfileId.Ps2Fat32)));
        Assert.Contains("exFAT", ex.Message);
    }

    [Theory]
    [InlineData(514)]
    [InlineData(8192)]
    [InlineData(2_000_000)]
    public void Exfat_starts_as_a_small_fat32_that_fits(int mib)
    {
        var plan = FormatPlan.Create(Disk(mib * MiB), P(ProfileId.Ps2ExFat));
        Assert.False(plan.UseOwnFat32);
        Assert.Equal(512 * MiB, plan.EarlyFat32(512)!.TotalSectors * 512L);
        Assert.True(plan.PartitionBytes >= 512 * MiB);
        Assert.Null(plan.EarlyFat32(4096));
    }

    /// <summary>Only the exFAT over the provisional FAT32 this very formatting wrote.</summary>
    [Fact]
    public void Format_may_be_forced_only_over_the_provisional_volume_of_exfat()
    {
        var allowed = new List<(ProfileId, int, bool)>();
        foreach (var profile in FormatProfile.All)
            foreach (var sector in (int[])[512, 4096])
                foreach (var there in (bool[])[false, true])
                    if (FormatPlan.Create(Disk(8192 * MiB, sector), profile).MayForceFormat(sector, there)) allowed.Add((profile.Id, sector, there));
        Assert.Equal([(ProfileId.Ps2ExFat, 512, true)], allowed);
    }

    [Fact]
    public void Small_fat32_on_4k_sector_disk_is_planned()
    {
        var plan = FormatPlan.Create(Disk(8 * GiB, 4096), P(ProfileId.Ps2Fat32));
        Assert.False(plan.UseOwnFat32);
        Assert.Null(plan.EarlyFat32(4096));
        Assert.Equal(32768, plan.ClusterBytes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(8192)]
    [InlineData(1024)]
    public void Unknown_sector_size_is_refused(int sector)
    {
        var ex = Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(8 * GiB, sector), P(ProfileId.Ps2ExFat)));
        Assert.Contains("tamanho de setor", ex.Message);
    }

    [Fact]
    public void Partition_ending_past_the_mbr_limit_is_refused()
    {
        // Length (2 TB - 1 MiB) fits in 32 bits, but start + length ends exactly at sector 2^32, which does not.
        Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(TwoTb + MiB), P(ProfileId.Ps2ExFat)));
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    [InlineData(0L)]
    public void Negative_or_zero_size_is_refused(long size)
    {
        Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(size), P(ProfileId.Ps2ExFat)));
        Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(size), P(ProfileId.Ps2Fat32)));
    }

    [Fact]
    public void Exfat_needs_at_least_512_mib_of_partition()
    {
        Assert.Equal(32768, FormatPlan.Create(Disk(514 * MiB), P(ProfileId.Ps2ExFat)).ClusterBytes);
        var ex = Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(514 * MiB - 1), P(ProfileId.Ps2ExFat)));
        Assert.Contains("512 MB", ex.Message);
    }

    [Fact]
    public void Fat32_smallest_accepted_partition_matches_the_message()
    {
        // 257 MiB of partition is the smallest the 512-byte estimate accepts (4 KB clusters).
        Assert.Equal(4096, FormatPlan.Create(Disk(259 * MiB), P(ProfileId.Ps2Fat32)).ClusterBytes);
        var ex = Assert.Throws<NotSupportedException>(() => FormatPlan.Create(Disk(259 * MiB - 1), P(ProfileId.Ps2Fat32)));
        Assert.Contains("257 MB", ex.Message);
    }
}
