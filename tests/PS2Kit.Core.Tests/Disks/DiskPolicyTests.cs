using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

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

    // ---- Goal "HD interno do PS2" (stage 11): a larger size limit, never another bus

    private const long TiB = 1_099_511_627_776;
    private static readonly FormatProfile Hdd = FormatProfile.Of(ProfileId.Ps2HddExFat);

    private const string NotUsbForHdd =
        "Este disco não está ligado por USB, então o PS2 Kit não formata. Tire o HD do PC e ligue por um adaptador USB. " +
        "Se ele já está num adaptador, tente outro adaptador: este faz o HD parecer um disco interno.";

    [Theory]
    [InlineData(null)]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
    [InlineData(14)] [InlineData(15)] [InlineData(16)] [InlineData(17)] [InlineData(18)] [InlineData(19)]
    [InlineData(-1)] [InlineData(int.MaxValue)]
    public void Every_bus_that_is_not_usb_sd_or_mmc_is_refused_for_the_hdd_goal(int? bus)
    {
        foreach (var size in (long[])[500_107_862_016, 3 * TiB])
        {
            var disk = Usb() with { BusType = bus, SizeBytes = size };
            Assert.Equal(NotUsbForHdd, DiskPolicy.WhyNot(disk, None, Hdd));
            // Also with the flag of the tests, for every bus but the file-backed virtual disk (15).
            if (bus != 15) Assert.Equal(NotUsbForHdd, DiskPolicy.WhyNot(disk, None, Hdd, allowVirtual: true));
            // And every other goal says what it always said.
            foreach (var other in FormatProfile.All.Where(p => p.Id != ProfileId.Ps2HddExFat))
                Assert.Contains("nunca formata discos internos", DiskPolicy.WhyNot(disk, None, other));
        }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(12)]
    [InlineData(13)]
    public void Usb_sd_and_mmc_are_the_only_buses_for_the_hdd_goal(int bus) =>
        Assert.Null(DiskPolicy.WhyNot(Usb() with { BusType = bus, SizeBytes = 3 * TiB }, None, Hdd));

    [Fact]
    public void Virtual_disk_is_refused_for_the_hdd_goal_without_the_internal_flag()
    {
        var vhd = Usb() with { BusType = 15, SizeBytes = 3 * TiB };
        Assert.Equal(NotUsbForHdd, DiskPolicy.WhyNot(vhd, None, Hdd));
        Assert.Null(DiskPolicy.WhyNot(vhd, None, Hdd, allowVirtual: true));
    }

    [Fact]
    public void Usb_of_3_tib_is_accepted_only_for_the_hdd_goal()
    {
        var big = Usb() with { SizeBytes = 3 * TiB };
        Assert.Null(DiskPolicy.WhyNot(big, None, Hdd));
        foreach (var other in FormatProfile.All.Where(p => p.Id != ProfileId.Ps2HddExFat))
            Assert.Equal(DiskPolicy.Over2Tb, DiskPolicy.WhyNot(big, None, other));
        Assert.Equal(DiskPolicy.Over2Tb, DiskPolicy.WhyNot(big, None));
        Assert.Equal(DiskPolicy.Over2Tb, DiskPolicy.WhyNot(big, None, allowVirtual: true));
    }

    [Fact]
    public void Without_a_goal_the_limit_is_still_2_tb()
    {
        Assert.Null(DiskPolicy.WhyNot(Usb() with { SizeBytes = TwoTb }, None));
        Assert.Equal(DiskPolicy.Over2Tb, DiskPolicy.WhyNot(Usb() with { SizeBytes = TwoTb + 1 }, None));
        Assert.Equal(DiskPolicy.MaxSizeBytes, TwoTb);
    }

    [Fact]
    public void Usb_over_16_tib_is_refused_for_the_hdd_goal()
    {
        Assert.Null(DiskPolicy.WhyNot(Usb() with { SizeBytes = 16 * TiB }, None, Hdd));
        Assert.Equal(
            "Este disco tem mais de 16 TB, e o PS2 Kit não prepara discos desse tamanho. Use um disco menor.",
            DiskPolicy.WhyNot(Usb() with { SizeBytes = 16 * TiB + 1 }, None, Hdd));
    }

    [Fact]
    public void System_boot_readonly_and_user_folders_are_refused_for_the_hdd_goal_too()
    {
        var big = Usb() with { SizeBytes = 3 * TiB };
        foreach (var disk in (DiskInfo[])[
                     big with { IsSystem = true }, big with { IsSystem = null }, big with { IsBoot = true }, big with { IsBoot = null },
                     big with { IsReadOnly = true }, big with { IsReadOnly = null }, big with { SizeBytes = 0 },
                     big with { Serial = null, UniqueId = null }, big with { LogicalSectorSize = 0 }, big with { PartitionsUnread = true },
                     big with { VolumesComplete = false }])
        {
            Assert.False(string.IsNullOrWhiteSpace(DiskPolicy.WhyNot(disk, None, Hdd)));
            Assert.Equal(DiskPolicy.WhyNot(disk with { SizeBytes = disk.SizeBytes == 0 ? 0 : TwoTb }, None),
                DiskPolicy.WhyNot(disk with { SizeBytes = disk.SizeBytes == 0 ? 0 : TwoTb }, None, Hdd));
        }
        Assert.Contains("PS2 Kit", DiskPolicy.WhyNot(big, new ProtectedPaths([@"C:\", @"G:\"]), Hdd));
        Assert.Equal(DiskPolicy.UserData, DiskPolicy.WhyNot(big, new ProtectedPaths([@"C:\"]) { UserRoots = [@"G:\"] }, Hdd));
        Assert.Contains("Por segurança", DiskPolicy.WhyNot(big, new ProtectedPaths([@"C:\"]) { Unresolved = "X" }, Hdd));
    }

    [Fact]
    public void Over_2_tb_text_says_what_to_do_and_names_no_hidden_goal()
    {
        Assert.Equal(
            "Este disco tem mais de 2 TB, e o formato usado pelo PS2 em pendrive e HD externo só vai até 2 TB. Use um disco de até 2 TB.",
            DiskPolicy.Over2Tb);
        // The goal "HD interno do PS2" may be hidden: the screen adds the sentence that points to it only when it is shown.
        Assert.DoesNotContain("HD interno", DiskPolicy.Over2Tb);
    }

    [Fact]
    public void Old_goals_give_the_same_answers_as_the_rule_without_a_goal()
    {
        var disks = new List<DiskInfo>
        {
            Usb(), Usb() with { BusType = 11 }, Usb() with { BusType = 15 }, Usb() with { SizeBytes = TwoTb }, Usb() with { SizeBytes = TwoTb + 1 },
            Usb() with { IsReadOnly = true }, Usb() with { LogicalSectorSize = 4096 }, Usb() with { PartitionsUnread = true },
        };
        foreach (var disk in disks)
            foreach (var other in FormatProfile.All.Where(p => p.Id != ProfileId.Ps2HddExFat))
            {
                Assert.Equal(DiskPolicy.WhyNot(disk, None), DiskPolicy.WhyNot(disk, None, other));
                Assert.Equal(DiskPolicy.WhyNot(disk, None, allowVirtual: true), DiskPolicy.WhyNot(disk, None, other, allowVirtual: true));
            }
    }
}

