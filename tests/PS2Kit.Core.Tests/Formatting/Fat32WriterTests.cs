using System.Diagnostics;
using System.Globalization;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

public class Fat32WriterTests
{
    private const long MiB = 1_048_576;
    private const uint Hidden = 2048;

    // Smallest FAT32 partition the plan accepts: fits in memory.
    private static readonly Fat32Layout Small = Compute(257 * MiB, 4096);

    private static Fat32Layout Compute(long bytes, int cluster) => Fat32Layout.Compute(bytes, cluster);

    private static long MetadataSectors(Fat32Layout l) => l.ReservedSectors + 2L * l.FatSectors + l.SectorsPerCluster;

    private static RecordingVolume OldDrive(long extraSectors = 0) => new((MetadataSectors(Small) + extraSectors) * 512);

    private static void Write(Stream s, Fat32Layout l, string label = "PS2", CancellationToken ct = default) =>
        Fat32Writer.Write(s, l, label, 0x12345678, Hidden, null, ct);

    [SparseTheory]
    [InlineData(33)]
    [InlineData(64)]
    [InlineData(128)]
    public void Structures_are_byte_identical_to_native_fatfs(int gib) => AssertIdentical($"{gib}gib", gib * 1024L * MiB);

    [BigSparseTheory]
    [InlineData(1024)]
    [InlineData(2047)]
    public void Big_structures_are_byte_identical_to_native_fatfs(int gib) => AssertIdentical($"{gib}gib", gib * 1024L * MiB);

    [SparseTheory]
    [InlineData("257mib-4k", 257)]
    [InlineData("58591mib-64k", 58591)]
    public void Other_clusters_and_labels_are_byte_identical_too(string fixture, int mib) => AssertIdentical(fixture, mib * MiB);

    private static void AssertIdentical(string fixture, long bytes)
    {
        var f = FatFsFixture.Load(fixture);
        Assert.Equal(bytes, f.Sectors * 512);
        Assert.Equal(Hidden, f.Hidden);
        var layout = Compute(bytes, f.Cluster);
        // FatFs stopped exactly where our metadata area ends.
        Assert.Equal(f.LastSector + 1, MetadataSectors(layout));

        using var volume = SparseFile.Create(bytes);
        Fat32Writer.Write(volume, layout, f.Label, f.Serial, f.Hidden, null, default);

        f.AssertSame(volume);
        var read = MiniFat32.Read(volume);
        Assert.Equal((f.Sectors, f.Cluster / 512, (int)layout.ReservedSectors, layout.FatSectors, f.Hidden, f.Serial, (long)layout.ClusterCount, f.Label),
            (read.Total, read.SectorsPerCluster, read.Reserved, read.FatSectors, read.Hidden, read.Serial, read.Clusters, read.Label));
    }

    /// <summary>Hundreds of sizes around the limits: same numbers, and refused exactly where FatFs refuses.</summary>
    [Fact]
    public void Layout_matches_fatfs_for_every_size_of_the_sweep()
    {
        int accepted = 0, refused = 0;
        foreach (var line in FatFsFixture.Lines("fatfs-layouts.txt"))
        {
            var p = line.Split(' ');
            var bytes = long.Parse(p[0], CultureInfo.InvariantCulture) * 512;
            var cluster = int.Parse(p[2], CultureInfo.InvariantCulture);
            if (p[3] == "RECUSADO")
            {
                Assert.True(Record.Exception(() => Compute(bytes, cluster)) is NotSupportedException, "Accepted what FatFs refuses: " + line);
                refused++;
                continue;
            }
            var l = Compute(bytes, cluster);
            Assert.Equal(line, string.Create(CultureInfo.InvariantCulture,
                $"{l.TotalSectors} {Hidden} {l.SectorsPerCluster * 512} {l.ReservedSectors} {l.FatSectors} {l.ClusterCount}"));
            accepted++;
        }
        Assert.True(accepted > 300 && refused > 100, $"{accepted} accepted, {refused} refused");
    }

