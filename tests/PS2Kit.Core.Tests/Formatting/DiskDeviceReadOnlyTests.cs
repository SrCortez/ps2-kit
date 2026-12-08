using System.Runtime.Versioning;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>Runs only with <c>PS2KIT_TESTE_DISCOS_LEITURA=1</c>: an ordinary <c>dotnet test</c> opens no disk of this PC.</summary>
internal sealed class DiskReadFactAttribute : FactAttribute
{
    public DiskReadFactAttribute()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("PS2KIT_TESTE_DISCOS_LEITURA") != "1")
            Skip = "Só roda a pedido, com PS2KIT_TESTE_DISCOS_LEITURA=1: consulta os discos deste PC, sem gravar.";
    }
}

/// <summary>
/// Compares the two sources of disk facts on the disks of this PC. Handles are opened without read or write rights, so
/// nothing here can change a disk.
/// </summary>
[SupportedOSPlatform("windows")]
public class DiskDeviceReadOnlyTests
{
    [DiskReadFact]
    public void Handle_and_catalog_agree_on_every_disk()
    {
        var disks = new WmiDiskCatalog().List();
        Assert.NotEmpty(disks);
        foreach (var d in disks)
        {
            using var handle = DiskDevice.OpenDisk(d.Number, DiskDevice.Access.Query);
            var (bus, serial) = DiskDevice.ReadDescriptor(handle);
            Assert.Equal(d.BusType, bus);
            Assert.Equal(d.Serial, serial);
            // The length needs read rights, so the catalog value stands in for it here.
            var facts = new DiskFacts(7, serial, d.SizeBytes, DiskDevice.ReadTable(handle));
            if (d.SizeBytes > 0) Assert.Null(DiskNative.WhyDifferent(d with { BusType = 7 }, facts, d.LayoutId, false));
        }
    }

    [DiskReadFact]
    public void Every_volume_of_the_catalog_is_found_on_its_disk()
    {
        foreach (var d in new WmiDiskCatalog().List())
        {
            var found = DiskDevice.VolumesOnDisk(d.Number);
            Assert.All(d.Volumes.Where(v => v.AccessPaths.Count > 0), v => Assert.Contains(v.AccessPaths, found.ContainsKey));
            Assert.All(found.Values, extents => Assert.All(extents, e => Assert.Equal(d.Number, e.Disk)));
        }
    }

    [DiskReadFact]
    public void Windows_disk_is_known_and_is_the_system_one()
    {
        var number = Assert.Single(DiskDevice.WindowsDisks());
        Assert.Contains(new WmiDiskCatalog().List(), d => d.Number == number && d.IsBoot is true);
    }
}
