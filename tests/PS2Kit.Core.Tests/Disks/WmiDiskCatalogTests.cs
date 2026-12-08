using System.Runtime.Versioning;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Tests.Disks;

/// <summary>How raw Windows properties become a <see cref="DiskInfo"/>. Fakes only: no real disk is read.</summary>
[SupportedOSPlatform("windows")]
public class WmiDiskCatalogTests
{
    private const string VolumeId = @"\\?\Volume{44444444-0000-0000-0000-000000000000}\";
    private const char NoLetter = (char)0;
    private static readonly ProtectedPaths OnlyC = new([@"C:\"]);

    private static Dictionary<string, object?> Disk() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Number"] = 4u,
        ["Model"] = " Cruzer Blade ",
        ["SerialNumber"] = " ABC123 ",
        ["UniqueId"] = "USB-ID",
        ["BusType"] = (ushort)7,
        ["Size"] = 8_002_732_032ul,
        ["IsSystem"] = false,
        ["IsBoot"] = false,
        ["IsReadOnly"] = false,
        ["IsOffline"] = false,
        ["LogicalSectorSize"] = 512u,
        ["NumberOfPartitions"] = 1u,
        ["Path"] = @"\\?\usbstor#4",
        ["PartitionStyle"] = (ushort)1,
        ["Signature"] = 0x1234ABCDu,
        ["Guid"] = null,
    };

    private static Dictionary<string, object?> Partition() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["DiskId"] = @"\\?\USBSTOR#4",
        ["DriveLetter"] = 'G',
        ["MbrType"] = (ushort)12,
        ["AccessPaths"] = new[] { @"G:\", VolumeId },
        ["IsSystem"] = false,
        ["IsBoot"] = false,
        ["Size"] = 8_001_679_360ul,
    };

    private static Dictionary<string, object?> Volume() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Path"] = VolumeId,
        ["FileSystemLabel"] = "JOGOS",
        ["FileSystem"] = "FAT32",
        ["Size"] = 7_984_902_144ul,
        ["SizeRemaining"] = 7_000_000_000ul,
    };

    private static Dictionary<string, object?> With(Dictionary<string, object?> source, string key, object? value)
    {
        source[key] = value;
        return source;
    }

    /// <summary>A partition Windows gave no letter, folder or volume to.</summary>
    private static Dictionary<string, object?> Unmounted(string typeProperty, object type) =>
        With(With(With(With(Partition(), "AccessPaths", null), "DriveLetter", NoLetter), "MbrType", null), typeProperty, type);

    private static DiskInfo Built(
        Dictionary<string, object?> disk, Dictionary<string, object?>[] partitions, Dictionary<string, object?>[] volumes)
    {
        var info = WmiDiskCatalog.TryBuild(disk, partitions, volumes);
        Assert.NotNull(info);
        return info;
    }

