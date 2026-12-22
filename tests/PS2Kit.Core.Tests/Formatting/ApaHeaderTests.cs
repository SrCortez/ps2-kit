using System.Text;
using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>The mark of a hard disk in the classic PS2 format (APA): only bytes, no disk.</summary>
public class ApaHeaderTests
{
    private static byte[] Sector(Action<byte[]>? fill = null)
    {
        var b = new byte[512];
        fill?.Invoke(b);
        return b;
    }

    /// <summary>ps2sdk libapa: the header of the first partition starts at sector 0, with a checksum and then "APA\0".</summary>
    private static byte[] Apa() => Sector(b =>
    {
        b[0] = 0x12; b[1] = 0x34; // checksum, any value
        Encoding.ASCII.GetBytes("APA").CopyTo(b, 4);
        Encoding.ASCII.GetBytes("__mbr").CopyTo(b, 8);
    });

    [Fact]
    public void Apa_magic_is_found_only_at_byte_4()
    {
        Assert.True(ApaHeader.IsIn(Apa()));
        Assert.True(ApaHeader.IsIn(Apa().AsSpan(0, 8)));

        Assert.False(ApaHeader.IsIn([]));
        Assert.False(ApaHeader.IsIn(Apa().AsSpan(0, 7)));                                         // short
        Assert.False(ApaHeader.IsIn(Sector()));                                                  // empty
        Assert.False(ApaHeader.IsIn(Sector(b => { b[510] = 0x55; b[511] = 0xAA; b[450] = 0x07; }))); // MBR
        Assert.False(ApaHeader.IsIn(Sector(b => { b[510] = 0x55; b[511] = 0xAA; b[450] = 0xEE; }))); // protective MBR of a GPT
        Assert.False(ApaHeader.IsIn(Sector(b => Encoding.ASCII.GetBytes("APA").CopyTo(b, 0))));   // elsewhere
        Assert.False(ApaHeader.IsIn(Sector(b => Encoding.ASCII.GetBytes("APA").CopyTo(b, 5))));
        Assert.False(ApaHeader.IsIn(Sector(b => Encoding.ASCII.GetBytes("APA!").CopyTo(b, 4))));  // the fourth byte is not zero
        Assert.False(ApaHeader.IsIn(Sector(b => Encoding.ASCII.GetBytes("apa").CopyTo(b, 4))));   // other case
        Assert.False(ApaHeader.IsIn(Sector(b => Encoding.ASCII.GetBytes("FAT32   ").CopyTo(b, 82))));
    }

    [Fact]
    public void Mark_is_the_sha256_of_the_first_512_bytes_in_upper_case_hex()
    {
        var sector = Apa();
        var mark = ApaHeader.Mark(sector);
        Assert.Matches("^[0-9A-F]{64}$", mark);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(sector)), mark);
        var big = new byte[4096];
        sector.CopyTo(big, 0);
        big[600] = 1;
        Assert.Equal(mark, ApaHeader.Mark(big));
        sector[511] ^= 1;
        Assert.NotEqual(mark, ApaHeader.Mark(sector));
        Assert.Throws<ArgumentException>(() => ApaHeader.Mark(new byte[511]));
    }
}