    [Theory]
    [InlineData(long.MaxValue / 512 * 512, 32768)]
    [InlineData(2_199_023_255_552, 32768)]
    [InlineData(64 * 1024 * MiB, 0)]
    [InlineData(64 * 1024 * MiB, -32768)]
    [InlineData(64 * 1024 * MiB, 256)]
    [InlineData(64 * 1024 * MiB, 33000)]
    [InlineData(64 * 1024 * MiB, 131072)]
    [InlineData(64 * 1024 * MiB, int.MinValue)]
    [InlineData(1 * MiB, 32768)]
    public void Out_of_range_input_is_refused_in_portuguese(long bytes, int cluster)
    {
        var e = Assert.Throws<NotSupportedException>(() => Compute(bytes, cluster));
        Assert.Contains("FAT32", e.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-512)]
    [InlineData(long.MinValue)]
    [InlineData(64 * 1024 * MiB + 1)]
    public void Size_that_makes_no_sense_is_not_reported_as_too_big(long bytes)
    {
        var e = Assert.Throws<NotSupportedException>(() => Compute(bytes, 32768));
        Assert.Contains("FAT32", e.Message);
        Assert.DoesNotContain("2 TB", e.Message);
    }

    [Theory]
    [InlineData(32 * 1024 * MiB + 777 * MiB, ProfileId.Ps2Fat32)]
    [InlineData(59 * 1024 * MiB + 777 * MiB, ProfileId.Ps3Fat32)]
    [InlineData(931 * 1024 * MiB + 777 * MiB, ProfileId.Ps2Fat32)]
    [InlineData(1862 * 1024 * MiB + 777 * MiB, ProfileId.Ps3Fat32)]
    [InlineData(2_199_023_255_552, ProfileId.Ps2Fat32)]
    [InlineData(2_199_023_255_552, ProfileId.Ps3Fat32)]
    public void Every_plan_above_32_gib_gets_a_layout(long size, ProfileId profile)
    {
        var disk = new DiskInfo(4, "Pendrive", "S1", "ID1", 7, size, false, false, false, 512, []) { VolumesComplete = true };
        var plan = FormatPlan.Create(disk, FormatProfile.All.Single(p => p.Id == profile));
        Assert.True(plan.UseOwnFat32);
        var layout = Compute(plan.PartitionBytes, plan.ClusterBytes);
        Assert.Equal(plan.PartitionBytes, layout.TotalSectors * 512L);
        Assert.Equal(plan.ClusterBytes, layout.SectorsPerCluster * 512);
        Assert.True(plan.OffsetBytes / 512 + layout.TotalSectors <= uint.MaxValue);
    }

    /// <summary>Every size in whole MiB where the plan may choose a cluster below 32 KB, and some above: all get a layout.</summary>
    [Fact]
    public void Every_small_plan_gets_a_layout_with_the_cluster_of_the_plan()
    {
        var seen = new HashSet<int>();
        for (var mib = 259L; mib <= 4200; mib++)
        {
            var disk = new DiskInfo(4, "Pendrive", "S1", "ID1", 7, mib * MiB, false, false, false, 512, []) { VolumesComplete = true };
            var plan = FormatPlan.Create(disk, FormatProfile.All.Single(p => p.Id == ProfileId.Ps2Fat32));
            Assert.True(plan.UseOwnFat32);
            var layout = plan.EarlyFat32(512)!;
            Assert.Equal((plan.PartitionBytes, plan.ClusterBytes), (layout.TotalSectors * 512L, layout.SectorsPerCluster * 512));
            seen.Add(plan.ClusterBytes);
        }
        Assert.Equal([4096, 8192, 16384, 32768], seen.Order());
    }

