using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>Order of the writes, over a fake disk that only records: nothing is opened here.</summary>
public sealed class TableWriterTests
{
    private const long MiB = 1_048_576;
    private const uint Signature = 0xABCDEF01;
    private const string NewId = "MBR:ABCDEF01";
    private const string OldId = "MBR:11112222";

    private static DiskInfo Disk(long size = 8192 * MiB, int sector = 512) =>
        new(4, "Pendrive", "S1", "ID1", 7, size, false, false, false, sector, []) { VolumesComplete = true, LayoutId = OldId };

    private static FormatPlan Plan(DiskInfo d, ProfileId id) => FormatPlan.Create(d, FormatProfile.All.Single(p => p.Id == id));

    private static string Run(FakeTarget t, DiskInfo d, ProfileId id, IProgress<double>? progress = null)
    {
        var plan = Plan(d, id);
        t.Plan = plan;
        return TableWriter.Write(t, d, plan, plan.EarlyFat32(d.LogicalSectorSize), Signature, 0x1234, progress, () => t.Calls.Add("vai gravar"),
            plan.UseGpt ? DiskId : null, plan.UseGpt ? PartId : null);
    }

    private const long TiB = 1_099_511_627_776;
    private static readonly Guid DiskId = new("0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0");
    private static readonly Guid PartId = new("11223344-5566-7788-99AA-BBCCDDEEFF00");

    [Theory]
    [InlineData(ProfileId.Ps2Fat32, 8192)]
    [InlineData(ProfileId.Ps3Fat32, 65536)]
    [InlineData(ProfileId.Ps2ExFat, 8192)]
    [InlineData(ProfileId.Ps2ExFat, 514)]
    public void File_system_is_complete_before_the_table_exists(ProfileId id, int mib)
    {
        var t = new FakeTarget();
        Assert.Equal(NewId, Run(t, Disk(mib * MiB), id));
        string[] start =
        [
            "prova " + OldId, "vai gravar", "grava", "apaga tabela", "avisa", "lê tabela", "espera volumes",
            "prova mesmo disco", "lê tabela", "grava",
        ];
        string[] end = ["grava", "lê tabela", "prova mesmo disco", "lê tabela", "cria", "tabela", "avisa", "lê tabela"];
        Assert.Equal(start, t.Calls.Take(start.Length));
        Assert.Equal(end, t.Calls.TakeLast(end.Length));
        Assert.All(t.Calls.Skip(start.Length).SkipLast(end.Length), c => Assert.Contains(c, (string[])["grava", "lê tabela"]));
        // The first sector of the partition holds a FAT32 boot sector, and it was the last write.
        Assert.Equal(MiB, t.Writes[^1].Offset);
        Assert.Equal("FAT32   ", System.Text.Encoding.ASCII.GetString(t.Writes[^1].Data, 82, 8));
        Assert.All(t.Writes.Skip(3), w => Assert.InRange(w.Offset, MiB, MiB + t.Plan!.PartitionBytes - w.Data.Length));
    }

    [Fact]
    public void The_three_areas_are_erased_first()
    {
        var t = new FakeTarget();
        Run(t, Disk(), ProfileId.Ps2ExFat);
        Assert.Equal([0, 8191 * MiB, MiB], t.Writes.Take(3).Select(w => w.Offset));
        Assert.All(t.Writes.Take(3), w => Assert.Equal(MiB, w.Data.Length));
        Assert.All(t.Writes.Skip(1).Take(2), w => Assert.Equal(-1, w.Data.AsSpan().IndexOfAnyExcept((byte)0)));

        // The mark: inside the first write, after the MBR and GPT sectors (0 to 33), random, and never written over.
        var first = t.Writes[0].Data;
        Assert.Equal(-1, first.AsSpan(0, (int)MiB - 4096).IndexOfAnyExcept((byte)0));
        Assert.True(first.AsSpan((int)MiB - 4096).ToArray().Distinct().Count() > 100);
        Assert.Single(t.Writes, w => w.Offset < MiB);
        var other = new FakeTarget();
        Run(other, Disk(), ProfileId.Ps2ExFat);
        Assert.False(first.AsSpan().SequenceEqual(other.Writes[0].Data));
    }

    /// <summary>The first writes are checked one by one, so nothing at all is written after the change.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void Another_disk_behind_the_handle_is_not_written_nor_loses_its_table(int afterWrites, bool otherMark)
    {
        var t = new FakeTarget { SwapAfterWrites = afterWrites, OtherMark = otherMark };
        Assert.Throws<DiskChangedException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
        Assert.Equal(afterWrites, t.Writes.Count);
        Assert.DoesNotContain("apaga tabela", t.Calls);
        Assert.DoesNotContain("cria", t.Calls);
    }

