using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>Byte layouts against the documented Windows structures. No disk is opened.</summary>
public class DiskNativeTests
{
    private static readonly FormatProfile Fat32 = FormatProfile.All.Single(p => p.Id == ProfileId.Ps2Fat32);
    private static readonly FormatPlan Plan = new(Fat32, 1_048_576, 8L << 30, 32768, false);

    private static DiskInfo Usb() =>
        new(4, "Cruzer Blade", "4150344C3631350F", "ID-1", 7, 8_002_732_032, false, false, false, 512, []) { LayoutId = "MBR:11112222" };

    private static DiskTable Table(string? id, params PartitionEntry[] partitions) => new(id, true, partitions);
    private static DiskFacts Facts() => new(7, "4150344C3631350F", 8_002_732_032, Table("MBR:11112222"));

    [Fact]
    public void Partition_information_ex_has_the_documented_layout()
    {
        Assert.Equal(144, Marshal.SizeOf<PartitionInformationEx>());
        AssertOffsets<PartitionInformationEx>(
            ("PartitionStyle", 0), ("StartingOffset", 8), ("PartitionLength", 16), ("PartitionNumber", 24), ("RewritePartition", 28),
            ("IsServicePartition", 29), ("MbrType", 32), ("BootIndicator", 33), ("RecognizedPartition", 34), ("HiddenSectors", 36));
    }

    [Fact]
    public void Drive_layout_information_ex_header_has_the_documented_layout()
    {
        Assert.Equal(48, Marshal.SizeOf<DriveLayoutInformationEx>());
        AssertOffsets<DriveLayoutInformationEx>(("PartitionStyle", 0), ("PartitionCount", 4), ("MbrSignature", 8), ("GptDiskId", 8));
    }

    private static void AssertOffsets<T>(params (string Field, int Offset)[] fields) =>
        Assert.All(fields, f => Assert.Equal(f.Offset, (int)Marshal.OffsetOf<T>(f.Field)));

    [Theory]
    [InlineData(512, 2048)]
    [InlineData(4096, 256)]
    public void Mbr_layout_has_one_inactive_partition_and_three_empty_ones(int sector, int hidden)
    {
        var b = DiskNative.BuildMbrLayout(0xA1B2C3D4, Plan, sector);
        Assert.Equal(48 + 4 * 144, b.Length);
        Assert.Equal(0, BitConverter.ToInt32(b, 0));
        Assert.Equal(4, BitConverter.ToInt32(b, 4));
        Assert.Equal(0xA1B2C3D4, BitConverter.ToUInt32(b, 8));
        Assert.Equal(1_048_576, BitConverter.ToInt64(b, 48 + 8));
        Assert.Equal(8L << 30, BitConverter.ToInt64(b, 48 + 16));
        Assert.Equal(1, BitConverter.ToInt32(b, 48 + 24));
        Assert.Equal(0x0C, b[48 + 32]);
        Assert.Equal(0, b[48 + 33]);
        Assert.Equal(1, b[48 + 34]);
        Assert.Equal(hidden, BitConverter.ToInt32(b, 48 + 36));
        for (var i = 0; i < 4; i++) Assert.Equal(1, b[48 + i * 144 + 28]);
        for (var i = 1; i < 4; i++) Assert.Equal(1, b.AsSpan(48 + i * 144, 144).ToArray().Sum(x => x));

        var table = DiskNative.ParseTable(b);
        Assert.Equal("MBR:A1B2C3D4", table.LayoutId);
        Assert.Equal([new PartitionEntry(1, 1_048_576, 8L << 30, 0x0C, false)], table.Partitions);
    }

    [Fact]
    public void Create_disk_has_the_documented_size()
    {
        var b = DiskNative.BuildCreateMbr(0xA1B2C3D4);
        Assert.Equal(24, b.Length);
        Assert.Equal(0, BitConverter.ToInt32(b, 0));
        Assert.Equal(0xA1B2C3D4, BitConverter.ToUInt32(b, 4));
    }

