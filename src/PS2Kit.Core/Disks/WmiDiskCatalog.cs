using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Row = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace PS2Kit.Core.Disks;

/// <summary>Reads disks, partitions and volumes from the Windows storage management classes. It never writes.</summary>
[SupportedOSPlatform("windows")]
public sealed class WmiDiskCatalog : IDiskCatalog
{
    private const string Scope = @"root\Microsoft\Windows\Storage";

    // Partitions whose volume lives across disks (dynamic disks, storage pools): what they hold cannot be told from here.
    private const int MbrDynamic = 0x42;
    private static readonly HashSet<string> GptSpanning = new(StringComparer.OrdinalIgnoreCase)
    {
        "{5808c8aa-7e8f-42e0-85d2-e1e90434cfb3}", // LDM metadata
        "{af9b60a0-1431-4f62-bc68-3311714a69ad}", // LDM data
        "{e75caf8f-f680-4cee-afa3-b001e56efc2d}", // Storage Spaces
    };

    // The only types that may have no path at all. Anything else without a path (EFI, recovery, hidden, unknown) was not read.
    private static readonly HashSet<long> MbrWithoutVolume =
    [
        0x05, 0x0F, 0x85, // extended containers
        0x82, 0x83, 0x8E, 0xFD, // Linux swap, data, LVM, RAID
    ];
    private static readonly HashSet<string> GptWithoutVolume = new(StringComparer.OrdinalIgnoreCase)
    {
        "{e3c9e316-0b5c-4db8-817d-f92df00215ae}", // Microsoft reserved (MSR)
        "{0fc63daf-8483-4772-8e79-3d69d8477de4}", // Linux data
        "{0657fd6d-a4ab-43c4-84e5-0933c84b4f4f}", // Linux swap
        "{e6d6d379-f507-44c2-a23c-238f2a3df928}", // Linux LVM
        "{a19d880f-05fc-4d3b-a006-743f0f84911e}", // Linux RAID
        "{4f68bce3-e8cd-4db1-96e7-fbcaf984b709}", // Linux root (x86-64)
        "{933ac7e1-2eb4-4f13-b844-0e14e2aef915}", // Linux home
    };

    private const int CdRom = 5; // MSFT_Volume.DriveType

    public IReadOnlyList<DiskInfo> List()
    {
        List<Row> disks;
        try
        {
            disks = WmiReader.Query(Scope, "SELECT * FROM MSFT_Disk");
        }
        catch (Exception e) when (IsReadFailure(e))
        {
            throw new IOException("O Windows não conseguiu listar os discos. Reinicie o computador e tente de novo.", e);
        }

        List<Row>? volumes;
        try
        {
            volumes = WmiReader.Query(Scope, "SELECT * FROM MSFT_Volume");
        }
        catch (Exception e) when (IsReadFailure(e))
        {
            volumes = null;
        }
        return Assemble(disks, ReadPartitions, volumes);
    }

    private static List<Row>? ReadPartitions(int diskNumber)
    {
        try
        {
            return WmiReader.Query(Scope, string.Create(CultureInfo.InvariantCulture, $"SELECT * FROM MSFT_Partition WHERE DiskNumber = {diskNumber}"));
        }
        catch (Exception e) when (IsReadFailure(e))
        {
            return null;
        }
    }

    private static bool IsReadFailure(Exception e) => e is ManagementException or COMException or UnauthorizedAccessException;

    /// <param name="partitionsOf">Partitions of a disk number; null when they could not be read (see <see cref="DiskInfo.PartitionsUnread"/>).</param>
    /// <param name="volumes">Every volume of the PC; null when they could not be read (no disk is complete).</param>
    internal static List<DiskInfo> Assemble(IReadOnlyList<Row> disks, Func<int, IReadOnlyList<Row>?> partitionsOf, IReadOnlyList<Row>? volumes)
    {
        var result = new List<DiskInfo>();
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var disk in disks)
        {
            if (Number(disk, "Number") is not { } number || number is < 0 or > int.MaxValue) continue;
            if (partitionsOf((int)number) is not { } partitions)
            {
                // Listed for the user to see why it is refused. A partition not read could be the one Windows starts from.
                if (TryBuild(disk, [], []) is { } unread)
                    result.Add(unread with
                    {
                        PartitionsUnread = true,
                        VolumesComplete = false,
                        IsSystem = unread.IsSystem is true ? true : null,
                        IsBoot = unread.IsBoot is true ? true : null,
                    });
                continue;
            }
            if (TryBuild(disk, partitions, volumes ?? []) is not { } info) continue;
            result.Add(volumes is null ? info with { VolumesComplete = false } : info);
            owned.UnionWith(partitions.SelectMany(AccessPathsOf));
        }

