using System.Buffers.Binary;
using System.Text;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>The 512-byte directory entry, read and written at the offsets of the design (no other code is trusted here).</summary>
public sealed class McEntryTests
{
    [Fact]
    public void Entry_reads_every_field_at_its_offset()
    {
        var b = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0), 0x8497);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), 123456);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(8), 0x0102030405060708);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), 777);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(20), 9);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(24), 0x1112131415161718);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(32), 0xCAFE);
        Encoding.ASCII.GetBytes("BASLUS-20312", b.AsSpan(64));

        var e = McEntry.Read(b);

        Assert.Equal((ushort)0x8497, e.Mode);
        Assert.Equal(123456u, e.Length);
        Assert.Equal(0x0102030405060708ul, e.Created);
        Assert.Equal(777u, e.Cluster);
        Assert.Equal(9u, e.DirEntry);
        Assert.Equal(0x1112131415161718ul, e.Modified);
        Assert.Equal(0xCAFEu, e.Attributes);
        Assert.Equal("BASLUS-20312", e.Name);
        Assert.True(e.IsAlive);
        Assert.True(e.IsFile);
        Assert.False(e.IsFolder);
    }

    [Fact]
    public void Entry_name_may_use_all_32_bytes()
    {
        var b = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0), 0x8427);
        var name = new string('A', 32);
        Encoding.ASCII.GetBytes(name, b.AsSpan(64));
        b[96] = (byte)'X';   // past the name: must not be read

        Assert.Equal(name, McEntry.Read(b).Name);
    }

    [Fact]
    public void Entry_write_clears_the_reserved_bytes()
    {
        var b = new byte[512];
        Array.Fill(b, (byte)0xEE);
        var e = new McEntry(0x8427, 5, 11, 12, 13, 14, 15, "PASTA");

        e.Write(b);

        Assert.Equal(0x8427, BinaryPrimitives.ReadUInt16LittleEndian(b));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2)));
        Assert.Equal(5u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)));
        Assert.Equal(11ul, BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(8)));
        Assert.Equal(12u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(16)));
        Assert.Equal(13u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20)));
        Assert.Equal(14ul, BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(24)));
        Assert.Equal(15u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(32)));
        Assert.All(b[36..64], x => Assert.Equal(0, x));
        Assert.Equal("PASTA", Encoding.ASCII.GetString(b, 64, 5));
        Assert.All(b[69..], x => Assert.Equal(0, x));
        Assert.Equal(e, McEntry.Read(b));
    }

    [Fact]
    public void Deleted_entry_is_neither_file_nor_folder()
    {
        var file = McEntry.Read(Entry(0x0497));
        var folder = McEntry.Read(Entry(0x0427));

        Assert.False(file.IsAlive);
        Assert.False(file.IsFile);
        Assert.False(folder.IsFolder);
    }

    private static byte[] Entry(ushort mode)
    {
        var b = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(b, mode);
        return b;
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a?")]
    [InlineData("a*")]
    [InlineData("a:")]
    [InlineData("ação")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]   // 32
    [InlineData("a\u0001")]
    [InlineData("a b")]
    public void Unsafe_names_are_refused(string name) => Assert.False(McEntry.IsSafeName(name));

    [Theory]
    [InlineData("BASLUS-20312GAME1")]
    [InlineData("icon.sys")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]   // 31
    public void Plain_names_are_accepted(string name) => Assert.True(McEntry.IsSafeName(name));
}