    [Theory]
    [InlineData("apaga tabela")]
    [InlineData("espera volumes")]
    public void Disk_changed_while_there_was_no_table_is_not_written(string step)
    {
        var t = new FakeTarget { SwapAt = step };
        Assert.Throws<DiskChangedException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
        Assert.Equal(3, t.Writes.Count);
        Assert.DoesNotContain("cria", t.Calls);
    }

    /// <summary>From any write of the FAT32 on. After the very last one the writer itself would try to erase sector 0 again.</summary>
    [Fact]
    public void Disk_changed_while_the_fat32_is_written_stops_within_a_few_mib()
    {
        var good = new FakeTarget();
        Run(good, Disk(65536 * MiB), ProfileId.Ps3Fat32);
        for (var n = 4; n <= good.Writes.Count; n++)
        {
            var t = new FakeTarget { SwapAfterWrites = n };
            Assert.Throws<DiskChangedException>(() => Run(t, Disk(65536 * MiB), ProfileId.Ps3Fat32));
            Assert.InRange(t.Writes.Skip(n).Sum(w => (long)w.Data.Length), 0, 5 * MiB);
            Assert.DoesNotContain("cria", t.Calls);
            if (n == good.Writes.Count) Assert.Equal(n, t.Writes.Count);
        }
    }

    [Fact]
    public void After_a_failed_write_the_disk_is_proved_before_the_sector_is_taken_back()
    {
        var good = new FakeTarget();
        Run(good, Disk(), ProfileId.Ps2Fat32);

        var same = new FakeTarget { FailWriteOnce = good.Writes.Count };
        Assert.Throws<IOException>(() => Run(same, Disk(), ProfileId.Ps2Fat32));
        Assert.Equal(good.Writes.Count, same.Writes.Count); // the boot sector was not accepted, zeros were

        var changed = new FakeTarget { FailWriteOnce = good.Writes.Count, SwapOnFailedWrite = true };
        Assert.ThrowsAny<IOException>(() => Run(changed, Disk(), ProfileId.Ps2Fat32));
        Assert.Equal(good.Writes.Count - 1, changed.Writes.Count);
    }

    [Fact]
    public void Mark_that_cannot_be_read_is_a_changed_disk()
    {
        var t = new FakeTarget { ReadFails = true };
        Assert.Throws<DiskChangedException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
        Assert.Single(t.Writes);
    }

    [Theory]
    [InlineData("espera volumes", 0)]
    [InlineData(null, 5)]
    [InlineData(null, 20)]
    public void Table_that_comes_back_stops_the_writes(string? step, int afterWrites)
    {
        var t = new FakeTarget { TableBackAt = step, TableBackAfterWrites = afterWrites };
        Assert.Throws<IOException>(() => Run(t, Disk(65536 * MiB), ProfileId.Ps3Fat32));
        Assert.DoesNotContain("cria", t.Calls);
        Assert.Equal("lê tabela", t.Calls[^1]);
        if (step is not null) Assert.Equal(3, t.Writes.Count);
    }

    /// <summary>The mark is still right here, so only the memory of the failure keeps the writer from erasing sector 0 again.</summary>
    [Fact]
    public void Nothing_is_written_after_a_table_that_came_back_at_the_end()
    {
        var good = new FakeTarget();
        Run(good, Disk(), ProfileId.Ps2Fat32);
        var t = new FakeTarget { TableBackAfterWrites = good.Writes.Count };
        Assert.Throws<IOException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
        Assert.Equal(good.Writes.Count, t.Writes.Count);
    }

    [Fact]
    public void Label_that_fat32_refuses_is_refused_before_the_first_write()
    {
        var t = new FakeTarget();
        var plan = Plan(Disk(), ProfileId.Ps2Fat32);
        plan = plan with { Profile = plan.Profile with { Label = "não" } };
        Assert.Throws<ArgumentException>(() =>
            TableWriter.Write(t, Disk(), plan, plan.EarlyFat32(512), Signature, 1, null, () => t.Calls.Add("vai gravar")));
        Assert.Empty(t.Calls);
    }

