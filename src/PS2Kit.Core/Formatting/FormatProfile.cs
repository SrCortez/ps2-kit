using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Formatting;

public enum ProfileId { Ps2ExFat, Ps2Fat32, Ps3Fat32 }

/// <summary>What a formatting goal means: file system, partition type, cluster, label and folders. Data only.</summary>
public sealed record FormatProfile(
    ProfileId Id,
    string Name,
    string FileSystem,
    byte MbrType,
    int ClusterBytes,
    string Label,
    IReadOnlyList<string> Folders)
{
    // Read-only view over the same array: the folder names are not copied and cannot be changed through the profile.
    private static readonly IReadOnlyList<string> Ps2Folders = Array.AsReadOnly(OplLayout.Folders);

    /// <summary>True only after a drive formatted with this profile was read by a real console. None was, so far.</summary>
    public bool ConfirmedOnConsole { get; init; }

    public static IReadOnlyList<FormatProfile> All { get; } =
    [
        new(ProfileId.Ps2ExFat, "PS2 com exFAT (jogos acima de 4 GB)", "exFAT", 0x07, 32768, "PS2", Ps2Folders),
        new(ProfileId.Ps2Fat32, "PS2 com FAT32 (para OPL antigo)", "FAT32", 0x0C, 32768, "PS2", Ps2Folders),
        new(ProfileId.Ps3Fat32, "PS3 com FAT32", "FAT32", 0x0C, 32768, "PS3", Array.AsReadOnly(["PS3ISO", "PS2ISO", "PSXISO", "GAMES", "PKG"])),
    ];
}
