using System.Buffers.Binary;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Tests.Zso;

public sealed class ZsoReadStreamTests
{
    // Handmade LZ4 block of 2048 zeros (18 bytes), same as the one in Lz4BlockTests.
    private static readonly byte[] ZeroBlock =
        [0x1F, 0x00, 0x01, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xEE, 0x50, 0, 0, 0, 0, 0];

    private static byte[] Pattern()
    {
        var p = new byte[2048];
        for (int i = 0; i < p.Length; i++) p[i] = (byte)(i % 256);
        return p;
    }

    // 2 blocks: block 0 compressed (zeros), block 1 raw (pattern).
    private static byte[] Build(int align)
    {
        int unit = 1 << align;
        int dataStart = (24 + 3 * 4 + unit - 1) / unit * unit;
        int b1 = dataStart + (ZeroBlock.Length + unit - 1) / unit * unit;
        int end = b1 + 2048;
        var f = new byte[(end + 2047) / 2048 * 2048];
        "ZISO"u8.CopyTo(f);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(4), 24);
        BinaryPrimitives.WriteUInt64LittleEndian(f.AsSpan(8), 4096);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(16), 2048);
        f[20] = 1;
        f[21] = (byte)align;
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(24), (uint)(dataStart >> align));
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(28), (uint)(b1 >> align) | 0x80000000u);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(32), (uint)(end >> align));
        ZeroBlock.CopyTo(f, dataStart);
        Pattern().CopyTo(f, b1);
        return f;
    }

    private static byte[] ReadAll(byte[] zso)
    {
        using var s = new ZsoReadStream(new MemoryStream(zso), false);
        var all = new byte[s.Length];
        s.ReadExactly(all);
        return all;
    }

    private static void CheckContent(byte[] all)
    {
        Assert.Equal(4096, all.Length);
        Assert.All(all.Take(2048), b => Assert.Equal(0, b));
        Assert.Equal(Pattern(), all.Skip(2048).ToArray());
    }

    [Fact]
    public void Reads_handmade_zso() => CheckContent(ReadAll(Build(0)));

    [Fact]
    public void Reads_handmade_zso_with_align_1() => CheckContent(ReadAll(Build(1)));

    [Fact]
    public void Read_at_end_returns_zero()
    {
        using var s = new ZsoReadStream(new MemoryStream(Build(0)), false);
        s.Seek(0, SeekOrigin.End);
        Assert.Equal(0, s.Read(new byte[10], 0, 10));
    }

    [Fact]
    public void Seek_and_partial_reads()
    {
        using var s = new ZsoReadStream(new MemoryStream(Build(0)), false);
        s.Seek(2000, SeekOrigin.Begin);
        var buf = new byte[100];
        s.ReadExactly(buf);
        var expected = new byte[100];
        Pattern().AsSpan(0, 52).CopyTo(expected.AsSpan(48));
        Assert.Equal(expected, buf);
        Assert.Equal(2100, s.Position);
        s.Seek(-4, SeekOrigin.End);
        Assert.Equal(4092, s.Position);
    }

    [Fact]
    public void Bad_magic_throws_InvalidZso()
    {
        var f = Build(0);
        f[0] = (byte)'X';
        Assert.Throws<InvalidZsoException>(() => new ZsoReadStream(new MemoryStream(f), false));
    }

    [Fact]
    public void Decreasing_index_throws_InvalidZso()
    {
        var f = Build(0);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(28), 30u | 0x80000000u);
        // The index is validated lazily, window by window, so the damage shows when the blocks are read.
        Assert.Throws<InvalidZsoException>(() =>
        {
            using var s = new ZsoReadStream(new MemoryStream(f), false);
            s.ReadExactly(new byte[4096]);
        });
    }

    [Fact]
    public void Header_size_not_24_throws_InvalidZso()
    {
        var f = Build(0);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(4), 32);
        Assert.Throws<InvalidZsoException>(() => new ZsoReadStream(new MemoryStream(f), false));
    }

    [Fact]
    public void Block_size_16384_throws_InvalidZso()
    {
        var f = Build(0);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(16), 16384);
        Assert.Throws<InvalidZsoException>(() => new ZsoReadStream(new MemoryStream(f), false));
    }

    [Fact]
    public void Constructor_disposes_stream_on_failure_unless_leaveOpen()
    {
        var f = Build(0);
        f[0] = 0;
        var a = new MemoryStream(f);
        Assert.Throws<InvalidZsoException>(() => new ZsoReadStream(a, false));
        Assert.False(a.CanRead);
        var b = new MemoryStream(f);
        Assert.Throws<InvalidZsoException>(() => new ZsoReadStream(b, true));
        Assert.True(b.CanRead);
    }

    [Fact]
    public void Huge_total_with_small_file_throws_without_allocating()
    {
        var f = Build(0);
        BinaryPrimitives.WriteUInt64LittleEndian(f.AsSpan(8), 1UL << 50);
        Assert.Throws<InvalidZsoException>(() => new ZsoReadStream(new MemoryStream(f), false));
    }

    [Fact]
    public void Index_past_end_of_file_throws_InvalidZso()
    {
        var f = Build(0);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(32), 100_000u);
        Assert.Throws<InvalidZsoException>(() => new ZsoReadStream(new MemoryStream(f), false));
    }

    [Fact]
    public void Total_not_multiple_of_2048_throws_InvalidZso()
    {
        var f = Build(0);
        BinaryPrimitives.WriteUInt64LittleEndian(f.AsSpan(8), 4097);
        Assert.Throws<InvalidZsoException>(() => new ZsoReadStream(new MemoryStream(f), false));
    }

    [Fact]
    public void Corrupt_block_throws_InvalidZso_on_read()
    {
        var f = Build(0);
        f[36 + 2] = 0xFF; // break the match offset of the compressed block
        f[36 + 3] = 0xFF;
        using var s = new ZsoReadStream(new MemoryStream(f), false);
        Assert.Throws<InvalidZsoException>(() => s.ReadExactly(new byte[10]));
    }

    [Fact]
    public void LooksLikeZso_checks_magic_and_restores_position()
    {
        var ms = new MemoryStream(Build(0));
        Assert.True(ZsoFormat.LooksLikeZso(ms));
        Assert.Equal(0, ms.Position);
        Assert.False(ZsoFormat.LooksLikeZso(new MemoryStream(new byte[100])));
        Assert.False(ZsoFormat.LooksLikeZso(new MemoryStream(new byte[2])));
    }

    private sealed class CountingStream(Stream inner) : Stream
    {
        public long BytesRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) { int n = inner.Read(buffer, offset, count); BytesRead += n; return n; }
        public override int Read(Span<byte> buffer) { int n = inner.Read(buffer); BytesRead += n; return n; }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // 1 GiB ISO (524288 blocks, 2 MiB index). Only blocks 0 (compressed zeros) and 1 (raw pattern) hold real data;
    // the other entries just grow by one byte, which is enough for the index checks. The entry at
    // breakAt (when >= 0) is made equal to the previous one to corrupt a far window.
    private static byte[] BuildBigIndex(int breakAt = -1)
    {
        const int blocks = 512 * 1024;
        long dataStart = 24 + 4L * (blocks + 1);
        var entries = new long[blocks + 1];
        entries[0] = dataStart;
        entries[1] = dataStart + ZeroBlock.Length;
        entries[2] = entries[1] + 2048;
        for (int i = 3; i <= blocks; i++) entries[i] = entries[i - 1] + 1;
        if (breakAt >= 0) entries[breakAt] = entries[breakAt - 1];
        var f = new byte[(entries[blocks] + 2047) / 2048 * 2048];
        "ZISO"u8.CopyTo(f);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(4), 24);
        BinaryPrimitives.WriteUInt64LittleEndian(f.AsSpan(8), (ulong)blocks * 2048);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(16), 2048);
        f[20] = 1;
        for (int i = 0; i <= blocks; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(24 + 4 * i), (uint)entries[i] | (i == 1 ? 0x80000000u : 0u));
        ZeroBlock.CopyTo(f, (int)dataStart);
        Pattern().CopyTo(f, (int)entries[1]);
        return f;
    }

    [Fact]
    public void Open_and_first_sectors_do_not_read_the_whole_index()
    {
        var counting = new CountingStream(new MemoryStream(BuildBigIndex()));
        using var s = new ZsoReadStream(counting, false);
        Assert.Equal(512L * 1024 * 2048, s.Length);
        var buf = new byte[4096];
        s.ReadExactly(buf);
        Assert.All(buf.Take(2048), b => Assert.Equal(0, b));
        Assert.Equal(Pattern(), buf.Skip(2048).ToArray());
        Assert.True(counting.BytesRead < 64 * 1024, $"leu {counting.BytesRead} bytes");
    }

    [Fact]
    public void Corrupt_entry_in_a_far_window_fails_when_that_block_is_read()
    {
        using var s = new ZsoReadStream(new MemoryStream(BuildBigIndex(breakAt: 300_000)), false);
        var buf = new byte[2048];
        s.ReadExactly(buf); // the start still reads fine
        s.Position = 299_999L * 2048;
        Assert.Throws<InvalidZsoException>(() => s.ReadExactly(buf));
    }

    [Fact]
    public void Real_file_opened_through_GameSource_reads_little_of_the_big_index()
    {
        var path = Path.Combine(Path.GetTempPath(), "ps2kit-bigidx-" + Guid.NewGuid().ToString("N") + ".zso");
        try
        {
            File.WriteAllBytes(path, BuildBigIndex());
            CountingStream? counting = null;
            using var s = PS2Kit.Core.Games.GameSource.OpenIso(path, f => counting = new CountingStream(f));
            var buf = new byte[4096];
            s.ReadExactly(buf);
            Assert.Equal(Pattern(), buf.Skip(2048).ToArray());
            // The OS-level refill size is the FileStream buffer (not visible through a wrapper): it must stay small,
            // because open + header + last entry + window + ISO9660 sectors each seek and refill it.
            Assert.True(PS2Kit.Core.Games.GameSource.ZsoBufferSize <= 64 * 1024);
            // The index is 2 MiB; the whole open + first read must stay far below that.
            Assert.True(counting!.BytesRead < 128 * 1024, $"leu {counting.BytesRead} bytes");
        }
        finally { File.Delete(path); }
    }
}