    [Theory]
    [InlineData(ProfileId.Ps2Fat32)]
    [InlineData(ProfileId.Ps2ExFat)]
    public void Disk_with_4k_sectors_keeps_the_old_way(ProfileId id)
    {
        var t = new FakeTarget();
        Assert.Equal(NewId, Run(t, Disk(sector: 4096), id));
        Assert.Equal(["prova " + OldId, "vai gravar", "grava", "cria", "tabela", "avisa", "lê tabela"], t.Calls);
        Assert.Equal(3, t.Writes.Count);
        Assert.All(t.Writes, w => Assert.Equal(-1, w.Data.AsSpan().IndexOfAnyExcept((byte)0)));
    }

    [Fact]
    public void Disk_that_is_not_the_chosen_one_is_not_written()
    {
        var t = new FakeTarget { FailAt = "prova " + OldId };
        Assert.Throws<IOException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
        Assert.Equal(["prova " + OldId], t.Calls);
    }

    /// <summary>"vai gravar" is already in the list: whoever calls knows that the contents must be considered gone.</summary>
    [Theory]
    [InlineData("grava")]
    [InlineData("prova mesmo disco")]
    [InlineData("avisa")]
    [InlineData("cria")]
    public void Any_later_failure_stops_there(string step)
    {
        var t = new FakeTarget { FailAt = step };
        Assert.Throws<IOException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
        Assert.Contains("vai gravar", t.Calls);
        Assert.Equal(step, t.Calls[^1]);
        Assert.DoesNotContain("tabela", t.Calls);
    }

    /// <summary>Windows itself refuses the write over a volume it mounted: nothing is written after that, no table either.</summary>
    [Fact]
    public void Refused_write_in_the_partition_is_not_worked_around()
    {
        var t = new FakeTarget { RefuseWriteNumber = 4 };
        var e = Assert.Throws<IOException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
        Assert.True(DiskNative.IsInUse(e));
        Assert.Equal(3, t.Writes.Count);
        Assert.DoesNotContain("cria", t.Calls);
    }

    [Fact]
    public void Refusal_to_delete_the_table_is_decided_by_what_windows_sees_after()
    {
        var t = new FakeTarget { FailAt = "apaga tabela" };
        Assert.Equal(NewId, Run(t, Disk(), ProfileId.Ps2Fat32));

        t = new FakeTarget { FailAt = "apaga tabela", Erased = new(OldId, true, [new(1, MiB, 100 * MiB, 7, false)]) };
        Assert.Throws<IOException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
        Assert.Equal(3, t.Writes.Count);
    }

    [Fact]
    public void Removable_media_shown_as_one_whole_partition_goes_on()
    {
        var t = new FakeTarget { Erased = new("MBR:00000000", true, [new(1, 0, 8192 * MiB, 6, false)]) };
        Assert.Equal(NewId, Run(t, Disk(), ProfileId.Ps2Fat32));
    }

    [Fact]
    public void Table_that_reads_back_different_is_refused()
    {
        var t = new FakeTarget { NewType = 0x0B };
        Assert.Throws<IOException>(() => Run(t, Disk(), ProfileId.Ps2Fat32));
    }

    [Theory]
    [InlineData(4096, 512)]    // after the end
    [InlineData(3584, 1024)]   // across the end
    [InlineData(-512, 512)]    // before the start
    [InlineData(1, 512)]       // not aligned
    [InlineData(0, 100)]
    public void Partition_stream_refuses_a_write_outside_the_partition(long position, int count)
    {
        var writes = 0;
        using var stream = new PartitionStream(MiB, 4096, (_, _) => writes++, () => { });
        stream.Position = position;
        Assert.Throws<IOException>(() => stream.Write(new byte[count]));
        Assert.Equal(0, writes);
    }

    [Fact]
    public void Fat32_through_the_partition_stream_is_the_same_as_through_a_plain_stream()
    {
        const int start = (int)MiB;
        var layout = Fat32Layout.Compute(512 * MiB, 4096);
        var plain = new MemoryStream();
        Fat32Writer.Write(plain, layout, "PS2", 0x12345678, 2048, null, CancellationToken.None);

        var disk = new byte[start + plain.Length + 512];
        disk.AsSpan().Fill(0xEE);
        var flushes = 0;
        using var stream = new PartitionStream(start, 512 * MiB, (at, data) => data.CopyTo(disk, at), () => flushes++);
        Fat32Writer.Write(stream, layout, "PS2", 0x12345678, 2048, null, CancellationToken.None);

        Assert.True(disk.AsSpan(start, (int)plain.Length).SequenceEqual(plain.ToArray()));
        Assert.Equal(-1, disk.AsSpan(0, start).IndexOfAnyExcept((byte)0xEE));
        Assert.Equal(-1, disk.AsSpan(start + (int)plain.Length).IndexOfAnyExcept((byte)0xEE));
        Assert.True(flushes > 0);
    }

