using System.Text;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Tests.Zso;

public sealed class Lz4BlockTests
{
    // Monta uma sequência LZ4 à mão: token, tamanho extra, literais, offset e tamanho extra do match.
    private static void Seq(List<byte> o, byte[] lits, int offset, int matchLen)
    {
        int l = lits.Length, m = matchLen - 4;
        o.Add((byte)((Math.Min(l, 15) << 4) | Math.Min(m, 15)));
        Extra(o, l);
        o.AddRange(lits);
        o.Add((byte)(offset & 0xFF));
        o.Add((byte)(offset >> 8));
        Extra(o, m);
    }

    private static void Extra(List<byte> o, int v)
    {
        if (v < 15) return;
        v -= 15;
        while (v >= 255) { o.Add(255); v -= 255; }
        o.Add((byte)v);
    }

    // Última sequência: só literais.
    private static void Last(List<byte> o, byte[] lits)
    {
        o.Add((byte)(Math.Min(lits.Length, 15) << 4));
        Extra(o, lits.Length);
        o.AddRange(lits);
    }

    private static byte[] Block(int firstLits, int offset, int matchLen, int lastLits)
    {
        var o = new List<byte>();
        Seq(o, new byte[firstLits], offset, matchLen);
        Last(o, new byte[lastLits]);
        return o.ToArray();
    }

