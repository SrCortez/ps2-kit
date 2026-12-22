using System.Numerics;

namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// The error-correcting code a PS2 card keeps after each 512-byte page: 3 bytes for each 128 (12), then 4 unused. The OPL card
/// has none (the OPL computes it while reading); the PCSX2 file keeps it. Formula in <c>docs/memory-card-por-dentro.md</c>.
/// </summary>
internal static class McEcc
{
    public const int PageSize = 512, SpareSize = 16;
    private const int ChunkSize = 128;

    /// <summary>The 3 bytes of 128 bytes of data: column parity, then the two line parities.</summary>
    public static void Compute(ReadOnlySpan<byte> data128, Span<byte> ecc3)
    {
        int c = 0x77, l0 = 0x7F, l1 = 0x7F;
        for (int i = 0; i < ChunkSize; i++)
        {
            int b = data128[i];
            if (Odd(b & 0x55)) c ^= 0x01;
            if (Odd(b & 0x33)) c ^= 0x02;
            if (Odd(b & 0x0F)) c ^= 0x04;
            if (Odd(b & 0xAA)) c ^= 0x10;
            if (Odd(b & 0xCC)) c ^= 0x20;
            if (Odd(b & 0xF0)) c ^= 0x40;
            if (Odd(b))
            {
                l0 ^= ~i;
                l1 ^= i;
            }
        }
        ecc3[0] = (byte)c;
        ecc3[1] = (byte)(l0 & 0x7F);
        ecc3[2] = (byte)(l1 & 0x7F);
    }

    private static bool Odd(int v) => (BitOperations.PopCount((uint)v) & 1) != 0;

    /// <summary>The 16 bytes after a page: an erased page (all 0xFF) gets an erased spare; any other the 12 ECC bytes and 4 zeros.</summary>
    public static void WriteSpare(ReadOnlySpan<byte> page512, Span<byte> spare16)
    {
        if (!page512.ContainsAnyExcept((byte)0xFF))
        {
            spare16[..SpareSize].Fill(0xFF);
            return;
        }
        for (int k = 0; k < 4; k++) Compute(page512.Slice(k * ChunkSize, ChunkSize), spare16.Slice(k * 3, 3));
        spare16[12..SpareSize].Clear();
    }

    /// <summary>The page agrees with its spare, looking only at the bits the code has (0x77, 0x7F, 0x7F of each 3).</summary>
    public static bool Matches(ReadOnlySpan<byte> page512, ReadOnlySpan<byte> spare16)
    {
        Span<byte> ecc = stackalloc byte[3];
        for (int k = 0; k < 4; k++)
        {
            Compute(page512.Slice(k * ChunkSize, ChunkSize), ecc);
            var kept = spare16.Slice(k * 3, 3);
            if (((ecc[0] ^ kept[0]) & 0x77) != 0 || ((ecc[1] ^ kept[1]) & 0x7F) != 0 || ((ecc[2] ^ kept[2]) & 0x7F) != 0) return false;
        }
        return true;
    }
}
