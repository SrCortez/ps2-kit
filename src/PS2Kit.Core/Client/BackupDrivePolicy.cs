using System.Globalization;
using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Client;

/// <summary>Tells which physical disk a path lives on. <c>null</c> = could not find out.</summary>
public interface IDiskOfPath
{
    int? DiskNumberOf(string path);
}

/// <summary>A drive the user may pick for the backup. <paramref name="WhyNot"/> is a pt-BR reason, or null when it is usable.</summary>
public sealed record BackupDrive(string Root, string Label, long FreeBytes, string? WhyNot)
{
    /// <summary>The drive Windows runs from: usable, but never picked by itself.</summary>
    public bool IsSystem { get; init; }
}

/// <summary>Rules for where the safety backup may live: never on the stick being updated, always with room to spare.</summary>
public static class BackupDrivePolicy
{
    /// <summary>Room kept free on the backup drive beyond the copy itself (64 MiB).</summary>
    public const long MarginBytes = 67_108_864;

    private static CultureInfo PtBr => TextFormat.Culture;

    public static string SameStickText => Texts.BackupDrivePolicy_SameStickText;
    public static string UnknownDiskText => Texts.BackupDrivePolicy_UnknownDiskText;

    public static string Fat32BigFileText => Texts.BackupDrivePolicy_Fat32BigFileText;
    public static string UnknownFsBigFileText => Texts.BackupDrivePolicy_UnknownFsBigFileText;

    /// <summary>
    /// Refuses a FAT32 drive (or one whose file system is unknown) when a backed-up file is over 4 GB: it could not
    /// hold that file. <paramref name="largestFileBytes"/> is the largest single file that goes to the backup.
    /// </summary>
    public static string? WhyNotFileSystem(TargetFileSystem fileSystem, long largestFileBytes)
    {
        if (largestFileBytes <= CopyPlanner.Fat32MaxFileBytes) return null;
        return fileSystem switch
        {
            TargetFileSystem.Fat32 => Fat32BigFileText,
            TargetFileSystem.Other => UnknownFsBigFileText,
            _ => null,
        };
    }

    public static string? WhyNot(string backupRoot, string stickRoot, IDiskOfPath disks)
    {
        if (IsInside(backupRoot, stickRoot)) return SameStickText;
        var backupDisk = disks.DiskNumberOf(backupRoot);
        var stickDisk = disks.DiskNumberOf(stickRoot);
        if (backupDisk is null || stickDisk is null) return UnknownDiskText;
        return backupDisk == stickDisk ? SameStickText : null;
    }

    public static string? WhyNotEnough(string backupRoot, long freeBytes, long neededBytes)
    {
        long need = neededBytes + MarginBytes;
        if (freeBytes >= need) return null;
        var missingGb = Math.Ceiling((need - freeBytes) / (1024.0 * 1024 * 1024) * 10) / 10;
        return TextFormat.With(Texts.BackupDrivePolicy_WhyNotEnough, missingGb.ToString("0.0", PtBr), backupRoot);
    }

    /// <summary>True when <paramref name="path"/> is the folder <paramref name="root"/> itself or anything under it.</summary>
    private static bool IsInside(string path, string root)
    {
        var p = Normalize(path);
        var r = Normalize(root);
        return p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
}
