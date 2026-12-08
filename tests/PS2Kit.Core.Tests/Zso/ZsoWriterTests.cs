using System.Buffers.Binary;
using System.Security.Cryptography;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Tests.Zso;

public sealed class ZsoWriterTests
{
    // 8 blocks: 0-3 zeros, 4-5 random, 6 text, 7 zeros.
    internal static byte[] SyntheticIso()
    {
        var iso = new byte[8 * 2048];
        new Random(1234).NextBytes(iso.AsSpan(4 * 2048, 2 * 2048));
        var text = "PS2 Kit test block. "u8;
        for (int i = 0; i < 2048; i++) iso[6 * 2048 + i] = text[i % text.Length];
        return iso;
    }

    private static async Task<(byte[] zso, ZsoWriteResult res)> Write(byte[] iso, long max = 4_294_967_295L)
    {
        using var input = new MemoryStream(iso);
        using var output = new MemoryStream();
        var res = await ZsoWriter.WriteAsync(input, output, max, null, CancellationToken.None);
        return (output.ToArray(), res);
    }

    private static uint[] Index(byte[] zso, int count)
    {
        var r = new uint[count];
        for (int i = 0; i < count; i++) r[i] = BinaryPrimitives.ReadUInt32LittleEndian(zso.AsSpan(24 + 4 * i));
        return r;
    }

    [Fact]
    public async Task Header_is_exact()
    {
        var iso = SyntheticIso();
        var (zso, _) = await Write(iso);
        Assert.Equal("ZISO"u8.ToArray(), zso[..4]);
        Assert.Equal(24u, BinaryPrimitives.ReadUInt32LittleEndian(zso.AsSpan(4)));
        Assert.Equal((ulong)iso.Length, BinaryPrimitives.ReadUInt64LittleEndian(zso.AsSpan(8)));
        Assert.Equal(2048u, BinaryPrimitives.ReadUInt32LittleEndian(zso.AsSpan(16)));
        Assert.Equal(1, zso[20]);
        Assert.Equal(0, zso[21]);
        Assert.Equal(0, zso[22]);
        Assert.Equal(0, zso[23]);
    }