    /// <summary>An independent reader finds the same volume. The layouts themselves are compared with FatFs in the sweep.</summary>
    [SparseTheory]
    [InlineData(257, 4096)]
    [InlineData(600, 8192)]
    [InlineData(1100, 16384)]
    [InlineData(2050, 32768)]
    public void Small_partitions_are_written_with_every_cluster_of_the_plan(int mib, int cluster)
    {
        var plan = FormatPlan.Create(
            new DiskInfo(4, "Pendrive", "S1", "ID1", 7, (mib + 2) * MiB, false, false, false, 512, []) { VolumesComplete = true },
            FormatProfile.All.Single(p => p.Id == ProfileId.Ps2Fat32));
        Assert.Equal((mib * MiB, cluster), (plan.PartitionBytes, plan.ClusterBytes));
        var layout = plan.EarlyFat32(512)!;

        using var volume = SparseFile.Create(plan.PartitionBytes);
        Write(volume, layout);

        var read = MiniFat32.Read(volume);
        Assert.Equal((mib * MiB / 512, cluster / 512, (long)layout.ClusterCount, "PS2", Hidden),
            (read.Total, read.SectorsPerCluster, read.Clusters, read.Label, read.Hidden));
    }

    [Fact]
    public void Everything_else_in_the_metadata_area_is_zero()
    {
        var f = FatFsFixture.Load("257mib-4k");
        using var volume = OldDrive(extraSectors: 64);
        Fat32Writer.Write(volume, Small, f.Label, f.Serial, f.Hidden, null, default);

        f.AssertSame(volume);
        // And nothing after the root directory was touched.
        for (var i = 0; i < 64; i++)
            Assert.False(volume.Sector(MetadataSectors(Small) + i).AsSpan().ContainsAnyExcept((byte)0xFF));
    }

    [Fact]
    public void Boot_sector_is_written_last()
    {
        using var ok = OldDrive();
        Write(ok, Small);
        Assert.Equal([('W', 0, 512), ('W', 6 * 512, 512), ('F', 0, 0)], ok.Log.Take(3));
        Assert.Equal([('W', 6 * 512, 512), ('F', 0, 0), ('W', 0, 512), ('F', 0, 0)], ok.Log.TakeLast(4));
        Assert.DoesNotContain(ok.Log.Skip(1).SkipLast(2), o => o.Op == 'W' && o.Offset == 0);

        var total = ok.Log.Count;
        // Failure in each operation after the first one, including the last write (half done) and the last flush.
        for (var i = 1; i < total; i++)
        {
            using var v = OldDrive();
            v.FailAt = i;
            Assert.Throws<IOException>(() => Write(v, Small));
            Assert.Equal(new byte[512], v.Sector(0));
        }
        // Cancelling during each operation up to the last one before the boot sector.
        for (var i = 0; i < total - 2; i++)
        {
            using var v = OldDrive();
            using var cts = new CancellationTokenSource();
            v.BeforeOperation = n => { if (n == i) cts.Cancel(); };
            Assert.Throws<OperationCanceledException>(() => Write(v, Small, ct: cts.Token));
            Assert.Equal(new byte[512], v.Sector(0));
        }
    }

    [Fact]
    public void Cancelled_from_the_start_touches_nothing()
    {
        using var v = OldDrive();
        Assert.Throws<OperationCanceledException>(() => Write(v, Small, ct: new CancellationToken(true)));
        Assert.Empty(v.Log);
        Assert.Equal(Enumerable.Repeat((byte)0xFF, 512), v.Sector(0));
        Assert.Equal(Enumerable.Repeat((byte)0xFF, 512), v.Sector(6));
    }

    [Fact]
    public void Long_zeroing_is_flushed_every_32_mib()
    {
        var layout = Compute(32 * 1024 * MiB, 4096); // two FATs of 32 MiB
        using var v = new RecordingVolume(MetadataSectors(layout) * 512);
        Write(v, layout);

        Assert.Equal([('W', 0, 512), ('W', 6 * 512, 512), ('F', 0, 0)], v.Log.Take(3));
        Assert.Equal([('W', 6 * 512, 512), ('F', 0, 0), ('W', 0, 512), ('F', 0, 0)], v.Log.TakeLast(4));
        Assert.DoesNotContain(v.Log.Skip(1).SkipLast(2), o => o.Op == 'W' && o.Offset == 0);
        // Never more than 32 MiB written without a flush, and the zeroing (the part before the FAT head) has its own.
        long pending = 0;
        foreach (var o in v.Log)
        {
            pending = o.Op == 'F' ? 0 : pending + o.Length;
            Assert.True(pending <= 32 * MiB, $"{pending} bytes without a flush");
        }
        var zeroing = v.Log.Skip(3).TakeWhile(o => o.Op == 'F' || o.Offset != layout.ReservedSectors * 512L).ToList();
        Assert.Equal(2, zeroing.Count(o => o.Op == 'F'));
    }

