namespace PS2Kit.Core.Ul;

/// <summary>
/// CRC used by OPL to name the parts of a "ul" game (<c>ul.%08X.&lt;code&gt;.%02x</c>).
/// Literal port of <c>USBA_crc32</c> from Open PS2 Loader, <c>src/system.c</c>
/// (https://github.com/ps2homebrew/Open-PS2-Loader/blob/master/src/system.c, conferido em 01/12/2026).
///
/// It is NOT the standard CRC-32. Quirks kept on purpose, because OPL looks the parts up by this value:
/// <list type="bullet">
/// <item>all variables are 32-bit signed <c>int</c> (the sign test and the arithmetic shift matter);</item>
/// <item>the table is filled backwards (<c>crctab[255 - table]</c>);</item>
/// <item><c>crc</c> and <c>count</c> are NOT reinitialised after the table loop: the crc starts with the
///   value left over from the last table entry and <c>count</c> starts at 0;</item>
/// <item>the loop consumes the terminating NUL and stops when it reads the NUL or when <c>count &gt; 32</c>.</item>
/// </list>
/// </summary>
public static class UsbaCrc32
{
    private static readonly int[] Table = new int[256];
    private static readonly int SeedCrc;

    static UsbaCrc32()
    {
        int crc = 0;
        for (int table = 0; table < 256; table++)
        {
            crc = table << 24;
            for (int count = 8; count > 0; count--)
            {
                if (crc < 0) crc <<= 1;
                else crc = (crc << 1) ^ 0x04C11DB7;
            }
            Table[255 - table] = crc;
        }
        SeedCrc = crc; // inherited by the main loop, as in C
    }

    /// <summary>CRC of an ASCII name (at most 32 characters in practice).</summary>
    public static uint Compute(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        unchecked
        {
            int crc = SeedCrc;
            int count = 0;
            int b;
            do
            {
                // C string: bytes of the name, then the NUL terminator (also what is read at index 32).
                b = count < name.Length ? (sbyte)name[count] : 0;
                count++;
                crc = Table[(b ^ ((crc >> 24) & 0xFF)) & 0xFF] ^ ((crc << 8) & (int)0xFFFFFF00);
            }
            while (b != 0 && count <= 32);
            return (uint)crc;
        }
    }
}
