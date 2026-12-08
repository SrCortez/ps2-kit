using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Tests.Disks;

public class DiskPolicyTests
{
    private const long TwoTb = 2_199_023_255_552;
    private const string VolumeG = @"\\?\Volume{11111111-0000-0000-0000-000000000000}\";
    private static readonly ProtectedPaths None = new([]);

    private static VolumeInfo Volume(string? root, params string[] accessPaths) =>
        new(root, "JOGOS", "FAT32", 8_000_000_000, 7_000_000_000) { AccessPaths = accessPaths };

    private static DiskInfo Usb() =>
        new(4, "Cruzer Blade", "SERIE-1", "ID-1", 7, 8_002_732_032, false, false, false, 512, [Volume(@"G:\", @"G:\", VolumeG)])
        {
            VolumesComplete = true,
        };

    /// <summary>Refused by the public rule and also when the tests' virtual disks are allowed.</summary>
    private static void Refused(DiskInfo disk, ProtectedPaths? paths = null)
    {
        Assert.False(string.IsNullOrWhiteSpace(DiskPolicy.WhyNot(disk, paths ?? None)));
        Assert.False(string.IsNullOrWhiteSpace(DiskPolicy.WhyNot(disk, paths ?? None, allowVirtual: true)));
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(12, true)]
    [InlineData(13, true)]
    [InlineData(11, false)]
    [InlineData(17, false)]
    [InlineData(15, false)]
    [InlineData(14, false)]
    [InlineData(16, false)]
    [InlineData(8, false)]
    [InlineData(0, false)]
    [InlineData(null, false)]
    public void Only_usb_and_sd_are_eligible(int? bus, bool ok) =>
        Assert.Equal(ok, DiskPolicy.WhyNot(Usb() with { BusType = bus }, None) is null);

    [Fact]
    public void System_or_boot_is_refused_even_on_usb()
    {
        Refused(Usb() with { IsSystem = true });
        Refused(Usb() with { IsSystem = null });
        Refused(Usb() with { IsBoot = true });
        Refused(Usb() with { IsBoot = null });
    }

    [Fact]
    public void Read_only_or_unknown_is_refused()
    {
        Refused(Usb() with { IsReadOnly = true });
        Refused(Usb() with { IsReadOnly = null });
    }

    [Fact]
    public void Empty_card_reader_is_refused()
    {
        Refused(Usb() with { SizeBytes = 0, Volumes = [] });
        Refused(Usb() with { SizeBytes = -1 });
        Assert.Contains("cartão", DiskPolicy.WhyNot(Usb() with { SizeBytes = 0, VolumesComplete = false }, None));
    }

    [Fact]
    public void Two_tb_is_the_limit()
    {
        Assert.Null(DiskPolicy.WhyNot(Usb() with { SizeBytes = TwoTb }, None));
        Refused(Usb() with { SizeBytes = TwoTb + 1 });
        Assert.Contains("2 TB", DiskPolicy.WhyNot(Usb() with { SizeBytes = TwoTb + 1 }, None));
    }

    [Theory]
    [InlineData(@"G:\")]
    [InlineData(@"g:\")]
    [InlineData("G:")]
    [InlineData(@"g:\PS2 Kit\")]
    [InlineData("g:/PS2 Kit")]
    [InlineData(@"\\?\G:\PS2 Kit")]
    [InlineData(@"\\?\volume{11111111-0000-0000-0000-000000000000}\PS2 Kit")]
    public void Drive_that_holds_ps2kit_is_refused(string protectedRoot)
    {
        var paths = new ProtectedPaths([@"C:\", protectedRoot]);
        Refused(Usb(), paths);
        Assert.Contains("copie a pasta do PS2 Kit para o PC", DiskPolicy.WhyNot(Usb(), paths), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"G:\")]
    [InlineData("g:")]
    [InlineData(@"\\?\volume{11111111-0000-0000-0000-000000000000}\")]
    public void Drive_that_holds_the_users_games_or_a_backup_is_refused_with_its_own_words(string userRoot)
    {
        var paths = new ProtectedPaths([@"C:\"]) { UserRoots = [userRoot] };
        Refused(Usb(), paths);
        Assert.Equal(
            "Este disco guarda a sua pasta de jogos (ou um backup de pendrive que ainda não voltou). " +
            "Se quer mesmo formatá-lo, troque a pasta nas Configurações antes.",
            DiskPolicy.WhyNot(Usb(), paths));
    }

    [Fact]
    public void User_folders_never_free_a_disk_and_never_refuse_another_one()
    {
        // Another drive's folder, or a root that makes no sense: this disk is judged as before.
        Assert.Null(DiskPolicy.WhyNot(Usb(), new ProtectedPaths([@"C:\"]) { UserRoots = [@"E:\", "sem sentido", ""] }));
        // The program's own words win when both lists name the disk.
        var both = new ProtectedPaths([@"C:\", @"G:\"]) { UserRoots = [@"G:\"] };
        Assert.Contains("guarda o próprio PS2 Kit", DiskPolicy.WhyNot(Usb(), both));
        // Every other refusal still comes first.
        Assert.Contains("nunca formata discos internos", DiskPolicy.WhyNot(Usb() with { BusType = 11 }, new ProtectedPaths([]) { UserRoots = [@"G:\"] }));
        // A volume of the disk without a letter counts too.
        Refused(Usb() with { Volumes = [Volume(@"H:\"), Volume(null, VolumeG)] }, new ProtectedPaths([@"C:\"]) { UserRoots = [VolumeG] });
    }

    [Fact]
    public void Any_volume_of_the_disk_counts_even_without_a_letter()
    {
        Refused(Usb() with { Volumes = [Volume(@"H:\"), Volume(@"g:\")] }, new([@"G:\"]));
        Refused(Usb() with { Volumes = [Volume(null, VolumeG)] }, new([VolumeG]));
        Assert.Null(DiskPolicy.WhyNot(Usb(), new([@"C:\", @"D:\"])));
    }

    [Fact]
    public void Volume_mounted_in_a_folder_is_refused()
    {
        Refused(Usb() with { Volumes = [Volume(@"D:\Pontos\usb\")] }, new([@"C:\"]));
        var disk = Usb() with { Volumes = [Volume(@"G:\", @"G:\", @"D:\Pontos\usb\", VolumeG)] };
        Refused(disk, new([@"C:\"]));
        Assert.Contains(@"D:\Pontos\usb\", DiskPolicy.WhyNot(disk, None));
    }

    [Fact]
    public void Volumes_that_were_not_fully_read_are_refused()
    {
        Refused(Usb() with { VolumesComplete = false });
        Refused(Usb() with { Volumes = [Volume("sem sentido")] });
        Refused(Usb() with { Volumes = null! });
        // Built without the flag: the default is the safe value.
        Refused(new DiskInfo(4, "X", "S", "U", 7, 1_000_000, false, false, false, 512, []));
    }

    [Fact]
    public void Doubt_about_the_protected_places_refuses_every_disk()
    {
        Refused(Usb(), new([@"C:\"]) { Unresolved = @"Z:\PS2 Kit" });
        Refused(Usb(), new([" "]));
        Refused(Usb(), new(["pasta relativa"]));
    }

    [Fact]
    public void Blank_disk_without_partitions_is_eligible() =>
        Assert.Null(DiskPolicy.WhyNot(Usb() with { Volumes = [] }, None));

    [Fact]
    public void Virtual_disk_needs_the_internal_flag()
    {
        var vhd = Usb() with { BusType = 15 };
        Assert.NotNull(DiskPolicy.WhyNot(vhd, None));
        Assert.Null(DiskPolicy.WhyNot(vhd, None, allowVirtual: true));
        Refused(vhd with { IsSystem = true });
        Refused(vhd with { IsBoot = null });
        Refused(vhd with { SizeBytes = TwoTb + 1 });
        Refused(vhd, new([@"G:\"]));
        // The flag opens type 15 only, never an internal disk.
        Refused(Usb() with { BusType = 11 });
        Refused(Usb() with { BusType = 17 });
        Refused(Usb() with { BusType = null });
    }

    [Fact]
    public void Disk_without_serial_and_unique_id_is_refused()
    {
        Refused(Usb() with { Serial = null, UniqueId = null });
        Refused(Usb() with { Serial = " ", UniqueId = "" });
        Assert.Null(DiskPolicy.WhyNot(Usb() with { Serial = null }, None));
        Assert.Null(DiskPolicy.WhyNot(Usb() with { UniqueId = null }, None));
    }

    [Fact]
    public void Identity_carries_number_serial_unique_id_and_size() =>
        Assert.Equal(new DiskIdentity(4, "SERIE-1", "ID-1", 8_002_732_032, "MBR:1234ABCD"), (Usb() with { LayoutId = "MBR:1234ABCD" }).Identity);

    [Fact]
    public void Same_stick_model_in_the_same_port_is_told_apart_by_the_layout()
    {
        var first = Usb() with { Serial = null, LayoutId = "MBR:00000001" };
        Assert.Equal(first.Identity, (first with { }).Identity);
        Assert.NotEqual(first.Identity, (first with { LayoutId = "MBR:00000002" }).Identity);
        Assert.NotEqual(first.Identity, (first with { LayoutId = null }).Identity);
    }

    [Theory]
    [InlineData(512, true)]
    [InlineData(4096, true)]
    [InlineData(0, false)]
    [InlineData(1024, false)]
    [InlineData(-512, false)]
    public void Only_known_sector_sizes_are_eligible(int sector, bool ok) =>
        Assert.Equal(ok, DiskPolicy.WhyNot(Usb() with { LogicalSectorSize = sector }, None) is null);

    [Fact]
    public void Unread_text_suggests_disconnecting_other_external_drives() =>
        Assert.Contains("outros HDs externos", DiskPolicy.WhyNot(Usb() with { VolumesComplete = false }, None));
}