    [Fact]
    public void Writes_are_512_aligned()
    {
        using var v = OldDrive();
        Write(v, Small);
        Assert.All(v.Log.Where(o => o.Op == 'W'), o =>
        {
            Assert.Equal(0, o.Offset % 512);
            Assert.Equal(0, o.Length % 512);
            Assert.NotEqual(0, o.Length);
        });
    }

    [Theory]
    [InlineData("ps2")]
    [InlineData("JOGOS/PS2")]
    [InlineData("JOGOS.PS2")]
    [InlineData("AÇÃO")]
    [InlineData("A\tB")]
    [InlineData("DOZELETRASAB")]
    public void Bad_label_is_refused_before_any_write(string label)
    {
        using var v = OldDrive();
        var e = Assert.Throws<ArgumentException>(() => Write(v, Small, label));
        // The text is shown to the user: no English "(Parameter ...)" at the end.
        Assert.Null(e.ParamName);
        Assert.EndsWith("Nada foi gravado.", e.Message);
        Assert.Empty(v.Log);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_label_creates_no_entry_as_in_fatfs(string label)
    {
        using var v = OldDrive();
        Write(v, Small, label);
        Assert.Equal(new byte[512], v.Sector(MetadataSectors(Small) - Small.SectorsPerCluster));
    }

    [Fact]
    public void Inconsistent_layout_or_partition_start_is_refused_before_any_write()
    {
        using var v = OldDrive();
        Assert.Throws<ArgumentException>(() => Write(v, Small with { FatSectors = Small.FatSectors - 1 }));
        Assert.Throws<ArgumentException>(() => Write(v, Small with { SectorsPerCluster = 0 }));
        // Not a multiple of the cluster: FatFs would choose another layout.
        Assert.Throws<ArgumentException>(() => Fat32Writer.Write(v, Small, "PS2", 1, 63, null, default));
        // The end of the partition would not fit in 32 bits.
        Assert.Throws<ArgumentException>(() => Fat32Writer.Write(v, Small, "PS2", 1, uint.MaxValue - 7, null, default));
        Assert.Empty(v.Log);
    }

    [Fact]
    public void Progress_goes_up_to_one()
    {
        var seen = new List<double>();
        using var v = OldDrive();
        Fat32Writer.Write(v, Small, "PS2", 1, Hidden, new Direct(seen.Add), default);
        Assert.Equal(seen.Order(), seen);
        Assert.Equal(1.0, seen[^1]);
        Assert.Single(seen, 1.0);
    }

    private sealed class Direct(Action<double> a) : IProgress<double>
    {
        public void Report(double value) => a(value);
    }

    [SevenZipFact]
    public void SevenZip_reads_the_image_as_fat32()
    {
        const long bytes = 33 * 1024 * MiB;
        string path, output;
        using (var volume = SparseFile.Create(bytes, keep: true))
        {
            path = volume.Name;
            try
            {
                Write(volume, Compute(bytes, 32768));
            }
            catch
            {
                volume.Dispose();
                File.Delete(path);
                throw;
            }
        }
        try
        {
            var start = new ProcessStartInfo(SevenZip.Find()!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "l", "-slt", "-tfat", path }) start.ArgumentList.Add(a);
            using var p = Process.Start(start)!;
            var error = p.StandardError.ReadToEndAsync();
            output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, output + error.Result);
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Contains("File System = FAT32", output);
        Assert.Contains("Cluster Size = 32768", output);
        Assert.DoesNotContain("Warning", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Error", output, StringComparison.OrdinalIgnoreCase);
    }
}
