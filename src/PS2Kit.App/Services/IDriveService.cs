using PS2Kit.Core.Copy;

namespace PS2Kit.App.Services;

/// <summary>A removable drive, a volume of a USB hard drive, or a folder used as a test drive (<see cref="IsFolder"/>).</summary>
public sealed record DriveChoice(string Root, string Label, string FileSystem, long FreeBytes, long TotalBytes, bool IsFolder)
{
    /// <summary>A volume of a USB hard drive.</summary>
    public bool IsExternalDisk { get; init; }

    /// <summary>The folder of the network library (stage 12): last in the list, never chosen by itself.</summary>
    public bool IsNetworkLibrary { get; init; }

    public string Name => IsNetworkLibrary ? string.Format(Format.Culture, Strings.Net_DriveItem, Root)
        : IsFolder
        ? string.Format(Format.Culture, Strings.Drive_FolderName, Root)
        : $"{Root} {(string.IsNullOrWhiteSpace(Label) ? Strings.Drive_NoLabel : Label)}";

    public string Details => IsExternalDisk ? string.Format(Format.Culture, Strings.Drive_External, SpaceText) : SpaceText;

    private string SpaceText => IsFolder || IsNetworkLibrary || TotalBytes <= 0
        ? string.Format(Format.Culture, Strings.Drive_DetailsFree, FileSystem, Format.Size(FreeBytes))
        : string.Format(Format.Culture, Strings.Drive_Details, FileSystem, Format.Size(FreeBytes), Format.Size(TotalBytes));

    /// <summary>What a screen reader announces for the list item (WPF uses ToString for it).</summary>
    public override string ToString() => $"{Name}, {Details}";

    public static string FileSystemName(TargetFileSystem fs) => fs switch
    {
        TargetFileSystem.Fat32 => "FAT32",
        TargetFileSystem.ExFat => "exFAT",
        TargetFileSystem.Ntfs => "NTFS",
        _ => Strings.Drive_OtherFileSystem,
    };
}

/// <summary>Lists drives and resolves a root into a <see cref="DriveTarget"/> (faked in tests). Only reads.</summary>
public interface IDriveService
{
    /// <summary>
    /// Removable drives and volumes of USB hard drives that are ready. May take seconds (it asks Windows about the disks):
    /// never on the UI thread.
    /// </summary>
    IReadOnlyList<DriveChoice> GetDrives();

    /// <summary>Fresh file system and free space; throws <see cref="IOException"/> with a pt-BR message when not ready.</summary>
    DriveTarget GetTarget(string root);

    bool HasUlCfg(string root);
}
