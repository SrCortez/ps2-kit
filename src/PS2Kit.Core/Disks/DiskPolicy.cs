using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Disks;

/// <summary>Decides which disks may ever be formatted. Anything unknown is a refusal.</summary>
public static class DiskPolicy
{
    public const long MaxSizeBytes = 2_199_023_255_552;
    /// <summary>16 TiB: the largest disk of the goal "HD interno do PS2", the only one that may use GPT.</summary>
    public const long MaxGptSizeBytes = 17_592_186_044_416;

    // MSFT_Disk.BusType
    private const int Usb = 7;
    private const int Sd = 12;
    private const int Mmc = 13;
    private const int FileBackedVirtual = 15;

    /// <summary>A disk above 2 TB for every goal but the internal PS2 hard disk. Names no goal: that one may be hidden.</summary>
    public static string Over2Tb => Texts.DiskPolicy_Over2Tb;

    /// <summary>A disk above the limit of the internal PS2 hard disk.</summary>
    public static string Over16Tb => Texts.DiskPolicy_Over16Tb;

    /// <summary>Why the disk cannot be formatted, in words for the user; null when it can. Without a goal the limit is 2 TB.</summary>
    public static string? WhyNot(DiskInfo d, ProtectedPaths p) => WhyNot(d, p, null, allowVirtual: false);

    /// <summary>
    /// As above, with the size limit of the goal (<see cref="FormatProfile.MaxDiskBytes"/>). The goal changes only the size
    /// limit and the words of two refusals: the buses that may be formatted are always USB, SD and MMC.
    /// </summary>
    public static string? WhyNot(DiskInfo d, ProtectedPaths p, FormatProfile profile) =>
        WhyNot(d, p, profile ?? throw new ArgumentNullException(nameof(profile)), allowVirtual: false);

    /// <summary><paramref name="allowVirtual"/> exists only for tests that format a VHD they created.</summary>
    internal static string? WhyNot(DiskInfo d, ProtectedPaths p, bool allowVirtual) => WhyNot(d, p, null, allowVirtual);

    /// <summary><paramref name="allowVirtual"/> exists only for tests that format a VHD they created.</summary>
    internal static string? WhyNot(DiskInfo d, ProtectedPaths p, FormatProfile? profile, bool allowVirtual)
    {
        var hdd = profile is { AllowsGpt: true };
        var maxBytes = profile?.MaxDiskBytes ?? MaxSizeBytes;
        if (p.Unresolved is not null)
            return TextFormat.With(Texts.DiskPolicy_WhyNot, p.Unresolved);

        // The same buses for every goal; only the words change for the internal PS2 hard disk.
        if (d.BusType is not (Usb or Sd or Mmc) && !(allowVirtual && d.BusType is FileBackedVirtual))
            return hdd
                ? Texts.DiskPolicy_WhyNot2
                : Texts.DiskPolicy_WhyNot3;

        // Before the next rule, which would blame Windows for what is only a failed reading.
        if (d.PartitionsUnread)
            return Texts.DiskPolicy_WhyNot4;

        if (d.IsSystem is not false || d.IsBoot is not false)
            return Texts.DiskPolicy_WhyNot5;

        if (d.SizeBytes <= 0)
            return Texts.DiskPolicy_WhyNot6;

        if (d.SizeBytes > maxBytes)
            return maxBytes > MaxSizeBytes
                ? Texts.DiskPolicy_WhyNot7
                : Over2Tb;

        if (d.IsReadOnly is not false)
            return Texts.DiskPolicy_WhyNot8;

        if (string.IsNullOrWhiteSpace(d.Serial) && string.IsNullOrWhiteSpace(d.UniqueId))
            return Texts.DiskPolicy_WhyNot9;

        if (d.LogicalSectorSize is not (512 or 4096))
            return Texts.DiskPolicy_WhyNot10;

        return WhyNotVolumes(d, p);
    }

    /// <summary>The disk holds a folder the user chose, or a stick backup still needed. See <see cref="ProtectedPaths.UserRoots"/>.</summary>
    public static string UserData => Texts.DiskPolicy_UserData;

    private static string? WhyNotVolumes(DiskInfo d, ProtectedPaths p)
    {
        var Unread =
            Texts.DiskPolicy_WhyNotVolumes;

        if (!d.VolumesComplete || d.Volumes is null) return Unread;

        var protectedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in p.Roots)
        {
            if (VolumePath.RootOf(path) is not { } root)
                return Texts.DiskPolicy_WhyNotVolumes2;
            protectedRoots.Add(root);
        }
        var userRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in p.UserRoots)
            if (VolumePath.RootOf(path) is { } root) userRoots.Add(root);

        foreach (var volume in d.Volumes)
        {
            IEnumerable<string> paths = volume.Root is null ? volume.AccessPaths : volume.AccessPaths.Prepend(volume.Root);
            foreach (var path in paths)
            {
                if (VolumePath.RootOf(path) is not { } root) return Unread;

                // A mounted folder (D:\Pontos\usb\) makes the disk part of another one, so it is never eligible.
                if (VolumePath.IsFolder(path))
                    return TextFormat.With(Texts.DiskPolicy_WhyNotVolumes3, path);

                if (protectedRoots.Contains(root))
                    return Texts.DiskPolicy_WhyNotVolumes4;
            }
        }

        // After every volume was checked against the first list, whose words win when both apply.
        foreach (var volume in d.Volumes)
        {
            IEnumerable<string> paths = volume.Root is null ? volume.AccessPaths : volume.AccessPaths.Prepend(volume.Root);
            if (paths.Any(path => VolumePath.RootOf(path) is { } root && userRoots.Contains(root))) return UserData;
        }
        return null;
    }
}