    [Fact]
    public void Handmade_block_of_zeros_decodes()
    {
        // 1 literal 0x00, match offset 1 de 2042 bytes, 5 literais finais = 2048 zeros
        byte[] block = [0x1F, 0x00, 0x01, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xEE, 0x50, 0, 0, 0, 0, 0];
        var outp = new byte[2048];
        outp.AsSpan().Fill(0x77);
        Assert.True(Lz4Block.TryDecompress(block, outp, out var used));
        Assert.Equal(18, used);
        Assert.All(outp, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Trailing_padding_is_ignored()
    {
        byte[] block = [0x1F, 0x00, 0x01, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xEE, 0x50, 0, 0, 0, 0, 0,
                        0, 0, 0, 0, 0, 0];
        var outp = new byte[2048];
        Assert.True(Lz4Block.TryDecompress(block, outp, out var used));
        Assert.Equal(18, used);
    }

    private static byte[] Make(string kind)
    {
        var d = new byte[2048];
        switch (kind)
        {
            case "zeros": break;
            case "random": new Random(1).NextBytes(d); break;
            case "text":
                var t = Encoding.ASCII.GetBytes("The quick brown fox jumps over the lazy dog. ");
                for (int i = 0; i < d.Length; i++) d[i] = t[i % t.Length];
                break;
            case "repeat":
                for (int i = 0; i < d.Length; i++) d[i] = (byte)(i % 7);
                break;
            case "mixed":
                var r = new Random(2);
                for (int i = 0; i < d.Length; i++) d[i] = (i / 256) % 2 == 0 ? (byte)(i % 13) : (byte)r.Next(256);
                break;
        }
        return d;
    }

    [Theory]
    [InlineData("zeros")]
    [InlineData("random")]
    [InlineData("text")]
    [InlineData("repeat")]
    [InlineData("mixed")]
    public void Round_trip(string kind)
    {
        var src = Make(kind);
        var dst = new byte[2047];
        int n = Lz4Block.Compress(src, dst);
        if (n == 0) return;
        Assert.InRange(n, 1, 2047);
        var back = new byte[2048];
        Assert.True(Lz4Block.TryDecompress(dst.AsSpan(0, n), back, out var used));
        Assert.Equal(n, used);
        Assert.Equal(src, back);
    }

    [Theory]
    [InlineData("zeros")]
    [InlineData("text")]
    [InlineData("repeat")]
    public void Compressible_kinds_do_compress(string kind)
    {
        Assert.True(Lz4Block.Compress(Make(kind), new byte[2047]) > 0);
    }

    [Fact]
    public void Round_trip_with_padding_after_block()
    {
        var src = Make("text");
        var dst = new byte[2047];
        int n = Lz4Block.Compress(src, dst);
        var padded = new byte[n + 9];
        dst.AsSpan(0, n).CopyTo(padded);
        var back = new byte[2048];
        Assert.True(Lz4Block.TryDecompress(padded, back, out var used));
        Assert.Equal(n, used);
        Assert.Equal(src, back);
    }

    [Fact]
    public void Zeros_compress_to_small_block()
    {
        int n = Lz4Block.Compress(new byte[2048], new byte[2047]);
        Assert.InRange(n, 1, 63);
    }

    [Fact]
    public void Random_data_does_not_fit()
    {
        var d = new byte[2048];
        new Random(1).NextBytes(d);
        Assert.Equal(0, Lz4Block.Compress(d, new byte[2047]));
    }

    [Fact]
    public void Tiny_input_is_not_compressed()
    {
        Assert.Equal(0, Lz4Block.Compress(new byte[12], new byte[100]));
    }

    [Fact]
    public void Smallest_compressible_input_respects_end_rules()
    {
        var src = new byte[13 + 40];
        var dst = new byte[200];
        int n = Lz4Block.Compress(src, dst);
        Assert.True(n > 0);
        var back = new byte[src.Length];
        Assert.True(Lz4Block.TryDecompress(dst.AsSpan(0, n), back, out _));
        Assert.Equal(src, back);
    }

    [Fact]
    public void Rejects_offset_zero()
    {
        Assert.False(Lz4Block.TryDecompress(Block(1, 0, 2042, 5), new byte[2048], out _));
    }

    [Fact]
    public void Rejects_offset_before_start()
    {
        Assert.False(Lz4Block.TryDecompress(Block(1, 2, 2042, 5), new byte[2048], out _));
    }

    [Fact]
    public void Accepts_well_formed_control_block()
    {
        Assert.True(Lz4Block.TryDecompress(Block(1, 1, 2042, 5), new byte[2048], out _));
    }

    [Fact]
    public void Rejects_short_output()
    {
        Assert.False(Lz4Block.TryDecompress(Block(1, 1, 2041, 5), new byte[2048], out _));
    }

    [Fact]
    public void Rejects_output_overrun()
    {
        Assert.False(Lz4Block.TryDecompress(Block(1, 1, 2043, 5), new byte[2048], out _));
    }

    [Fact]
    public void Rejects_match_into_last_five_bytes()
    {
        Assert.False(Lz4Block.TryDecompress(Block(1, 1, 2047, 0), new byte[2048], out _));
    }

    [Fact]
    public void Rejects_match_starting_too_close_to_end()
    {
        // match começa em 2037 (> 2048 - 12) e termina em 2041; sobram 7 literais
        Assert.False(Lz4Block.TryDecompress(Block(2037, 1, 4, 7), new byte[2048], out _));
        // o mesmo com início em 2036 é aceito
        Assert.True(Lz4Block.TryDecompress(Block(2036, 1, 4, 8), new byte[2048], out _));
    }

    [Fact]
    public void Rejects_truncated_input()
    {
        var o = new List<byte>();
        Seq(o, new byte[1], 1, 2042);
        o.Add(0x50);
        o.AddRange(new byte[3]); // faltam 2 literais
        Assert.False(Lz4Block.TryDecompress(o.ToArray(), new byte[2048], out _));
    }

    [Fact]
    public void Rejects_truncated_offset_and_empty_input()
    {
        Assert.False(Lz4Block.TryDecompress([0x1F, 0x00, 0x01], new byte[2048], out _));
        Assert.False(Lz4Block.TryDecompress([], new byte[2048], out _));
    }

    [Fact]
    public void Rejects_literal_overrun()
    {
        var o = new List<byte>();
        Last(o, new byte[2049]);
        Assert.False(Lz4Block.TryDecompress(o.ToArray(), new byte[2048], out _));
    }
}
