using PS2Kit.Core.Disks;
using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Formatting;

/// <summary>Travels as a number (request to the elevated process, saved jobs, backups): new goals only at the end.</summary>
public enum ProfileId { Ps2ExFat, Ps2Fat32, Ps3Fat32, Ps2HddExFat }

/// <summary>What a formatting goal means: file system, partition type, cluster, label and folders. Data only.</summary>
public sealed record FormatProfile(
    ProfileId Id,
    string FileSystem,
    byte MbrType,
    int ClusterBytes,
    string Label,
    IReadOnlyList<string> Folders)
{
    // Read-only view over the same array: the folder names are not copied and cannot be changed through the profile.
    private static readonly IReadOnlyList<string> Ps2Folders = Array.AsReadOnly(OplLayout.Folders);

    /// <summary>The name of the goal on the screen, read each time: it follows the language of the program.</summary>
    public string Name => Id switch
    {
        ProfileId.Ps2ExFat => Texts.FormatProfile_All,
        ProfileId.Ps2Fat32 => Texts.FormatProfile_All2,
        ProfileId.Ps3Fat32 => Texts.FormatProfile_All3,
        _ => Texts.FormatProfile_All4,
    };

    /// <summary>True only after a drive formatted with this profile was read by a real console. None was, so far.</summary>
    public bool ConfirmedOnConsole { get; init; }

    /// <summary>GPT is allowed when MBR cannot reach the end of the disk. Only the internal PS2 hard disk.</summary>
    public bool AllowsGpt { get; init; }

    /// <summary>Largest disk this goal accepts. Two TB for every goal but the internal PS2 hard disk.</summary>
    public long MaxDiskBytes { get; init; } = DiskPolicy.MaxSizeBytes;

    /// <summary>The goal with this id.</summary>
    /// <exception cref="ArgumentOutOfRangeException">No goal has this id in this version.</exception>
    public static FormatProfile Of(ProfileId id) =>
        All.SingleOrDefault(p => p.Id == id) ?? throw new ArgumentOutOfRangeException(nameof(id), id, Texts.FormatProfile_Of);

    public static IReadOnlyList<FormatProfile> All { get; } =
    [
        new(ProfileId.Ps2ExFat, "exFAT", 0x07, 32768, "PS2", Ps2Folders),
        new(ProfileId.Ps2Fat32, "FAT32", 0x0C, 32768, "PS2", Ps2Folders),
        new(ProfileId.Ps3Fat32, "FAT32", 0x0C, 32768, "PS3", Array.AsReadOnly(["PS3ISO", "PS2ISO", "PSXISO", "GAMES", "PKG"])),
        // Stage 11: the hard disk that goes inside a PS2, connected now to the PC by a USB adapter. 128 KB is the cluster
        // Windows is expected to choose by default (32 KB up to 32 GiB, see FormatPlan) [not measured: docs/medicoes].
        new(ProfileId.Ps2HddExFat, "exFAT", 0x07, 131072, "PS2", Ps2Folders)
        {
            AllowsGpt = true,
            MaxDiskBytes = DiskPolicy.MaxGptSizeBytes,
        },
    ];
}