    private sealed class FakeTarget : IDiskTarget
    {
        private readonly byte[] _otherBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(4096);
        private bool _hasNewTable, _swapped, _tableBack, _failedOnce;

        public int SwapAfterWrites { get; init; }
        public string? SwapAt { get; init; }
        public bool OtherMark { get; init; }
        public bool ReadFails { get; init; }
        public string? TableBackAt { get; init; }
        public int TableBackAfterWrites { get; init; }
        public int FailWriteOnce { get; init; }
        public bool SwapOnFailedWrite { get; init; }

        public List<string> Calls { get; } = [];
        public List<(long Offset, byte[] Data)> Writes { get; } = [];
        public string? FailAt { get; init; }
        public int RefuseWriteNumber { get; init; }
        public byte? NewType { get; init; }
        public DiskTable Erased { get; init; } = new("MBR:00000000", true, []);
        public FormatPlan? Plan { get; set; }
        public byte[]? Created { get; private set; }
        public byte[]? Layout { get; private set; }
        /// <summary>What Windows "reads back" from a GPT that was set: the layout itself, then this change.</summary>
        public Func<DiskTable, DiskTable> GptBack { get; init; } = t => t;

        private void Step(string name)
        {
            // Writes in a row are one step.
            if (name != "grava" || Calls[^1] != "grava") Calls.Add(name);
            if (SwapAt == name) _swapped = true;
            if (TableBackAt == name) _tableBack = true;
            if (FailAt == name) throw new IOException("english");
        }

        public byte[] Read(long offset, int count)
        {
            if (ReadFails) throw new IOException("english");
            return _swapped ? OtherMark ? _otherBytes[..count] : new byte[count] : Writes[0].Data.AsSpan((int)offset, count).ToArray();
        }

        public void RequireChosen(string? layoutId) => Step("prova " + layoutId);
        public void RequireSameDisk() => Step("prova mesmo disco");

        public void Write(long offset, byte[] data)
        {
            Step("grava");
            if (Writes.Count + 1 >= RefuseWriteNumber && RefuseWriteNumber > 0) throw new IOException("english", unchecked((int)0x80070005));
            if (FailWriteOnce == Writes.Count + 1 && !_failedOnce)
            {
                _failedOnce = true;
                _swapped = SwapOnFailedWrite;
                throw new IOException("english");
            }
            Writes.Add((offset, data));
            if (Writes.Count == SwapAfterWrites) _swapped = true;
            if (Writes.Count == TableBackAfterWrites) _tableBack = true;
        }

        public void Flush() { }
        public void DeleteTable() => Step("apaga tabela");
        public void UpdateProperties() => Step("avisa");
        public void WaitForOldVolumes() => Step("espera volumes");
        public void CreateDisk(byte[] createDisk)
        {
            Step("cria");
            Created = createDisk;
        }

        public void SetLayout(byte[] layout)
        {
            Step("tabela");
            Layout = layout;
            _hasNewTable = true;
        }

        public DiskTable ReadTable()
        {
            Step("lê tabela");
            if (_hasNewTable && Layout![0] == 1) return GptBack(DiskNative.ParseTable(Layout));
            return _hasNewTable
                ? new(NewId, true, [new(1, Plan!.OffsetBytes, Plan.PartitionBytes, NewType ?? Plan.Profile.MbrType, false)])
                : _tableBack ? new(OldId, true, [new(1, MiB, 100 * MiB, 7, false)]) : Erased;
        }
    }

    // ---- GPT of the goal "HD interno do PS2" (stage 11)

    [Fact]
    public void Gpt_plan_writes_the_gpt_create_and_layout_in_the_same_order()
    {
        var mbr = new FakeTarget();
        Run(mbr, Disk(8192 * MiB), ProfileId.Ps2HddExFat);
        var gpt = new FakeTarget();
        var d = Disk(3 * TiB);
        Assert.Equal(DiskNative.GptId(DiskId), Run(gpt, d, ProfileId.Ps2HddExFat));
        Assert.True(gpt.Plan!.UseGpt);
        // The same steps as the exFAT on MBR: the provisional FAT32 before the table, then create, layout, read back.
        Assert.Equal(mbr.Calls, gpt.Calls);
        Assert.Equal(DiskNative.BuildCreateGpt(DiskId), gpt.Created);
        Assert.Equal(DiskNative.BuildGptLayout(DiskId, PartId, gpt.Plan, d.SizeBytes, 512), gpt.Layout);
        Assert.Equal([0, 3 * TiB - MiB, MiB], gpt.Writes.Take(3).Select(w => w.Offset));
        Assert.Equal(DiskNative.BuildCreateMbr(Signature), mbr.Created);
    }