    [Fact]
    public void Gpt_id_is_written_as_the_catalog_writes_it()
    {
        var b = new byte[192];
        b[0] = 1;
        b[4] = 1;
        new Guid("fa8dad49-b5df-4504-931d-0462b477af6d").TryWriteBytes(b.AsSpan(8));
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(48 + 16), 1000);
        var t = DiskNative.ParseTable(b);
        Assert.False(t.IsMbr);
        Assert.Equal("GPT:{FA8DAD49-B5DF-4504-931D-0462B477AF6D}", t.LayoutId);
        Assert.Single(t.Partitions);
    }

    [Fact]
    public void Truncated_or_unknown_answers_are_refused()
    {
        var b = DiskNative.BuildMbrLayout(1, Plan, 512);
        Assert.Throws<IOException>(() => DiskNative.ParseTable(b.AsSpan(0, 47)));
        Assert.Throws<IOException>(() => DiskNative.ParseTable(b.AsSpan(0, 300)));
        Assert.Throws<IOException>(() => DiskNative.ParseTable([9, 0, 0, 0, .. new byte[44]]));
        Assert.Throws<IOException>(() => DiskNative.ParseDescriptor(new byte[20]));
        Assert.Throws<IOException>(() => DiskNative.ParseExtents(new byte[4]));
        Assert.Throws<IOException>(() => DiskNative.ParseExtents([2, 0, 0, 0, .. new byte[28]]));
    }

    private static byte[] Descriptor(int bus, int serialOffset, string tail)
    {
        var b = new byte[40 + tail.Length];
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), b.Length);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), serialOffset);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), bus);
        Encoding.Latin1.GetBytes(tail).CopyTo(b, 40);
        return b;
    }

    [Fact]
    public void Serial_is_cleaned_like_the_catalog_does()
    {
        Assert.Equal((7, "ZFL8M3VS"), DiskNative.ParseDescriptor(Descriptor(7, 40, "            ZFL8M3VS \0")));
        Assert.Equal((7, null), DiskNative.ParseDescriptor(Descriptor(7, 0, "\0")));
        Assert.Equal((7, null), DiskNative.ParseDescriptor(Descriptor(7, -1, "\0")));
        Assert.Equal((7, null), DiskNative.ParseDescriptor(Descriptor(7, 40, "   \0")));
        Assert.Throws<IOException>(() => DiskNative.ParseDescriptor(Descriptor(7, 4000, "A\0")));
        Assert.Throws<IOException>(() => DiskNative.ParseDescriptor(Descriptor(7, 12, "A\0"))); // inside the header
        Assert.Throws<IOException>(() => DiskNative.ParseDescriptor(Descriptor(7, 40, "SEM FIM")));
    }

    [Fact]
    public void Extents_are_read_from_the_documented_offsets()
    {
        var b = new byte[32];
        b[0] = 1;
        b[8] = 3;
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(16), 1_048_576);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(24), 77);
        Assert.Equal([new VolumeExtent(3, 1_048_576, 77)], DiskNative.ParseExtents(b));
    }

    [Fact]
    public void Same_disk_is_accepted() => Assert.Null(DiskNative.WhyDifferent(Usb(), Facts(), "MBR:11112222", false));

    [Fact]
    public void Any_difference_on_the_handle_is_refused()
    {
        static void Refused(DiskInfo d, DiskFacts f, string? layout = "MBR:11112222", bool allowVirtual = false) =>
            Assert.NotNull(DiskNative.WhyDifferent(d, f, layout, allowVirtual));

        Refused(Usb(), Facts() with { BusType = 12 });
        Refused(Usb() with { BusType = null }, Facts());
        Refused(Usb(), Facts() with { Serial = null });
        Refused(Usb() with { Serial = null }, Facts());
        Refused(Usb(), Facts() with { Serial = "4150344c3631350f" });
        Refused(Usb(), Facts() with { Length = 8_002_732_544 });
        Refused(Usb() with { SizeBytes = 0 }, Facts() with { Length = 0 });
        Refused(Usb(), Facts() with { Table = Table("MBR:11112223") });
        Refused(Usb(), Facts() with { Table = Table(null) });
        Refused(Usb(), Facts(), layout: null);
        // Internal buses are refused even when both sides agree.
        foreach (var bus in new[] { 0, 1, 3, 8, 11, 14, 15, 16, 17 })
            Refused(Usb() with { BusType = bus }, Facts() with { BusType = bus });
        Refused(Usb() with { BusType = 11 }, Facts() with { BusType = 11 }, allowVirtual: true);
        Assert.Null(DiskNative.WhyDifferent(Usb() with { BusType = 15 }, Facts() with { BusType = 15 }, "MBR:11112222", true));
    }

    [Fact]
    public void Blank_disk_may_look_like_an_mbr_without_signature_and_without_partitions()
    {
        var blank = Usb() with { LayoutId = null };
        Assert.Null(DiskNative.WhyDifferent(blank, Facts() with { Table = Table(null) }, null, false));
        Assert.Null(DiskNative.WhyDifferent(blank, Facts() with { Table = Table("MBR:00000000") }, null, false));
        Assert.NotNull(DiskNative.WhyDifferent(
            blank, Facts() with { Table = Table("MBR:00000000", new PartitionEntry(1, 0, 10, 7, false)) }, null, false));
    }

    [Theory]
    [InlineData(5, true)]   // what FSCTL_LOCK_VOLUME answers when a file is open
    [InlineData(32, true)]
    [InlineData(33, true)]
    [InlineData(170, true)]
    [InlineData(21, false)] // not ready: pulled out
    [InlineData(2, false)]
    [InlineData(1117, false)]
    public void Only_some_lock_errors_mean_in_use(int windowsError, bool inUse) =>
        Assert.Equal(inUse, DiskNative.IsInUse(new IOException("x", unchecked((int)0x80070000) | windowsError)));

    [Theory]
    [InlineData(5)]
    [InlineData(32)]
    [InlineData(33)]
    public void Refused_access_to_a_volume_names_who_uses_it(int windowsError)
    {
        var refused = new IOException("x", unchecked((int)0x80070000) | windowsError);
        var e = Assert.Throws<VolumeInUseException>(() => DiskNative.ExplainInUse<int>(() => throw refused, "texto", () => ["Monitor"]));
        Assert.Equal(("texto", "Monitor"), (e.Message, Assert.Single(e.Programs)));
        Assert.Same(refused, e.InnerException);
    }

    [Fact]
    public void Other_errors_of_the_access_stay_as_they_are()
    {
        static IReadOnlyList<string> NotAsked() => throw new InvalidOperationException("asked");
        Assert.Equal(7, DiskNative.ExplainInUse(() => 7, "texto", NotAsked));
        foreach (var other in (Exception[])[
            new IOException("x", unchecked((int)0x80070000) | 1117), new IOException("x"),
            new DiskChangedException("x"), new DiskChangedException("x", new IOException("y", unchecked((int)0x80070005)))])
            Assert.Same(other, Assert.ThrowsAny<Exception>(() => DiskNative.ExplainInUse<int>(() => throw other, "texto", NotAsked)));
    }

    [Fact]
    public void Volume_that_gets_another_path_is_tried_again()
    {
        var paths = new Queue<string>(["velho", "novo"]);
        var used = new List<string>();
        var result = DiskNative.UseVolume(paths.Dequeue, p => p == "novo", p =>
        {
            used.Add(p);
            return p == "velho" ? throw new IOException("gone") : "feito em " + p;
        });
        Assert.Equal("feito em novo", result);
        Assert.Equal(["velho", "novo"], used);
    }

    [Fact]
    public void Error_on_a_volume_that_is_still_there_is_not_tried_again()
    {
        var uses = 0;
        Assert.Throws<IOException>(() => DiskNative.UseVolume<string>(() => "v", _ => true, _ => { uses++; throw new IOException("bad"); }));
        Assert.Equal(1, uses);
    }

    [Fact]
    public void Volume_that_keeps_disappearing_is_given_up()
    {
        var uses = 0;
        var e = Assert.Throws<IOException>(() => DiskNative.UseVolume<string>(() => "v", _ => false, _ => { uses++; throw new IOException("gone"); }));
        Assert.Equal("gone", e.Message);
        Assert.Equal(3, uses);
    }

    [Fact]
    public void First_error_is_kept_when_the_volume_never_comes_back()
    {
        var finds = 0;
        var e = Assert.Throws<IOException>(() => DiskNative.UseVolume<string>(
            () => ++finds == 1 ? "v" : throw new IOException("never came"), _ => false, _ => throw new IOException("gone")));
        Assert.Equal("never came", e.Message);
        Assert.Equal("gone", e.InnerException?.Message);
    }

    [Fact]
    public void Erased_table_has_no_partition_or_only_one_over_the_whole_disk()
    {
        Assert.True(DiskNative.IsTableGone(Table(null)));
        Assert.True(DiskNative.IsTableGone(Table("MBR:00000000")));
        Assert.True(DiskNative.IsTableGone(Table("MBR:00000000", new PartitionEntry(1, 0, 8_002_732_032, 6, false))));
        Assert.False(DiskNative.IsTableGone(Table("MBR:11112222", new PartitionEntry(1, 1_048_576, 1000, 7, false))));
        Assert.False(DiskNative.IsTableGone(Table("MBR:0", new PartitionEntry(1, 0, 1000, 6, false), new PartitionEntry(2, 1000, 1000, 6, false))));
    }

    private static byte[] Ids(int count, params long[] ids)
    {
        var b = new byte[8 + ids.Length * 8];
        BitConverter.TryWriteBytes(b, count);
        for (var i = 0; i < ids.Length; i++) BitConverter.TryWriteBytes(b.AsSpan(8 + i * 8), ids[i]);
        return b;
    }

    [Fact]
    public void Process_ids_are_read_from_byte_8_and_a_cut_list_is_refused()
    {
        Assert.Equal([4L, 1234L], DiskNative.ParseProcessIds(Ids(2, 4, 1234, 999)));
        Assert.Empty(DiskNative.ParseProcessIds(Ids(0)));
        Assert.Throws<IOException>(() => DiskNative.ParseProcessIds(new byte[3]));
        Assert.Throws<IOException>(() => DiskNative.ParseProcessIds(Ids(2, 4)));
        Assert.Throws<IOException>(() => DiskNative.ParseProcessIds(Ids(-1, 4)));
    }

    [Fact]
    public void Programs_are_named_only_when_they_are_few_and_all_known()
    {
        static string? Name(long id) => id switch { 9 => null, 8 => " \r\n", 7 => "a\nb" + new string('x', 100), 6 or 5 => "Monitor", _ => "p" + id };
        Assert.Equal(["Monitor"], DiskNative.FewPrograms([1, 5, 6], 1, Name)); // ours is left out, repeated names are one
        Assert.Equal(["p2", "p3", "p4"], DiskNative.FewPrograms([4, 3, 2], 1, Name));
        Assert.Empty(DiskNative.FewPrograms([2, 3, 4, 5], 1, Name));
        Assert.Empty(DiskNative.FewPrograms([2, 9], 1, Name));
        Assert.Empty(DiskNative.FewPrograms([8], 1, Name));
        Assert.Empty(DiskNative.FewPrograms([1], 1, Name));
        Assert.Equal("ab" + new string('x', 38), Assert.Single(DiskNative.FewPrograms([7], 1, Name)));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void Asking_who_uses_something_never_throws()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                using var ours = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                // Positive control: the question works here, and answers with the owner of the other handle (us).
                Assert.Contains(Environment.ProcessId, DiskDevice.ProcessesUsing(file));
                // For the user we are left out. An antivirus may be there for a moment.
                Assert.DoesNotContain(System.Diagnostics.Process.GetCurrentProcess().ProcessName, DiskDevice.ProgramsUsing(file));
            }
            Assert.Empty(DiskDevice.ProgramsUsing(path + "-missing"));
            var closed = File.OpenHandle(path);
            closed.Dispose();
            Assert.Empty(DiskDevice.ProgramsUsing(closed));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Serial_comes_from_a_fat32_boot_sector_and_from_nothing_else()
    {
        var volume = new MemoryStream();
        Fat32Writer.Write(volume, Fat32Layout.Compute(512 * 1_048_576L, 4096), "PS2", 0x89ABCDEF, 2048, null, CancellationToken.None);
        var start = volume.ToArray()[..4096];
        Assert.Equal(0x89ABCDEF, DiskNative.Fat32Serial(start));

        Assert.Null(DiskNative.Fat32Serial(new byte[4096]));
        Assert.Null(DiskNative.Fat32Serial(start.AsSpan(0, 511)));
        foreach (var at in (int[])[66, 82, 510]) // extended signature, file system name, end of sector
        {
            var other = start.ToArray();
            other[at] ^= 1;
            Assert.Null(DiskNative.Fat32Serial(other));
        }
    }

    [Fact]
    public void Formatted_volume_is_looked_for_again_after_a_passing_failure_but_never_without_the_proof()
    {
        var proofs = 0;
        string? Look(Func<string?> find, Func<string, string?> fs) => DiskNative.FormattedVolume(() => proofs++, find, fs, "exFAT");

        Assert.Null(Look(() => throw new IOException("a moment"), _ => "exFAT"));
        Assert.Null(Look(() => "v", _ => throw new IOException("a moment")));
        Assert.Null(Look(() => null, _ => "exFAT"));
        Assert.Null(Look(() => "v", _ => null));
        Assert.Null(Look(() => "v", _ => "FAT32"));
        Assert.Equal("v", Look(() => "v", _ => "exFAT"));
        Assert.Equal(6, proofs);

        Assert.Throws<IOException>(() => DiskNative.FormattedVolume(() => throw new IOException("another disk"), () => "v", _ => "exFAT", "exFAT"));
    }

    [Fact]
    public void Windows_itself_is_never_named()
    {
        static string? Name(long id) => id switch { 4 => "System", 5 => "svchost", 6 => "msmpeng", 7 => "SearchIndexer", 8 => "explorer", _ => "Monitor" };
        Assert.Empty(DiskNative.FewPrograms([4, 5, 6, 7, 8], 1, Name));
        Assert.Equal(["Monitor"], DiskNative.FewPrograms([4, 5, 6, 7, 8, 9], 1, Name));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void What_is_written_at_a_position_is_read_back_from_it()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
            var data = new byte[4096];
            Random.Shared.NextBytes(data);
            DiskDevice.WriteAt(file, 8192, data);
            Assert.Equal(data, DiskDevice.ReadAt(file, 8192, 4096));
            Assert.Equal(new byte[4096], DiskDevice.ReadAt(file, 0, 4096));
            Assert.Throws<IOException>(() => DiskDevice.ReadAt(file, 8192 + 2048, 4096)); // only half of it exists
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(43006u, true)]
    [InlineData(0u, false)]
    [InlineData(4u, false)]
    [InlineData(null, false)]
    public void Only_the_measured_code_is_a_format_refusal(uint? code, bool refusal) =>
        Assert.Equal(refusal, DiskNative.IsFormatRefusal(code));

    [Fact]
    public void Storage_errors_do_not_pass_as_success()
    {
        Assert.Null(DiskNative.StorageError(0, null));
        Assert.Null(DiskNative.StorageError(0, "  "));
        Assert.Contains("42", DiskNative.StorageError(42, null));
        Assert.Contains("texto", DiskNative.StorageError(0, "texto"));
        Assert.NotNull(DiskNative.StorageError(null, null));
        Assert.NotNull(DiskNative.StorageError(4096, null));
    }

    // ---- GPT of one partition (stage 11)

    private const long MiB = 1_048_576;
    private const long TiB = 1_099_511_627_776;
    private static readonly Guid DiskId = new("0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0");
    private static readonly Guid PartId = new("11223344-5566-7788-99AA-BBCCDDEEFF00");
    private static readonly Guid Msr = new("E3C9E316-0B5C-4DB8-817D-F92DF00215AE");
    private static readonly Guid Efi = new("C12A7328-F81F-11D2-BA4B-00A0C93EC93B");

    private static FormatPlan HddPlan(long size) =>
        FormatPlan.Create(Usb() with { SizeBytes = size }, FormatProfile.Of(ProfileId.Ps2HddExFat));

    [Fact]
    public void Basic_data_is_the_documented_guid() =>
        Assert.Equal(new Guid("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7"), DiskNative.BasicData);

    [Fact]
    public void Create_gpt_has_the_exact_bytes()
    {
        var b = DiskNative.BuildCreateGpt(DiskId);
        Assert.Equal(24, b.Length);
        Assert.Equal(1, BitConverter.ToInt32(b, 0));
        Assert.Equal(DiskId, new Guid(b.AsSpan(4, 16)));
        Assert.Equal(128, BitConverter.ToInt32(b, 20));
        Assert.Equal(DiskId.ToByteArray(), b[4..20]);
    }

    [Fact]
    public void Gpt_id_is_the_same_text_as_the_parsed_table()
    {
        Assert.Equal("GPT:{0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0}", DiskNative.GptId(DiskId));
        var plan = HddPlan(3 * TiB);
        Assert.Equal(DiskNative.GptId(DiskId), DiskNative.ParseTable(DiskNative.BuildGptLayout(DiskId, PartId, plan, 3 * TiB, 512)).LayoutId);
    }

    [Fact]
    public void Gpt_layout_has_one_basic_data_partition_at_1_mib()
    {
        var plan = HddPlan(3 * TiB);
        var b = DiskNative.BuildGptLayout(DiskId, PartId, plan, 3 * TiB, 512);
        Assert.Equal(48 + 144, b.Length);
        Assert.Equal(1, BitConverter.ToInt32(b, 0));                 // GPT
        Assert.Equal(1, BitConverter.ToInt32(b, 4));                 // one partition
        Assert.Equal(DiskId, new Guid(b.AsSpan(8, 16)));
        Assert.Equal(34 * 512, BitConverter.ToInt64(b, 24));         // first usable byte
        Assert.Equal(3 * TiB - 34 * 512 - 33 * 512, BitConverter.ToInt64(b, 32));
        Assert.Equal(128, BitConverter.ToInt32(b, 40));
        var e = b.AsSpan(48);
        Assert.Equal(1, BitConverter.ToInt32(e[..4]));
        Assert.Equal(MiB, BitConverter.ToInt64(e[8..16]));
        Assert.Equal(plan.PartitionBytes, BitConverter.ToInt64(e[16..24]));
        Assert.Equal(1, BitConverter.ToInt32(e[24..28]));
        Assert.Equal(1, e[28]);                                      // RewritePartition
        Assert.Equal(0, e[29]);                                      // not a service partition
        Assert.Equal(DiskNative.BasicData, new Guid(e[32..48]));
        Assert.Equal(PartId, new Guid(e[48..64]));
    }

    [Fact]
    public void Gpt_layout_has_no_attributes_and_no_msr()
    {
        var b = DiskNative.BuildGptLayout(DiskId, PartId, HddPlan(3 * TiB), 3 * TiB, 512);
        var e = b.AsSpan(48);
        Assert.Equal(0L, BitConverter.ToInt64(e[64..72]));           // not hidden, not read-only, not required
        Assert.Equal(-1, e[72..144].IndexOfAnyExcept((byte)0));      // empty name
        Assert.Equal(1, BitConverter.ToInt32(b, 4));                 // nothing else: no MSR, no EFI
        Assert.DoesNotContain(Msr, new[] { new Guid(e[32..48]) });
        Assert.DoesNotContain(Efi, new[] { new Guid(e[32..48]) });
    }

    [Theory]
    [InlineData(2_199_023_255_552 + 2 * 1_048_576)]
    [InlineData(2_199_023_255_552 + 1_048_576)]
    [InlineData(3 * 1_099_511_627_776)]
    [InlineData(3 * 1_099_511_627_776 + 4096 + 512)]
    [InlineData(16 * 1_099_511_627_776)]
    public void Gpt_usable_area_holds_the_partition_of_the_plan(long size)
    {
        var plan = HddPlan(size);
        var b = DiskNative.BuildGptLayout(DiskId, PartId, plan, size, 512);
        var first = BitConverter.ToInt64(b, 24);
        var usable = BitConverter.ToInt64(b, 32);
        Assert.True(plan.OffsetBytes >= first);
        Assert.True(plan.OffsetBytes + plan.PartitionBytes <= first + usable);
        Assert.True(first + usable <= size - 33 * 512);
    }

    [Fact]
    public void Gpt_layout_refuses_what_does_not_fit_before_writing_anything()
    {
        var plan = HddPlan(3 * TiB);
        Assert.Throws<ArgumentException>(() => DiskNative.BuildGptLayout(DiskId, PartId, plan, 2 * TiB, 512));
        Assert.Throws<ArgumentException>(() => DiskNative.BuildGptLayout(DiskId, PartId, plan, 3 * TiB, 4096));
        Assert.Throws<ArgumentException>(() => DiskNative.BuildGptLayout(DiskId, PartId, plan with { OffsetBytes = 512 }, 3 * TiB, 512));
        Assert.Throws<ArgumentException>(() => DiskNative.BuildGptLayout(Guid.Empty, PartId, plan, 3 * TiB, 512));
        Assert.Throws<ArgumentException>(() => DiskNative.BuildGptLayout(DiskId, Guid.Empty, plan, 3 * TiB, 512));
        Assert.Throws<ArgumentException>(() => DiskNative.BuildGptLayout(DiskId, DiskId, plan, 3 * TiB, 512));
        Assert.Throws<ArgumentException>(() => DiskNative.BuildCreateGpt(Guid.Empty));
    }

    [Fact]
    public void Parse_reads_back_what_was_built_for_gpt()
    {
        var plan = HddPlan(3 * TiB);
        var t = DiskNative.ParseTable(DiskNative.BuildGptLayout(DiskId, PartId, plan, 3 * TiB, 512));
        Assert.False(t.IsMbr);
        Assert.Equal(DiskNative.GptId(DiskId), t.LayoutId);
        Assert.Equal([new PartitionEntry(1, MiB, plan.PartitionBytes, 0, false, DiskNative.BasicData)], t.Partitions);
    }

    [Fact]
    public void Parse_of_mbr_has_no_gpt_type()
    {
        var t = DiskNative.ParseTable(DiskNative.BuildMbrLayout(0xA1B2C3D4, Plan, 512));
        Assert.All(t.Partitions, p => Assert.Null(p.GptType));
    }

    /// <summary>Pinned before stage 11 changed this file: the three old goals write the same table bytes as before.</summary>
    [Fact]
    public void Mbr_bytes_did_not_change()
    {
        var hashes = new List<string>
        {
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(DiskNative.BuildCreateMbr(0xA1B2C3D4))),
        };
        foreach (var id in (ProfileId[])[ProfileId.Ps2ExFat, ProfileId.Ps2Fat32, ProfileId.Ps3Fat32])
            foreach (var sector in (int[])[512, 4096])
            {
                var plan = FormatPlan.Create(Usb() with { SizeBytes = 8L << 30, LogicalSectorSize = sector }, FormatProfile.Of(id));
                hashes.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(DiskNative.BuildMbrLayout(0xA1B2C3D4, plan, sector))));
            }
        Assert.Equal(
            "073BE7E07F9116F8EE64904BC624B441451C2B1D10E1E487834DBB264465364C " +
            "1217C74FE9BEA368D2EE1EF4404557EF93B51BB7631C56F4D98DD3A544AE016D " +
            "A164F75EF1C2D01C79AC2AEE7FC426E01FA5434F0C175DC37D75FC9FC01AC74C " +
            "5BCA6835FCD42500BE209F0F0A20CF11AE4F8819731196069B521EFF4D8CD5D9 " +
            "24BD79A1D12C2FB89F80DF9B4CF2521DE6FF1F9FF5C8BDC1B626267046EFD257 " +
            "5BCA6835FCD42500BE209F0F0A20CF11AE4F8819731196069B521EFF4D8CD5D9 " +
            "24BD79A1D12C2FB89F80DF9B4CF2521DE6FF1F9FF5C8BDC1B626267046EFD257",
            string.Join(" ", hashes));
    }
}