        // A volume no partition claims may sit on a disk without a partition table, on a partition that came without
        // paths, or on a disk that was left out or not fully read. There is no way to tell which here, so those disks stop being a sure thing.
        var stray = volumes?.Any(v => Number(v, "DriveType") != CdRom && Number(v, "Size") != 0 && !(Text(v, "Path") is { } path && owned.Contains(path))) ?? true;
        return result
            .Select(d => stray && (d.Volumes.Count == 0 || d.Volumes.Any(v => v.AccessPaths.Count == 0)) ? d with { VolumesComplete = false } : d)
            .OrderBy(d => d.Number)
            .ToList();
    }

    /// <summary>Null when something essential is missing: a disk is never described with made-up values.</summary>
    internal static DiskInfo? TryBuild(Row disk, IReadOnlyList<Row> partitions, IReadOnlyList<Row> volumes)
    {
        if (Number(disk, "Number") is not { } number || number is < 0 or > int.MaxValue) return null;
        if (Number(disk, "Size") is not { } size) return null;
        if (Number(disk, "LogicalSectorSize") is not { } sector || sector is < 0 or > int.MaxValue) return null;

        if (!TryReadLayoutId(disk, out var layoutId)) return null;

        // Numbers are reused: a stick swapped between the two queries would mix two disks.
        var diskPath = Text(disk, "Path");
        if (partitions.Any(p => diskPath is null || !diskPath.Equals(Text(p, "DiskId"), StringComparison.OrdinalIgnoreCase))) return null;

        var complete = Flag(disk, "IsOffline") is false
            && Number(disk, "NumberOfPartitions") is { } expected && partitions.Count == expected;

        var found = new List<VolumeInfo>();
        foreach (var partition in partitions)
        {
            var (volume, known) = BuildVolume(partition, volumes);
            complete &= known;
            found.Add(volume);
        }

        return new DiskInfo(
            (int)number,
            Text(disk, "Model") ?? Text(disk, "FriendlyName") ?? "",
            Text(disk, "SerialNumber"),
            Text(disk, "UniqueId"),
            Number(disk, "BusType") is { } bus and >= 0 and <= int.MaxValue ? (int)bus : null,
            size,
            AnyTrue(disk, partitions, "IsSystem"),
            AnyTrue(disk, partitions, "IsBoot"),
            Flag(disk, "IsReadOnly"),
            (int)sector,
            found)
        {
            VolumesComplete = complete,
            LayoutId = layoutId,
        };
    }

    private static (VolumeInfo Volume, bool Known) BuildVolume(Row partition, IReadOnlyList<Row> volumes)
    {
        var paths = AccessPathsOf(partition).ToList();
        if (partition.GetValueOrDefault("DriveLetter") is char letter && char.IsAsciiLetter(letter))
        {
            var drive = $@"{letter}:\";
            if (!paths.Contains(drive, StringComparer.OrdinalIgnoreCase)) paths.Insert(0, drive);
        }

        // Letter first, then mounted folder; the \\?\Volume{...}\ name alone is not something to show.
        var root = paths.FirstOrDefault(p => p.Length <= 3) ?? paths.FirstOrDefault(p => !p.StartsWith(@"\\?\", StringComparison.Ordinal));

        if (paths.Count == 0)
            return (new VolumeInfo(null, "", "", Number(partition, "Size") ?? 0, 0), MayHaveNoVolume(partition));

        var match = volumes.FirstOrDefault(v => Text(v, "Path") is { } path && paths.Contains(path, StringComparer.OrdinalIgnoreCase));
        var size = match is null ? null : Number(match, "Size");
        var free = match is null ? null : Number(match, "SizeRemaining");
        var info = new VolumeInfo(
            root,
            match is null ? "" : Text(match, "FileSystemLabel") ?? "",
            match is null ? "" : Text(match, "FileSystem") ?? "",
            size ?? 0,
            free ?? 0)
        {
            AccessPaths = paths,
        };
        return (info, size is not null && free is not null && !IsSpanning(partition));
    }

    private static IEnumerable<string> AccessPathsOf(Row partition) =>
        (partition.GetValueOrDefault("AccessPaths") as string[] ?? []).Where(p => !string.IsNullOrWhiteSpace(p));

    private static bool IsSpanning(Row partition) =>
        Number(partition, "MbrType") == MbrDynamic || (Text(partition, "GptType") is { } gpt && GptSpanning.Contains(gpt));

    /// <summary>True only for the types listed above; an unknown type is a doubt, so false.</summary>
    private static bool MayHaveNoVolume(Row partition) =>
        Text(partition, "GptType") is { } gpt
            ? GptWithoutVolume.Contains(gpt)
            : Number(partition, "MbrType") is { } mbr && MbrWithoutVolume.Contains(mbr);

    /// <summary>Reads the id in the partition table; false when there is a table but its id cannot be read.</summary>
    private static bool TryReadLayoutId(Row disk, out string? layoutId)
    {
        layoutId = null;
        switch (Number(disk, "PartitionStyle"))
        {
            case 0: // RAW
                return true;
            case 1 when Number(disk, "Signature") is { } signature:
                layoutId = string.Create(CultureInfo.InvariantCulture, $"MBR:{signature:X8}");
                return true;
            case 2 when Text(disk, "Guid") is { } guid:
                layoutId = "GPT:" + guid.ToUpperInvariant();
                return true;
            default:
                return false;
        }
    }

    /// <summary>True when the disk or any partition says so; null when any of them did not answer.</summary>
    private static bool? AnyTrue(Row disk, IReadOnlyList<Row> partitions, string name)
    {
        var answers = partitions.Select(p => Flag(p, name)).Prepend(Flag(disk, name)).ToList();
        return answers.Contains(true) ? true : answers.Contains(null) ? null : false;
    }

    private static bool? Flag(Row row, string name) => row.GetValueOrDefault(name) as bool?;

    private static string? Text(Row row, string name) => DiskInfo.Clean(row.GetValueOrDefault(name) as string);

    private static long? Number(Row row, string name) => row.GetValueOrDefault(name) switch
    {
        byte n => n,
        ushort n => n,
        short n => n,
        uint n => n,
        int n => n,
        long n => n,
        ulong n when n <= long.MaxValue => (long)n,
        _ => null,
    };
}
