using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.Core.Disks;
using static PS2Kit.App.Tests.Fakes.FakeFormat;

namespace PS2Kit.App.Tests;

/// <summary>Which drives the "Unidade" screen offers. Both sources are fake: no drive of this PC is read.</summary>
public sealed class DriveServiceTests
{
    private static LocalDrive Drive(string root, DriveType type, bool ready = true) =>
        new(root, type, () => ready ? new DriveChoice(root, "X", "exFAT", Gib, 2 * Gib, false) : null);

    private static string[] Listed(IDiskCatalog catalog, params LocalDrive[] drives) =>
        new DriveService(catalog, () => drives).GetDrives().Select(d => d.Root).ToArray();

    [Fact]
    public void Usb_hard_drive_is_listed_and_internal_disks_are_not()
    {
        var catalog = new FakeDiskCatalog(
            Internal(),
            Disk(1, "SATA", bus: 11, volumes: Volume(@"D:\")),
            Disk(2, "HD externo", bus: 7, volumes: [Volume(@"E:\"), Volume(@"F:\")]),
            Disk(4, "Pendrive", volumes: Volume(@"G:\")));

        Assert.Equal([@"E:\", @"F:\", @"G:\"], Listed(catalog, Drive(@"C:\", DriveType.Fixed), Drive(@"D:\", DriveType.Fixed),
            Drive(@"E:\", DriveType.Fixed), Drive(@"F:\", DriveType.Fixed), Drive(@"G:\", DriveType.Removable), Drive(@"H:\", DriveType.CDRom),
            Drive(@"S:\", DriveType.Fixed), Drive(@"N:\", DriveType.Network)));
    }

    [Fact]
    public void Usb_hard_drive_is_named_as_one()
    {
        var drives = new DriveService(new FakeDiskCatalog(Disk(volumes: Volume(@"E:\"))),
            () => [Drive(@"E:\", DriveType.Fixed), Drive(@"G:\", DriveType.Removable)]).GetDrives();
        Assert.Contains("HD externo", drives[0].Details);
        Assert.DoesNotContain("HD externo", drives[1].Details);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(17)]
    public void Sata_and_nvme_are_never_listed_even_if_windows_calls_them_removable(int bus) =>
        Assert.Empty(Listed(new FakeDiskCatalog(Disk(bus: bus, volumes: Volume(@"G:\"))), Drive(@"G:\", DriveType.Removable)));

    [Theory]
    [InlineData(true, false)]
    [InlineData(null, false)]
    [InlineData(false, true)]
    [InlineData(false, null)]
    public void Usb_disk_windows_starts_from_is_not_listed(bool? system, bool? boot) =>
        Assert.Empty(Listed(new FakeDiskCatalog(Disk(volumes: Volume(@"E:\")) with { IsSystem = system, IsBoot = boot }), Drive(@"E:\", DriveType.Fixed)));

    [Fact]
    public void Letter_claimed_by_an_internal_disk_too_is_not_listed() =>
        Assert.Empty(Listed(new FakeDiskCatalog(Disk(4, volumes: Volume(@"E:\")), Disk(1, bus: 11, volumes: Volume(@"e:\"))), Drive(@"E:\", DriveType.Fixed)));

    [Fact]
    public void Without_wmi_only_removable_drives_are_listed()
    {
        var broken = new FakeDiskCatalog { OnList = () => throw new IOException("wmi") };
        Assert.Equal([@"G:\"], Listed(broken, Drive(@"C:\", DriveType.Fixed), Drive(@"E:\", DriveType.Fixed), Drive(@"G:\", DriveType.Removable)));
    }

    [Fact]
    public async Task Wmi_that_hangs_does_not_hide_the_sticks_nor_pile_up_readings()
    {
        using var gate = new ManualResetEventSlim();
        var readings = 0;
        var hung = new FakeDiskCatalog(Disk(volumes: Volume(@"E:\")))
        {
            OnList = () => { Interlocked.Increment(ref readings); gate.Wait(); return [Disk(volumes: Volume(@"E:\"))]; },
        };
        var service = new DriveService(hung, () => [Drive(@"E:\", DriveType.Fixed), Drive(@"G:\", DriveType.Removable)], TimeSpan.FromMilliseconds(100));
        string[] List() => [.. service.GetDrives().Select(d => d.Root)];
        try
        {
            for (var i = 0; i < 4; i++) Assert.Equal([@"G:\"], await Task.Run(List).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(1, readings); // the others waited for the hung one instead of starting more
        }
        finally { gate.Set(); }

        // Windows answered again: so does the list.
        string[] now = [];
        for (var i = 0; i < 50 && now.Length < 2; i++) now = List();
        Assert.Equal([@"E:\", @"G:\"], now);
    }

    [Fact]
    public void Drive_that_is_not_ready_or_fails_is_left_out()
    {
        var pulledOut = new LocalDrive(@"H:\", DriveType.Removable, () => throw new IOException());
        Assert.Empty(Listed(new FakeDiskCatalog(), Drive(@"G:\", DriveType.Removable, ready: false), pulledOut));
    }
}
