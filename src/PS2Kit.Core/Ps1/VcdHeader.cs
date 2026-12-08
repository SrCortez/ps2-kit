using System.Buffers.Binary;

namespace PS2Kit.Core.Ps1;

/// <summary>Builds and checks the 1 MiB header that POPStarter expects before the disc data in a VCD.</summary>
public static class VcdHeader
{
    public const int Size = 0x100000;
    public const int SectorSize = 2352;
    private const int InfoOffset = 0x400;
    private const int InfoLength = 0x10;

    public static byte[] Build(CueSheet cue, IReadOnlyList<long> fileSizes)
    {
        if (fileSizes.Count < cue.Files.Count)
            throw new Ps1FormatException("Faltam arquivos .bin para este CUE. Confira se todos estão na mesma pasta.");

        // The table has 3 fixed rows plus one per track, 10 bytes each, and must end before the info block at 0x400.
        if (cue.Tracks.Count == 0 || cue.Tracks.Count > CueParser.MaxTracks || cue.Tracks.Any(t => t.FileIndex < 0 || t.FileIndex >= cue.Files.Count))
            throw new Ps1FormatException("O CUE está malformado: o número de faixas não é o de um CD (1 a 99). Gere o CUE de novo.");

        var fileStart = new long[cue.Files.Count];
        long total = 0;
        for (var i = 0; i < cue.Files.Count; i++)
        {
            if (fileSizes[i] % SectorSize != 0)
                throw new Ps1FormatException(
                    $"O arquivo \"{cue.Files[i]}\" não tem o tamanho de uma imagem de PS1 (múltiplo de 2352 bytes). Ele pode estar incompleto ou corrompido; baixe de novo.");
            fileStart[i] = total;
            total += fileSizes[i] / SectorSize;
        }

        // Tracks after the first are always audio, even when the CUE says MODE2.
        var tracks = cue.Tracks.Select((t, i) => (
            t.Number,
            IsData: i == 0 && t.IsData,
            Abs0: fileStart[t.FileIndex] + t.Index0Sectors,
            Abs1: fileStart[t.FileIndex] + t.Index1Sectors)).ToList();
        var first = tracks[0];
        var last = tracks[^1];
        static byte Ctrl(bool data) => data ? (byte)0x41 : (byte)0x01;

        var h = new byte[Size];
        var row = 0;
        void Put(byte ctrl, byte point, (byte, byte, byte) i0, (byte, byte, byte) i1)
        {
            var o = row++ * 10;
            h[o] = ctrl; h[o + 1] = 0; h[o + 2] = point;
            h[o + 3] = i0.Item1; h[o + 4] = i0.Item2; h[o + 5] = i0.Item3;
            h[o + 6] = 0;
            h[o + 7] = i1.Item1; h[o + 8] = i1.Item2; h[o + 9] = i1.Item3;
        }

        Put(Ctrl(first.IsData), 0xA0, (0, 0, 0), (Bcd(first.Number), 0x20, 0));
        Put(Ctrl(last.IsData), 0xA1, (0, 0, 0), (Bcd(last.Number), 0, 0));
        Put(Ctrl(last.IsData), 0xA2, (0, 0, 0), Msf(total + 150));
        foreach (var t in tracks)
            Put(Ctrl(t.IsData), Bcd(t.Number), t.Number == 1 ? ((byte)0, (byte)0, (byte)0) : Msf(t.Abs0 + 150), Msf(t.Abs1 + 150));

        h[InfoOffset] = 0x6B; h[InfoOffset + 1] = 0x48; h[InfoOffset + 2] = 0x6E; h[InfoOffset + 3] = 0x22;
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(InfoOffset + 8), (uint)total);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(InfoOffset + 12), (uint)total);
        return h;
    }

    /// <summary>True when the first 0x410 bytes look like a POPStarter header and the file length matches its sector count.</summary>
    public static bool LooksValid(ReadOnlySpan<byte> first0x410, long fileLength)
    {
        if (first0x410.Length < InfoOffset + InfoLength) return false;
        if (first0x410[InfoOffset] != 0x6B || first0x410[InfoOffset + 1] != 0x48 || first0x410[InfoOffset + 2] != 0x6E) return false;
        var a = BinaryPrimitives.ReadUInt32LittleEndian(first0x410[(InfoOffset + 8)..]);
        var b = BinaryPrimitives.ReadUInt32LittleEndian(first0x410[(InfoOffset + 12)..]);
        return a == b && a > 0 && fileLength == Size + (long)a * SectorSize;
    }

    public static long TotalSectors(ReadOnlySpan<byte> header)
        => BinaryPrimitives.ReadUInt32LittleEndian(header[(InfoOffset + 8)..]);

    private static byte Bcd(int n) => (byte)(((n / 10) << 4) | (n % 10));

    private static (byte, byte, byte) Msf(long lba)
        => (Bcd((int)(lba / 4500)), Bcd((int)(lba / 75 % 60)), Bcd((int)(lba % 75)));
}