    [Fact]
    public async Task Index_marks_raw_blocks_and_grows()
    {
        var (zso, _) = await Write(SyntheticIso());
        var idx = Index(zso, 9);
        for (int i = 0; i < 8; i++)
        {
            bool raw = (idx[i] & 0x80000000u) != 0;
            Assert.Equal(i is 4 or 5, raw);
            if (raw) Assert.Equal(2048u, (idx[i + 1] & 0x7FFFFFFFu) - (idx[i] & 0x7FFFFFFFu));
            Assert.True((idx[i + 1] & 0x7FFFFFFFu) > (idx[i] & 0x7FFFFFFFu));
        }
        Assert.Equal(0u, idx[8] & 0x80000000u);
        Assert.True(idx[8] <= zso.Length);
        // Last entry is the end of the data: only zero padding (less than one sector) follows it.
        Assert.True(zso.Length - idx[8] < 2048);
        Assert.All(zso.Skip((int)idx[8]), b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task First_block_starts_after_index()
    {
        var (zso, _) = await Write(SyntheticIso());
        Assert.Equal(24u + 9 * 4, BinaryPrimitives.ReadUInt32LittleEndian(zso.AsSpan(24)) & 0x7FFFFFFFu);
    }

    [Fact]
    public async Task File_is_padded_to_2048()
    {
        var (zso, res) = await Write(SyntheticIso());
        var idx = Index(zso, 9);
        Assert.Equal(0, zso.Length % 2048);
        Assert.True(zso.Length >= (idx[8] & 0x7FFFFFFFu));
        Assert.Equal(zso.Length, res.FileBytes);
    }

    [Fact]
    public async Task Round_trip_keeps_md5()
    {
        var iso = SyntheticIso();
        var (zso, res) = await Write(iso);
        using var r = new ZsoReadStream(new MemoryStream(zso), false);
        Assert.Equal(iso.Length, r.Length);
        var back = new byte[iso.Length];
        r.ReadExactly(back);
        Assert.Equal(iso, back);
        Assert.Equal(Convert.ToHexString(MD5.HashData(iso)).ToLowerInvariant(), res.IsoMd5);
        Assert.Equal(iso.Length, res.IsoBytes);
    }

    [Fact]
    public async Task Round_trip_many_blocks_across_batches()
    {
        var iso = new byte[600 * 2048];
        var rnd = new Random(7);
        for (int b = 0; b < 600; b++)
        {
            var s = iso.AsSpan(b * 2048, 2048);
            if (b % 3 == 0) rnd.NextBytes(s);
            else for (int i = 0; i < 2048; i++) s[i] = (byte)((i / 7) % (b % 5 + 2));
        }
        var (zso, res) = await Write(iso);
        using var r = new ZsoReadStream(new MemoryStream(zso), false);
        var back = new byte[iso.Length];
        r.ReadExactly(back);
        Assert.Equal(iso, back);
        Assert.Equal(Convert.ToHexString(MD5.HashData(iso)).ToLowerInvariant(), res.IsoMd5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Forced_align_lays_out_blocks_on_unit_boundaries(int align)
    {
        var iso = SyntheticIso();
        int unit = 1 << align;
        using var input = new MemoryStream(iso);
        using var output = new MemoryStream();
        var res = await ZsoWriter.WriteAsync(input, output, 4_294_967_295L, null, CancellationToken.None, align);
        var zso = output.ToArray();

        Assert.Equal(align, zso[21]);
        var idx = Index(zso, 9);
        long Pos(int i) => (long)(idx[i] & 0x7FFFFFFFu) << align;
        long dataStart = (24 + 9 * 4 + unit - 1) / unit * unit;
        Assert.Equal(dataStart, Pos(0));
        bool sawCompressed = false;
        for (int i = 0; i < 8; i++)
        {
            bool raw = (idx[i] & 0x80000000u) != 0;
            Assert.Equal(i is 4 or 5, raw);
            Assert.Equal(0, Pos(i) % unit);
            long span = Pos(i + 1) - Pos(i);
            if (raw) Assert.Equal(2048, span);
            else
            {
                sawCompressed = true;
                Assert.InRange(span, 1, 2047);
                // Compressed block plus zero padding up to the next block start.
                Assert.Equal(0, span % unit);
                int len = (int)span;
                while (len > 0 && zso[(int)Pos(i) + len - 1] == 0) len--;
                Assert.True(len > 0);
            }
        }
        Assert.True(sawCompressed);
        // Last entry is the exact end of data (no bit 31); only zero padding follows it.
        Assert.Equal(0u, idx[8] & 0x80000000u);
        long end = Pos(8);
        Assert.Equal(0, end % unit);
        Assert.Equal(0, zso.Length % 2048);
        Assert.Equal(zso.Length, res.FileBytes);
        Assert.True(zso.Length - end < 2048);
        Assert.All(zso.Skip((int)end), b => Assert.Equal(0, b));

        using var r = new ZsoReadStream(new MemoryStream(zso), false);
        var back = new byte[iso.Length];
        r.ReadExactly(back);
        Assert.Equal(iso, back);
        Assert.Equal(Convert.ToHexString(MD5.HashData(iso)).ToLowerInvariant(), res.IsoMd5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Forced_align_stops_at_max_size(int align)
    {
        var iso = new byte[8 * 2048];
        new Random(5).NextBytes(iso);
        using var input = new MemoryStream(iso);
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<ZsoTooLargeException>(() =>
            ZsoWriter.WriteAsync(input, output, 4096, null, CancellationToken.None, align));
    }

    [Fact]
    public async Task Stops_at_max_size()
    {
        var iso = new byte[8 * 2048];
        new Random(5).NextBytes(iso);
        using var input = new MemoryStream(iso);
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<ZsoTooLargeException>(() =>
            ZsoWriter.WriteAsync(input, output, 4096, null, CancellationToken.None));
    }

    [Fact]
    public async Task Rejects_iso_not_multiple_of_2048()
    {
        using var input = new MemoryStream(new byte[2049]);
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ZsoWriter.WriteAsync(input, output, 4_294_967_295L, null, CancellationToken.None));
    }

    [Fact]
    public async Task Cancel_throws()
    {
        using var input = new MemoryStream(SyntheticIso());
        using var output = new MemoryStream();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ZsoWriter.WriteAsync(input, output, 4_294_967_295L, null, cts.Token));
    }

    [Fact]
    public async Task Progress_reports_iso_bytes()
    {
        var iso = SyntheticIso();
        long last = 0;
        using var input = new MemoryStream(iso);
        using var output = new MemoryStream();
        await ZsoWriter.WriteAsync(input, output, 4_294_967_295L, new SyncProgress(v => last = v), CancellationToken.None);
        Assert.Equal(iso.Length, last);
    }

    private sealed class SyncProgress(Action<long> a) : IProgress<long>
    {
        public void Report(long value) => a(value);
    }

    [Theory]
    [InlineData(1L << 20, 0)]
    [InlineData(2_147_000_000L, 1)]
    [InlineData(4_000_000_000L, 1)]
    [InlineData(4_294_000_000L, 2)]
    [InlineData(8_589_000_000L, 3)]
    public void AlignFor_uses_worst_case(long isoBytes, int align)
        => Assert.Equal(align, ZsoFormat.AlignFor(isoBytes));
}
