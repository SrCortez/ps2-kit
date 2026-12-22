using System.Buffers.Binary;
using PS2Kit.Core.Cso;

namespace PS2Kit.Core.Tests.Cso;

public sealed class CsoReadStreamTests
{
    private static byte[] ReadAll(byte[] cso)
    {
        using var s = new CsoReadStream(new MemoryStream(cso), leaveOpen: false);
        var all = new byte[s.Length];
        s.ReadExactly(all);
        Assert.Equal(0, s.Read(new byte[1], 0, 1));
        return all;
    }

    private static void Refused(byte[] cso, string text)
    {
        var e = Assert.Throws<InvalidCsoException>(() => ReadAll(cso));
        Assert.Equal(text, e.Message);
    }

    [Fact]
    public void Reads_compressed_and_raw_blocks()
    {
        var iso = TestCso.Iso(8);
        Assert.Equal(iso, ReadAll(TestCso.Make(iso, rawBlocks: i => i % 3 == 1)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(11)]
    public void Reads_with_index_shift(int shift)
    {
        var iso = TestCso.Iso(6);
        Assert.Equal(iso, ReadAll(TestCso.Make(iso, shift: shift, rawBlocks: i => i == 2)));
    }

    [Theory]
    [InlineData(4096)]
    [InlineData(65536)]
    public void Reads_bigger_blocks(int block)
    {
        var iso = TestCso.Iso(70);
        Assert.Equal(iso, ReadAll(TestCso.Make(iso, blockSize: block, rawBlocks: i => i == 0)));
    }

    [Fact]
    public void Reads_a_partial_last_block()
    {
        var iso = TestCso.Iso(3);
        Assert.Equal(iso, ReadAll(TestCso.Make(iso, blockSize: 4096)));
        Assert.Equal(iso, ReadAll(TestCso.Make(iso, blockSize: 4096, rawBlocks: _ => true)));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(0x18u)]
    public void Header_size_is_ignored(uint header)
    {
        var iso = TestCso.Iso(4);
        Assert.Equal(iso, ReadAll(TestCso.Make(iso, headerSize: header)));
    }

    [Fact]
    public void Seeks_give_the_same_bytes_as_the_iso()
    {
        var iso = TestCso.Iso(40);
        using var s = new CsoReadStream(new MemoryStream(TestCso.Make(iso, blockSize: 4096, rawBlocks: i => i % 4 == 0)), false);
        var rnd = new Random(1234);
        for (int i = 0; i < 200; i++)
        {
            int pos = rnd.Next(iso.Length);
            int len = rnd.Next(1, 5001);
            s.Position = pos;
            var buf = new byte[len];
            int got = s.ReadAtLeast(buf, len, throwOnEndOfStream: false);
            Assert.Equal(Math.Min(len, iso.Length - pos), got);
            Assert.True(iso.AsSpan(pos, got).SequenceEqual(buf.AsSpan(0, got)), $"posição {pos}");
        }
    }

    [Fact]
    public void Reading_past_the_end_returns_zero()
    {
        using var s = new CsoReadStream(new MemoryStream(TestCso.Make(TestCso.Iso(2))), false);
        s.Position = s.Length + 100;
        Assert.Equal(0, s.Read(new byte[10], 0, 10));
        s.Seek(0, SeekOrigin.End);
        Assert.Equal(0, s.Read(new byte[10], 0, 10));
    }

    [Fact]
    public void Index_crosses_the_window()
    {
        var iso = new byte[5000 * 2048];
        for (int s = 0; s < 5000; s += 97) BinaryPrimitives.WriteInt32LittleEndian(iso.AsSpan(s * 2048 + 7), s + 1);
        var cso = TestCso.Make(iso, rawBlocks: i => i is 4095 or 4096 or 4097);
        Assert.Equal(iso, ReadAll(cso));
        using var st = new CsoReadStream(new MemoryStream(cso), false);
        st.Position = 4096L * 2048 - 10;
        var buf = new byte[20];
        st.ReadExactly(buf);
        Assert.Equal(iso.AsSpan(4096 * 2048 - 10, 20).ToArray(), buf);
    }

    [Fact]
    public void Version_2_is_not_supported()
    {
        Refused(TestCso.Make(TestCso.Iso(2), version: 2), InvalidCsoException.UnsupportedText);
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(3000)]
    [InlineData(2 * 1024 * 1024)]
    public void Block_sizes_out_of_range_are_not_supported(int block)
    {
        var cso = TestCso.Make(TestCso.Iso(2));
        BinaryPrimitives.WriteUInt32LittleEndian(cso.AsSpan(16), (uint)block);
        Refused(cso, InvalidCsoException.UnsupportedText);
    }

    [Fact]
    public void Wrong_magic_is_damaged()
    {
        var cso = TestCso.Make(TestCso.Iso(2));
        cso[0] = (byte)'Z';
        Refused(cso, InvalidCsoException.DamagedText);
    }

    [Fact]
    public void Less_than_a_header_is_damaged() => Refused("CISO"u8.ToArray().Concat(new byte[10]).ToArray(), InvalidCsoException.DamagedText);

    [Theory]
    [InlineData(0UL)]
    [InlineData(4097UL)]
    [InlineData(ulong.MaxValue)]
    public void Bad_iso_sizes_are_damaged(ulong size)
    {
        var cso = TestCso.Make(TestCso.Iso(2));
        BinaryPrimitives.WriteUInt64LittleEndian(cso.AsSpan(8), size);
        Refused(cso, InvalidCsoException.DamagedText);
    }

    [Fact]
    public void An_index_bigger_than_the_file_is_damaged()
    {
        var cso = TestCso.Make(TestCso.Iso(2));
        BinaryPrimitives.WriteUInt64LittleEndian(cso.AsSpan(8), 2048UL * 100_000);
        Refused(cso, InvalidCsoException.DamagedText);
    }

    [Fact]
    public void An_index_out_of_order_is_damaged()
    {
        var cso = TestCso.Make(TestCso.Iso(4), rawBlocks: _ => true);
        uint a = BinaryPrimitives.ReadUInt32LittleEndian(cso.AsSpan(24 + 4));
        uint b = BinaryPrimitives.ReadUInt32LittleEndian(cso.AsSpan(24 + 8));
        BinaryPrimitives.WriteUInt32LittleEndian(cso.AsSpan(24 + 4), b);
        BinaryPrimitives.WriteUInt32LittleEndian(cso.AsSpan(24 + 8), a);
        Refused(cso, InvalidCsoException.DamagedText);
    }

    [Fact]
    public void A_last_position_beyond_the_end_is_damaged()
    {
        var cso = TestCso.Make(TestCso.Iso(2));
        BinaryPrimitives.WriteUInt32LittleEndian(cso.AsSpan(24 + 8), (uint)cso.Length + 1);
        Refused(cso, InvalidCsoException.DamagedText);
    }

    [Fact]
    public void Shift_32_is_damaged()
    {
        var cso = TestCso.Make(TestCso.Iso(2));
        cso[21] = 32;
        Refused(cso, InvalidCsoException.DamagedText);
    }

    /// <summary>One block of 2048 bytes whose compressed data is <paramref name="deflated"/>.</summary>
    private static byte[] OneBlock(byte[] deflated)
    {
        int dataStart = 24 + 8;
        var cso = new byte[dataStart + deflated.Length];
        "CISO"u8.CopyTo(cso);
        BinaryPrimitives.WriteUInt64LittleEndian(cso.AsSpan(8), 2048);
        BinaryPrimitives.WriteUInt32LittleEndian(cso.AsSpan(16), 2048);
        cso[20] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(cso.AsSpan(24), (uint)dataStart);
        BinaryPrimitives.WriteUInt32LittleEndian(cso.AsSpan(28), (uint)cso.Length);
        deflated.CopyTo(cso, dataStart);
        return cso;
    }

    [Fact]
    public void A_block_that_inflates_to_more_is_refused() =>
        Refused(OneBlock(TestCso.Deflate(new byte[1024 * 1024])), InvalidCsoException.DamagedText);

    [Fact]
    public void A_block_that_inflates_to_less_is_refused() =>
        Refused(OneBlock(TestCso.Deflate(new byte[1000])), InvalidCsoException.DamagedText);

    [Fact]
    public void Garbage_instead_of_deflate_is_refused() =>
        Refused(OneBlock(Enumerable.Repeat((byte)0xFF, 300).ToArray()), InvalidCsoException.DamagedText);

    [Fact]
    public void A_huge_compressed_entry_is_refused_without_reading_it()
    {
        var cso = OneBlock(new byte[2048 + 65537]);
        var counting = new CountingStream(new MemoryStream(cso));
        Assert.Throws<InvalidCsoException>(() =>
        {
            using var s = new CsoReadStream(counting, leaveOpen: true);
            s.ReadExactly(new byte[2048]);
        });
        Assert.True(counting.BytesRead < 4096, $"leu {counting.BytesRead} bytes");
    }

    [Fact]
    public void A_bad_file_is_closed()
    {
        var ms = new MemoryStream(new byte[100]);
        Assert.Throws<InvalidCsoException>(() => new CsoReadStream(ms, leaveOpen: false));
        Assert.False(ms.CanRead);
    }

    [Fact]
    public void A_good_file_is_closed_with_the_stream_unless_left_open()
    {
        var ms = new MemoryStream(TestCso.Make(TestCso.Iso(2)));
        new CsoReadStream(ms, leaveOpen: true).Dispose();
        Assert.True(ms.CanRead);
        new CsoReadStream(ms, leaveOpen: false).Dispose();
        Assert.False(ms.CanRead);
    }

    private sealed class CountingStream(Stream inner) : Stream
    {
        public long BytesRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = inner.Read(buffer, offset, count);
            BytesRead += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
