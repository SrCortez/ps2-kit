using PS2Kit.Core.Games;

namespace PS2Kit.Core.Copy;

public enum TargetFileSystem { Fat32, ExFat, Ntfs, Other }

/// <summary>Where games are copied: a root folder, its file system and the free space of its volume.</summary>
public sealed record DriveTarget(string Root, TargetFileSystem FileSystem, long FreeBytes)
{
    /// <summary>File naming for whole ISOs written to this target (ul games have their own fixed naming).</summary>
    public IsoNaming Naming { get; init; } = IsoNaming.Old;

    /// <summary>Final path of a whole ISO: the one rule shared by the checks, the copy and the screen.</summary>
    public string IsoPath(DiscInfo disc, string title) => GamePath(disc, title, CopyMode.WholeIso);

    /// <summary>Final path of a game file: <c>.zso</c> in <see cref="CopyMode.Zso"/>, <c>.iso</c> otherwise.</summary>
    public string GamePath(DiscInfo disc, string title, CopyMode mode) =>
        Path.Combine(Root, disc.Media == DiscMedia.CD ? "CD" : "DVD",
            GameFileName.ForIso(disc.Code, title, Naming, mode == CopyMode.Zso ? ".zso" : ".iso"));

    /// <summary>
    /// Accepts a drive root (E:\) or any folder (used as a test "drive"). File system and free space
    /// come from the volume that contains <paramref name="root"/>.
    /// </summary>
    public static DriveTarget FromRoot(string root)
    {
        var full = Path.GetFullPath(root);
        var volume = Path.GetPathRoot(full)
            ?? throw new ArgumentException("Não consegui descobrir a unidade deste caminho. Escolha uma letra de unidade ou uma pasta válida.", nameof(root));
        string format;
        long free;
        bool ready;
        try
        {
            var info = new DriveInfo(volume);
            ready = info.IsReady;
            format = ready ? info.DriveFormat : "";
            free = ready ? info.AvailableFreeSpace : 0;
        }
        catch (Exception e) when (e is ArgumentException or UnauthorizedAccessException or IOException)
        {
            throw new IOException($"A unidade {volume} não é uma unidade local acessível. Conecte o pendrive ou escolha uma pasta de uma unidade local.", e);
        }
        if (!ready)
            throw new IOException($"A unidade {volume} não está pronta. Confira se o pendrive está conectado e tente de novo.");
        var fs = format.ToUpperInvariant() switch
        {
            "FAT32" => TargetFileSystem.Fat32,
            // FAT16 ("FAT") is stricter than FAT32 (2 GB files), so it is treated with the FAT32 rules.
            "FAT" => TargetFileSystem.Fat32,
            "EXFAT" => TargetFileSystem.ExFat,
            "NTFS" => TargetFileSystem.Ntfs,
            _ => TargetFileSystem.Other,
        };
        return new DriveTarget(full, fs, free);
    }
}
