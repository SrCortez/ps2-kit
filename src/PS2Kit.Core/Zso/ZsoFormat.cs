namespace PS2Kit.Core.Zso;

/// <summary>Constants and helpers of the ZSO container (24-byte header, u32 index, LZ4 blocks of 2048 bytes).</summary>
public static class ZsoFormat
{
    public const int HeaderSize = 24;
    public const int BlockSize = 2048;

    public static ReadOnlySpan<byte> Magic => "ZISO"u8;

    /// <summary>
    /// Smallest index shift for which the worst case file (header + index + every block raw) still has
    /// its end position below 2^31 after the shift.
    /// </summary>
    public static int AlignFor(long isoBytes)
    {
        long blocks = (isoBytes + BlockSize - 1) / BlockSize;
        long worst = HeaderSize + 4 * (blocks + 1) + blocks * BlockSize;
        int align = 0;
        while ((worst >> align) >= (1L << 31)) align++;
        return align;
    }

    /// <summary>Reads the first 4 bytes and checks the magic; restores the stream position.</summary>
    public static bool LooksLikeZso(Stream s)
    {
        long pos = s.Position;
        try
        {
            Span<byte> buf = stackalloc byte[4];
            s.Position = 0;
            int got = s.ReadAtLeast(buf, 4, throwOnEndOfStream: false);
            return got == 4 && buf.SequenceEqual(Magic);
        }
        finally
        {
            s.Position = pos;
        }
    }
}

/// <summary>The .zso file is damaged or is not a PS2 game image.</summary>
public sealed class InvalidZsoException(string message) : Exception(message)
{
    public const string BaseMessage = "Este arquivo .zso está danificado ou não é de jogo de PS2. Use a ISO original.";

    public InvalidZsoException() : this(BaseMessage) { }
}

/// <summary>The compressed file would exceed the FAT32 limit.</summary>
public sealed class ZsoTooLargeException()
    : Exception("Este jogo comprimido ainda passa de 4 GB e o pendrive é FAT32. Grave como ISO com \"OPL antigo (partir jogos)\" ou use um pendrive exFAT.");