    [Fact]
    public void Reads_a_normal_stick()
    {
        var d = Built(Disk(), [Partition()], [Volume()]);
        Assert.Equal(new DiskIdentity(4, "ABC123", "USB-ID", 8_002_732_032, "MBR:1234ABCD"), d.Identity);
        Assert.Equal(("Cruzer Blade", 7, 512), (d.Model, d.BusType, d.LogicalSectorSize));
        Assert.Equal((false, false, false, true), (d.IsSystem, d.IsBoot, d.IsReadOnly, d.VolumesComplete));
        var v = Assert.Single(d.Volumes);
        Assert.Equal((@"G:\", "JOGOS", "FAT32", 7_984_902_144L, 7_000_000_000L), (v.Root, v.Label, v.FileSystem, v.SizeBytes, v.FreeBytes));
        Assert.Equal([@"G:\", VolumeId], v.AccessPaths);
        Assert.Null(DiskPolicy.WhyNot(d, OnlyC));
    }

    [Theory]
    [InlineData("Number")]
    [InlineData("Size")]
    [InlineData("LogicalSectorSize")]
    public void Disk_without_an_essential_property_is_left_out(string name)
    {
        Assert.NotNull(WmiDiskCatalog.TryBuild(Disk(), [Partition()], [Volume()]));
        Assert.Null(WmiDiskCatalog.TryBuild(With(Disk(), name, null), [Partition()], [Volume()]));
        Assert.Null(WmiDiskCatalog.TryBuild(With(Disk(), name, "lixo"), [Partition()], [Volume()]));
    }

    [Theory]
    [InlineData("BusType")]
    [InlineData("IsSystem")]
    [InlineData("IsBoot")]
    [InlineData("IsReadOnly")]
    [InlineData("IsOffline")]
    [InlineData("NumberOfPartitions")]
    public void Missing_property_is_never_taken_as_safe(string name)
    {
        Assert.NotNull(DiskPolicy.WhyNot(Built(With(Disk(), name, null), [Partition()], [Volume()]), OnlyC));
        var without = Disk();
        without.Remove(name);
        Assert.NotNull(DiskPolicy.WhyNot(Built(without, [Partition()], [Volume()]), OnlyC));
    }

    [Theory]
    [InlineData("IsSystem")]
    [InlineData("IsBoot")]
    public void System_partition_marks_the_whole_disk(string name) =>
        Assert.NotNull(DiskPolicy.WhyNot(Built(Disk(), [With(Partition(), name, true)], [Volume()]), OnlyC));

    [Fact]
    public void Offline_disk_is_listed_but_refused() =>
        Assert.NotNull(DiskPolicy.WhyNot(
            Built(With(With(Disk(), "IsOffline", true), "NumberOfPartitions", 0u), [], []), OnlyC));

    [Fact]
    public void Empty_reader_is_listed_and_refused_for_size()
    {
        var disk = With(With(With(With(Disk(), "Size", 0ul), "LogicalSectorSize", 0u), "IsOffline", true), "NumberOfPartitions", 0u);
        Assert.Contains("cartão", DiskPolicy.WhyNot(Built(disk, [], []), OnlyC));
    }

    [Fact]
    public void Volume_or_partition_that_was_not_found_makes_the_list_incomplete()
    {
        Assert.False(Built(Disk(), [Partition()], []).VolumesComplete);
        Assert.False(Built(Disk(), [], []).VolumesComplete);
        Assert.False(Built(Disk(), [Unmounted("MbrType", (ushort)12)], []).VolumesComplete);
        Assert.False(Built(Disk(), [Partition()], [With(Volume(), "Size", null)]).VolumesComplete);
        // Unreadable volume list, yet the letter is still known.
        Assert.Equal(@"G:\", Assert.Single(Built(Disk(), [Partition()], []).Volumes).Root);
    }

    [Fact]
    public void Partition_windows_does_not_mount_is_fine_but_dynamic_and_pool_disks_are_not()
    {
        Assert.True(Built(Disk(), [Unmounted("MbrType", (ushort)0x83)], []).VolumesComplete);
        Assert.True(Built(Disk(), [Unmounted("GptType", "{e3c9e316-0b5c-4db8-817d-f92df00215ae}")], []).VolumesComplete);
        Assert.False(Built(Disk(), [Unmounted("MbrType", (ushort)0x42)], []).VolumesComplete);
        Assert.False(Built(Disk(), [Unmounted("GptType", "{AF9B60A0-1431-4F62-BC68-3311714A69AD}")], []).VolumesComplete);
        Assert.False(Built(Disk(), [Unmounted("GptType", "{e75caf8f-f680-4cee-afa3-b001e56efc2d}")], []).VolumesComplete);
        Assert.False(Built(Disk(), [Unmounted("GptType", "")], []).VolumesComplete);
    }

    [Fact]
    public void Folder_mount_is_listed_and_refused()
    {
        var partition = With(With(Partition(), "DriveLetter", NoLetter), "AccessPaths", new[] { @"D:\Pontos\usb\", VolumeId });
        var d = Built(Disk(), [partition], [Volume()]);
        Assert.Equal(@"D:\Pontos\usb\", Assert.Single(d.Volumes).Root);
        Assert.NotNull(DiskPolicy.WhyNot(d, OnlyC));
    }

    [Fact]
    public void Partition_of_another_disk_that_took_the_number_leaves_the_disk_out()
    {
        Assert.NotNull(WmiDiskCatalog.TryBuild(Disk(), [Partition()], [Volume()]));
        Assert.Null(WmiDiskCatalog.TryBuild(Disk(), [With(Partition(), "DiskId", @"\\?\usbstor#OUTRO")], [Volume()]));
    }

    [Fact]
    public void Disk_whose_partitions_cannot_be_read_is_listed_refused_and_the_others_stay()
    {
        var other = With(Disk(), "Number", 5u);
        var list = WmiDiskCatalog.Assemble([other, Disk()], n => n == 4 ? [Partition()] : null, [Volume()]);
        Assert.Equal([4, 5], list.Select(d => d.Number));
        Assert.Null(DiskPolicy.WhyNot(list[0], OnlyC));

        var unread = list[1];
        Assert.True(unread.PartitionsUnread);
        Assert.Equal((false, null, null), (unread.VolumesComplete, unread.IsSystem, unread.IsBoot)); // a partition could have said yes
        foreach (var refusal in new[] { DiskPolicy.WhyNot(unread, OnlyC), DiskPolicy.WhyNot(unread, OnlyC, allowVirtual: true) })
        {
            Assert.Contains("partições", refusal);
            Assert.Contains("atualize a lista", refusal);
        }
    }

    [Fact]
    public void Blank_disk_whose_partitions_cannot_be_read_is_never_taken_as_empty()
    {
        var blank = With(With(Disk(), "NumberOfPartitions", 0u), "PartitionStyle", (ushort)0);
        Assert.NotNull(DiskPolicy.WhyNot(Assert.Single(WmiDiskCatalog.Assemble([blank], _ => null, [])), OnlyC));
        // The same disk, read, is eligible: the refusal above comes from the reading.
        Assert.Null(DiskPolicy.WhyNot(Assert.Single(WmiDiskCatalog.Assemble([blank], _ => [], [])), OnlyC));
    }

    [Fact]
    public void Internal_disk_whose_partitions_cannot_be_read_keeps_the_internal_reason()
    {
        var list = WmiDiskCatalog.Assemble([With(Disk(), "BusType", (ushort)17)], _ => null, []);
        Assert.Contains("nunca formata discos internos", DiskPolicy.WhyNot(Assert.Single(list), OnlyC));
    }

    [Fact]
    public void Unreadable_volume_list_makes_every_disk_incomplete()
    {
        var blank = With(Disk(), "NumberOfPartitions", 0u);
        Assert.False(Assert.Single(WmiDiskCatalog.Assemble([blank], _ => [], null)).VolumesComplete);
        Assert.True(Assert.Single(WmiDiskCatalog.Assemble([blank], _ => [], [])).VolumesComplete);
    }

    [Fact]
    public void Volume_that_belongs_to_no_partition_may_be_on_a_disk_without_partitions()
    {
        var blank = With(With(With(Disk(), "Number", 5u), "NumberOfPartitions", 0u), "Path", "outro");
        Dictionary<string, object?> Stray(uint type, ulong size) =>
            With(With(With(Volume(), "Path", @"\\?\Volume{55555555-0000-0000-0000-000000000000}\"), "DriveType", type), "Size", size);
        bool BlankIsComplete(Dictionary<string, object?> stray)
        {
            var list = WmiDiskCatalog.Assemble([Disk(), blank], n => n == 4 ? [Partition()] : [], [Volume(), stray]);
            Assert.True(list[0].VolumesComplete);
            return list[1].VolumesComplete;
        }

        Assert.False(BlankIsComplete(Stray(2, 8_000_000_000)));
        Assert.True(BlankIsComplete(Stray(2, 0)));             // empty card reader
        Assert.True(BlankIsComplete(Stray(5, 700_000_000)));   // CD/DVD drive
    }

    [Theory]
    [InlineData("GptType", "{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}")] // EFI
    [InlineData("GptType", "{de94bba4-06d1-4d40-a16a-bfd50179d6ac}")] // recovery
    [InlineData("GptType", "{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}")] // basic data
    [InlineData("GptType", "{12345678-0000-0000-0000-000000000000}")] // unknown
    [InlineData("MbrType", 0x27)] // recovery
    [InlineData("MbrType", 0xEF)] // EFI
    [InlineData("MbrType", 0x17)] // hidden NTFS
    [InlineData("MbrType", 0x1C)] // hidden FAT32
    [InlineData("MbrType", 0xEE)]
    [InlineData("MbrType", 0x99)] // unknown
    public void Partition_without_paths_is_unread_unless_its_type_is_known_to_have_none(string property, object type)
    {
        var d = Built(Disk(), [Unmounted(property, type is int mbr ? (ushort)mbr : type)], []);
        Assert.False(d.VolumesComplete);
        Assert.NotNull(DiskPolicy.WhyNot(d, OnlyC));
    }

    [Theory]
    [InlineData("MbrType", 0x05)]
    [InlineData("MbrType", 0x0F)]
    [InlineData("MbrType", 0x82)]
    [InlineData("GptType", "{0fc63daf-8483-4772-8e79-3d69d8477de4}")]
    public void Linux_and_extended_partitions_may_have_no_volume(string property, object type) =>
        Assert.True(Built(Disk(), [Unmounted(property, type is int mbr ? (ushort)mbr : type)], []).VolumesComplete);

    [Fact]
    public void Stray_volume_also_makes_a_disk_with_an_unmounted_partition_incomplete()
    {
        var linux = Unmounted("MbrType", (ushort)0x83);
        Assert.True(Assert.Single(WmiDiskCatalog.Assemble([Disk()], _ => [linux], [])).VolumesComplete);
        var d = Assert.Single(WmiDiskCatalog.Assemble([Disk()], _ => [linux], [Volume()]));
        Assert.False(d.VolumesComplete);
        Assert.NotNull(DiskPolicy.WhyNot(d, OnlyC));
    }

    [Fact]
    public void Layout_id_comes_from_the_partition_table()
    {
        static Dictionary<string, object?> Styled(int style, object? signature, object? guid) =>
            With(With(With(Disk(), "PartitionStyle", (ushort)style), "Signature", signature), "Guid", guid);

        Assert.Equal("MBR:0000BEEF", Built(Styled(1, 0xBEEFu, null), [Partition()], [Volume()]).LayoutId);
        Assert.Equal("GPT:{ABCDEF00-0000-0000-0000-000000000000}",
            Built(Styled(2, null, "{abcdef00-0000-0000-0000-000000000000}"), [Partition()], [Volume()]).LayoutId);
        Assert.Null(Built(With(Styled(0, null, null), "NumberOfPartitions", 0u), [], []).LayoutId);
        // A table whose id cannot be read must not look like a RAW disk.
        Assert.Null(WmiDiskCatalog.TryBuild(Styled(1, null, null), [Partition()], [Volume()]));
        Assert.Null(WmiDiskCatalog.TryBuild(Styled(2, null, null), [Partition()], [Volume()]));
        Assert.Null(WmiDiskCatalog.TryBuild(Styled(9, 1u, "x"), [Partition()], [Volume()]));
        Assert.Null(WmiDiskCatalog.TryBuild(With(Disk(), "PartitionStyle", null), [Partition()], [Volume()]));
    }

    [Theory]
    [InlineData("IsSystem")]
    [InlineData("IsBoot")]
    public void Partition_that_does_not_say_if_it_is_system_refuses_the_disk(string name) =>
        Assert.NotNull(DiskPolicy.WhyNot(Built(Disk(), [With(Partition(), name, null)], [Volume()]), OnlyC));

    [Fact]
    public void Partition_that_cannot_be_tied_to_the_disk_leaves_the_disk_out()
    {
        Assert.Null(WmiDiskCatalog.TryBuild(Disk(), [With(Partition(), "DiskId", null)], [Volume()]));
        Assert.Null(WmiDiskCatalog.TryBuild(With(Disk(), "Path", null), [Partition()], [Volume()]));
    }
}
