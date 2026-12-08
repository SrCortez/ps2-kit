using System.Runtime.InteropServices;

namespace PS2Kit.Core.Capacity;

/// <summary>
/// Test data: a function of the random seed of the run and of the absolute position, different in every 512 bytes.
/// So a block that comes from another position (wrap-around, duplication) or from an earlier run never matches.
/// Generator: SplitMix64, whose mixing step is a bijection, so two sectors of a run never start from the same state.
/// </summary>
internal static class TestPattern
{
    public const int BlockBytes = 1024 * 1024;
    private const int SectorBytes = 512;
    private const int SectorsPerBlock = BlockBytes / SectorBytes;
    private const ulong Golden = 0x9E3779B97F4A7C15;

    /// <summary>Fills one block in place, without allocating.</summary>
    public static void Fill(Span<byte> block, ulong seed, long blockIndex)
    {
        var words = MemoryMarshal.Cast<byte, ulong>(block);
        ulong sector = (ulong)blockIndex * SectorsPerBlock;
        for (int start = 0; start < words.Length; start += SectorBytes / sizeof(ulong), sector++)
        {
            ulong state = Mix(seed + sector * Golden);
            foreach (ref var word in words.Slice(start, SectorBytes / sizeof(ulong)))
                word = Mix(state += Golden);
        }
    }

    private static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
}