    [Fact]
    public void Gpt_without_ids_fails_before_the_first_write()
    {
        var d = Disk(3 * TiB);
        var plan = Plan(d, ProfileId.Ps2HddExFat);
        foreach (var (disk, part) in ((Guid?, Guid?)[])[(null, null), (DiskId, null), (null, PartId), (Guid.Empty, PartId), (DiskId, DiskId)])
        {
            var t = new FakeTarget { Plan = plan };
            Assert.ThrowsAny<ArgumentException>(() =>
                TableWriter.Write(t, d, plan, plan.EarlyFat32(512), Signature, 1, null, () => t.Calls.Add("vai gravar"), disk, part));
            Assert.Empty(t.Calls);
            Assert.Empty(t.Writes);
        }
    }

    [Fact]
    public void Ids_for_an_mbr_plan_are_refused_before_the_first_write()
    {
        var d = Disk();
        var plan = Plan(d, ProfileId.Ps2ExFat);
        var t = new FakeTarget { Plan = plan };
        Assert.ThrowsAny<ArgumentException>(() =>
            TableWriter.Write(t, d, plan, plan.EarlyFat32(512), Signature, 1, null, () => t.Calls.Add("vai gravar"), DiskId, PartId));
        Assert.Empty(t.Calls);
    }

    [Fact]
    public void Gpt_read_back_with_another_id_type_offset_or_extra_partition_is_an_error()
    {
        var other = new Guid("E3C9E316-0B5C-4DB8-817D-F92DF00215AE"); // MSR
        var changes = new List<Func<DiskTable, DiskTable>>
        {
            t => t with { LayoutId = DiskNative.GptId(Guid.NewGuid()) },
            t => t with { Partitions = [t.Partitions[0] with { GptType = other }] },
            t => t with { Partitions = [t.Partitions[0] with { GptType = null }] },
            t => t with { Partitions = [t.Partitions[0] with { Offset = 2 * MiB }] },
            t => t with { Partitions = [t.Partitions[0] with { Length = t.Partitions[0].Length - MiB }] },
            t => t with { Partitions = [t.Partitions[0], t.Partitions[0] with { Number = 2, GptType = other }] },
            t => t with { Partitions = [] },
            t => t with { IsMbr = true },
        };
        foreach (var change in changes)
        {
            var t = new FakeTarget { GptBack = change };
            Assert.Throws<IOException>(() => Run(t, Disk(3 * TiB), ProfileId.Ps2HddExFat));
        }
        Assert.Equal(DiskNative.GptId(DiskId), Run(new FakeTarget(), Disk(3 * TiB), ProfileId.Ps2HddExFat));
    }

    [Fact]
    public void Mark_survives_until_the_gpt_is_written()
    {
        // After the 34 sectors that the protective MBR, the GPT header and its entries take, and before the partition.
        Assert.True(MarkedDisk.MarkOffset >= 34 * 512);
        var t = new FakeTarget();
        Run(t, Disk(3 * TiB), ProfileId.Ps2HddExFat);
        Assert.True(MarkedDisk.MarkOffset + MarkedDisk.MarkBytes <= t.Plan!.OffsetBytes);
        Assert.True(t.Writes[0].Data.AsSpan(MarkedDisk.MarkOffset).ToArray().Distinct().Count() > 100);
        // The mark and the empty table were proved right before the GPT was created, and nothing was written since.
        var create = t.Calls.IndexOf("cria");
        Assert.Equal(["lê tabela", "prova mesmo disco", "lê tabela", "cria", "tabela", "avisa", "lê tabela"], t.Calls.Skip(create - 3));
        Assert.Single(t.Writes, w => w.Offset < MiB);
    }

    [Theory]
    [InlineData(ProfileId.Ps2ExFat)]
    [InlineData(ProfileId.Ps2Fat32)]
    [InlineData(ProfileId.Ps3Fat32)]
    public void Mbr_plan_writes_the_same_sequence_as_before(ProfileId id)
    {
        var t = new FakeTarget();
        Assert.Equal(NewId, Run(t, Disk(), id));
        Assert.Equal(DiskNative.BuildCreateMbr(Signature), t.Created);
        Assert.Equal(DiskNative.BuildMbrLayout(Signature, t.Plan!, 512), t.Layout);
        Assert.Equal(["cria", "tabela", "avisa", "lê tabela"], t.Calls.TakeLast(4));
    }
}
