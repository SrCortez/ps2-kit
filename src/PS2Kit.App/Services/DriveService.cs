using PS2Kit.Core.Copy;
using PS2Kit.Core.Disks;

namespace PS2Kit.App.Services;

/// <summary>A drive letter of this PC. <paramref name="Read"/> returns null when it is not ready.</summary>
public sealed record LocalDrive(string Root, DriveType Type, Func<DriveChoice?> Read);

/// <summary>
/// Removable drives, as always, plus the volumes of USB hard drives, which Windows calls "fixed" like the internal ones:
/// only the disk catalog can tell them apart.
/// </summary>
/// <param name="patience">How long the disk catalog may take. After that the list comes out as if it had failed.</param>
public sealed class DriveService(IDiskCatalog catalog, Func<IReadOnlyList<LocalDrive>> drives, TimeSpan? patience = null) : IDriveService
{
    // MSFT_Disk.BusType
    private const int Usb = 7;
    private static readonly int?[] Internal = [3, 11, 17]; // ATA, SATA, NVMe

    private readonly OneReadingCatalog _catalog = new(catalog, patience ?? TimeSpan.FromSeconds(10)); // a hard drive may have to spin up first

    public DriveService(IDiskCatalog catalog) : this(catalog, ReadLocalDrives) { }

    public IReadOnlyList<DriveChoice> GetDrives()
    {
        var disks = ReadDisks();
        var list = new List<DriveChoice>();
        foreach (var d in drives())
        {
            // The same letter on two disks is a contradiction: every one of them has to allow it.
            var owners = disks.Where(disk => disk.Volumes.Any(v => Holds(v, d.Root))).ToList();
            var offered = d.Type switch
            {
                DriveType.Removable => !owners.Any(o => Internal.Contains(o.BusType)),
                DriveType.Fixed => owners.Count > 0 && owners.All(o => o is { BusType: Usb, IsSystem: false, IsBoot: false }),
                _ => false,
            };
            if (!offered) continue;
            try
            {
                if (d.Read() is { } choice) list.Add(choice with { IsExternalDisk = d.Type == DriveType.Fixed });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Pulled out while listing, or locked: simply not offered.
            }
        }
        return list;
    }

    /// <summary>Empty when Windows cannot tell, or does not answer in time: then only the removable drives are listed.</summary>
    private IReadOnlyList<DiskInfo> ReadDisks()
    {
        try
        {
            return _catalog.List();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static bool Holds(VolumeInfo volume, string root) =>
        volume.AccessPaths.Prepend(volume.Root).Any(p => string.Equals(p, root, StringComparison.OrdinalIgnoreCase));

    private static List<LocalDrive> ReadLocalDrives() =>
        DriveInfo.GetDrives().Select(d => new LocalDrive(d.RootDirectory.FullName, d.DriveType, () => d.IsReady
            ? new DriveChoice(d.RootDirectory.FullName, d.VolumeLabel, d.DriveFormat, d.AvailableFreeSpace, d.TotalSize, false)
            : null)).ToList();

    public DriveTarget GetTarget(string root) => DriveTarget.FromRoot(root);

    public bool HasUlCfg(string root)
    {
        try { return File.Exists(Path.Combine(root, "ul.cfg")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}
