using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Client;

/// <summary>
/// The real <see cref="IVolumeReader"/>: label, file system and space from <see cref="DriveInfo"/>, serial number from
/// <c>GetVolumeInformationW</c>. For a test folder ("Usar pasta como unidade") <see cref="StickFacts.Root"/> is the
/// folder and everything else is of the volume that holds it. Only reads; no automated test calls it (it would read
/// the volumes of this PC).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsVolumeReader : IVolumeReader
{
    public StickFacts Read(string root)
    {
        string full, volume;
        try
        {
            full = Path.GetFullPath(root);
            volume = Path.GetPathRoot(full) ?? throw new ArgumentException(null, nameof(root));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new IOException($"O caminho {root} não é válido. Escolha uma letra de unidade ou uma pasta válida.", e);
        }
        if (!volume.EndsWith('\\')) volume += '\\';

        string label, format;
        long total, free;
        bool ready;
        try
        {
            var info = new DriveInfo(volume);
            ready = info.IsReady;
            label = ready ? info.VolumeLabel : "";
            format = ready ? info.DriveFormat : "";
            total = ready ? info.TotalSize : 0;
            free = ready ? info.AvailableFreeSpace : 0;
        }
        catch (Exception e) when (e is ArgumentException or UnauthorizedAccessException or IOException)
        {
            throw new IOException($"A unidade {volume} não é uma unidade local acessível. Conecte o pendrive ou escolha uma pasta de uma unidade local.", e);
        }
        if (!ready)
            throw new IOException($"A unidade {volume} não está pronta. Confira se o pendrive está conectado e tente de novo.");
        if (!string.Equals(full.TrimEnd('\\') + '\\', volume, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(full))
            throw new IOException($"Não encontrei a pasta {full}. Confira se ela existe e escolha de novo.");

        var fs = format.ToUpperInvariant() switch
        {
            "FAT32" => TargetFileSystem.Fat32,
            // FAT16 ("FAT") is stricter than FAT32 (2 GB files), so it is treated with the FAT32 rules (as DriveTarget does).
            "FAT" => TargetFileSystem.Fat32,
            "EXFAT" => TargetFileSystem.ExFat,
            "NTFS" => TargetFileSystem.Ntfs,
            _ => TargetFileSystem.Other,
        };
        return new StickFacts(full, label, fs, total, free, SerialOf(volume));
    }

    /// <summary>Null when Windows does not tell, or tells 0 (which proves nothing about which stick it is).</summary>
    private static uint? SerialOf(string volume)
    {
        try
        {
            var name = new StringBuilder(261);
            var fsName = new StringBuilder(261);
            if (!GetVolumeInformationW(volume, name, (uint)name.Capacity, out var serial, out _, out _, fsName, (uint)fsName.Capacity))
                return null;
            return serial == 0 ? null : serial;
        }
        catch (Exception e) when (e is Win32Exception or ExternalException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationW(
        string rootPathName, StringBuilder volumeName, uint volumeNameSize, out uint serialNumber,
        out uint maxComponentLength, out uint fileSystemFlags, StringBuilder fileSystemName, uint fileSystemNameSize);
}
