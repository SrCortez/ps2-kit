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

    private static readonly CultureInfo PtBr = new("pt-BR");

    public const string SameStickText = "Esta unidade fica no mesmo pendrive que vai ser atualizado. Escolha outra unidade para o backup.";
    public const string UnknownDiskText = "Não consegui confirmar que esta unidade fica num disco diferente do pendrive. Escolha outra unidade.";

    public const string Fat32BigFileText = "Esta unidade é FAT32 e não guarda arquivos maiores que 4 GB. Escolha outra unidade.";
    public const string UnknownFsBigFileText = "Não consegui confirmar que esta unidade guarda arquivos maiores que 4 GB. Escolha outra unidade (NTFS ou exFAT).";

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
        return $"Não cabe: faltam {missingGb.ToString("0.0", PtBr)} GB na unidade {backupRoot}. Libere espaço ou escolha outra unidade.";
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
