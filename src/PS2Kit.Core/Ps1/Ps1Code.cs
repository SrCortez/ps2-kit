using System.Text;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;

namespace PS2Kit.Core.Ps1;

/// <summary>Reads the game code of a PS1 disc image (raw 2352-byte sectors) from its SYSTEM.CNF.</summary>
public static class Ps1Code
{
    /// <summary>Code from a raw .bin. Null when the disc is unreadable or has no BOOT line; I/O errors opening the file propagate.</summary>
    public static GameCode? FromBin(string binPath) => FromFile(binPath, 0);

    /// <summary>Code from a .VCD (a raw image after a 1 MiB header). Same rules as <see cref="FromBin"/>.</summary>
    public static GameCode? FromVcd(string vcdPath) => FromFile(vcdPath, VcdHeader.Size);

    /// <summary>Code from a seekable stream of raw sectors. The stream stays open.</summary>
    public static GameCode? FromStream(Stream rawSectors) => FromRaw(rawSectors, 0, rawSectors.Length, leaveOpen: true);

    private static GameCode? FromFile(string path, long skip)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        return FromRaw(fs, skip, Math.Max(0, fs.Length - skip), leaveOpen: false);
    }

    private static GameCode? FromRaw(Stream raw, long offset, long length, bool leaveOpen)
    {
        using var view = new RawSectorStream(raw, offset, length, leaveOpen);
        try
        {
            // The reader owns the view it is given; disposing the view above is enough.
            var iso = Iso9660Reader.Open(view);
            var cnf = iso.ReadRootFile("SYSTEM.CNF", Iso9660Reader.MaxSystemCnfBytes);
            return cnf is null ? null : SystemCnf.ParseBoot(Encoding.Latin1.GetString(cnf));
        }
        catch (Exception e) when (e is InvalidIsoException or InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }
}
