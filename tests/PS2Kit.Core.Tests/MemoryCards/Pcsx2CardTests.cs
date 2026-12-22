using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>
/// The error-correcting code of a PS2 card page and the PCSX2 file (528-byte pages). The checks use this file's own ECC, written
/// bit by bit from the formula of the design, not <see cref="McEcc"/>.
/// </summary>
public sealed class Pcsx2CardTests
{
    /// <summary>The formula of the design, one bit at a time.</summary>
    private static byte[] HandEcc(ReadOnlySpan<byte> data)
    {
        int c = 0x77, l0 = 0x7F, l1 = 0x7F;
        int[] lowMasks = [0x55, 0x33, 0x0F], highMasks = [0xAA, 0xCC, 0xF0];
        for (int i = 0; i < 128; i++)
        {
            int b = data[i];
            for (int k = 0; k < 3; k++)
            {
                if (Bits(b & lowMasks[k]) % 2 == 1) c ^= 1 << k;
                if (Bits(b & highMasks[k]) % 2 == 1) c ^= 1 << (k + 4);
            }
            if (Bits(b) % 2 == 1)
            {
                l0 ^= ~i;
                l1 ^= i;
            }
        }
        return [(byte)c, (byte)(l0 & 0x7F), (byte)(l1 & 0x7F)];
    }

    private static int Bits(int v)
    {
        int n = 0;
        for (; v != 0; v >>= 1) n += v & 1;
        return n;
    }

    /// <summary>A PCSX2 file made by the test: each page followed by 12 bytes of hand-made ECC and 4 zeros (0xFF for an erased page).</summary>
    private static byte[] HandPcsx2(byte[] opl)
    {
        var pages = opl.Length / 512;
        var raw = new byte[pages * 528];
        for (int p = 0; p < pages; p++)
        {
            var page = opl.AsSpan(p * 512, 512);
            page.CopyTo(raw.AsSpan(p * 528));
            var spare = raw.AsSpan(p * 528 + 512, 16);
            if (!page.ContainsAnyExcept((byte)0xFF)) { spare.Fill(0xFF); continue; }
            for (int k = 0; k < 4; k++) HandEcc(page.Slice(k * 128, 128)).CopyTo(spare[(k * 3)..]);
        }
        return raw;
    }

    private static async Task<CardBuilder> Card(int mb = 8)
    {
        var b = await CardBuilder.NewAsync(mb);
        b.AddSave("BASLUS-20312JOGO", [("icon.sys", CardBuilder.Icon("Jogo", "Um")), ("dados", CardBuilder.Data(9000, 3))], CardBuilder.Made);
        b.AddSave("BESLES-50000OUTRO", [("x", CardBuilder.Data(2000, 4))], CardBuilder.Made);
        return b;
    }

    public static TheoryData<byte[], byte[]> Vectors()
    {
        var zero = new byte[128];
        var ff = Enumerable.Repeat((byte)0xFF, 128).ToArray();
        var b0 = new byte[128]; b0[0] = 0x01;
        var b5 = new byte[128]; b5[5] = 0x80;
        return new TheoryData<byte[], byte[]>
        {
            { zero, [0x77, 0x7F, 0x7F] },
            { ff, [0x77, 0x7F, 0x7F] },
            { b0, [0x70, 0x00, 0x7F] },
            { b5, [0x07, 0x05, 0x7A] },
        };
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void Hand_made_vectors(byte[] data, byte[] expected)
    {
        var ecc = new byte[3];
        McEcc.Compute(data, ecc);
        Assert.Equal(expected, ecc);
        Assert.Equal(expected, HandEcc(data));   // the test's own formula agrees with the table too
    }

    [Fact]
    public void Random_pages_agree_with_the_hand_formula()
    {
        var random = new Random(17);
        for (int n = 0; n < 200; n++)
        {
            var page = new byte[512];
            random.NextBytes(page);
            var spare = new byte[16];
            McEcc.WriteSpare(page, spare);
            for (int k = 0; k < 4; k++) Assert.Equal(HandEcc(page.AsSpan(k * 128, 128)), spare[(k * 3)..(k * 3 + 3)]);
            Assert.Equal(new byte[4], spare[12..]);
            Assert.True(McEcc.Matches(page, spare));
        }
    }

    [Fact]
    public void Erased_page_matches_its_erased_spare()
    {
        var page = Enumerable.Repeat((byte)0xFF, 512).ToArray();
        var spare = new byte[16];
        McEcc.WriteSpare(page, spare);
        Assert.All(spare, b => Assert.Equal(0xFF, b));
        Assert.True(McEcc.Matches(page, spare));
    }

    [Fact]
    public void One_changed_bit_does_not_match()
    {
        var page = CardBuilder.Data(512, 8);
        var spare = new byte[16];
        McEcc.WriteSpare(page, spare);
        for (int bit = 0; bit < 512 * 8; bit += 37)
        {
            page[bit / 8] ^= (byte)(1 << (bit % 8));
            Assert.False(McEcc.Matches(page, spare));
            page[bit / 8] ^= (byte)(1 << (bit % 8));
        }
        Assert.True(McEcc.Matches(page, spare));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public async Task Round_trip_is_identical(int mb)
    {
        var opl = (await Card(mb)).Bytes;

        var pcsx2 = Pcsx2Card.FromOpl(McCard.Open(opl));

        Assert.Equal(mb * 1024L * 1056, pcsx2.Length);
        Assert.Equal(HandPcsx2(opl), pcsx2);
        Assert.Equal(opl, Pcsx2Card.ToOpl(pcsx2));
    }

    [Fact]
    public async Task Thirty_three_mb_file_is_a_32_mb_card()
    {
        var pcsx2 = HandPcsx2((await Card(32)).Bytes);
        Assert.Equal(33 * 1024 * 1024, pcsx2.Length);

        var opl = Pcsx2Card.ToOpl(pcsx2);

        Assert.Equal(32 * 1024 * 1024, opl.Length);
        Assert.Equal(32, McCard.Open(opl).SizeMb);
    }

    [Fact]
    public async Task Pcsx2_mark_on_page_1_is_accepted_and_removed()
    {
        var opl = (await Card()).Bytes;
        var pcsx2 = HandPcsx2(opl);
        for (int i = 0; i < 8; i++) pcsx2[0x210 + i] = (byte)(0x10 + i);   // without fixing the ECC of page 1, as PCSX2 does

        var back = Pcsx2Card.ToOpl(pcsx2);

        Assert.All(back.AsSpan(512, 512).ToArray(), b => Assert.Equal(0xFF, b));
        Assert.Equal(opl, back);
    }

    [Fact]
    public async Task Bad_ecc_in_a_used_page_is_refused()
    {
        var b = await Card();
        var dataPage = b.Abs(b.FileCluster("BASLUS-20312JOGO", "dados")) / 512;
        var fatPage = b.Abs(9) / 512;
        foreach (var page in new[] { 0, fatPage, dataPage })
        {
            var pcsx2 = HandPcsx2(b.Bytes);
            pcsx2[page * 528 + 100] ^= 0x04;   // the data changed, the ECC did not
            var e = Assert.Throws<MemoryCardException>(() => Pcsx2Card.ToOpl(pcsx2));
            Assert.Equal(MemoryCardProblem.BadChecksum, e.Problem);
        }
    }

    [Fact]
    public async Task Bad_ecc_in_a_free_page_is_ignored()
    {
        var b = await Card();
        var pcsx2 = HandPcsx2(b.Bytes);
        var freePage = b.Abs(4000) / 512;
        pcsx2[freePage * 528 + 512] ^= 0x01;

        Assert.Equal(b.Bytes, Pcsx2Card.ToOpl(pcsx2));
    }

    [Fact]
    public async Task File_without_ecc_is_accepted()
    {
        var opl = (await Card()).Bytes;
        Assert.Equal(opl, Pcsx2Card.ToOpl((byte[])opl.Clone()));
    }

    [Fact]
    public void New_pcsx2_card_is_not_formatted()
    {
        var fresh = Enumerable.Repeat((byte)0xFF, 8_650_752).ToArray();
        Assert.Equal(MemoryCardProblem.NotFormatted, Assert.Throws<MemoryCardException>(() => Pcsx2Card.ToOpl(fresh)).Problem);
    }

    [Fact]
    public async Task Wrong_length_is_refused()
    {
        var opl = (await Card()).Bytes;
        Assert.Equal(MemoryCardProblem.SizeMismatch, Assert.Throws<MemoryCardException>(() => Pcsx2Card.ToOpl(opl[..^512])).Problem);
        Assert.Equal(MemoryCardProblem.SizeMismatch, Assert.Throws<MemoryCardException>(() => Pcsx2Card.ToOpl(HandPcsx2(opl)[..^528])).Problem);
    }

    [Fact]
    public async Task Damaged_or_interrupted_card_is_not_converted()
    {
        var damaged = await Card();
        damaged.SetFat(damaged.FileCluster("BASLUS-20312JOGO", "dados"), 0x7FFFFFFF);
        Assert.Equal(MemoryCardProblem.HasDamagedSaves, Assert.Throws<MemoryCardException>(() => Pcsx2Card.ToOpl(HandPcsx2(damaged.Bytes))).Problem);
        Assert.Equal(MemoryCardProblem.HasDamagedSaves, Assert.Throws<MemoryCardException>(() => Pcsx2Card.FromOpl(McCard.Open(damaged.Bytes))).Problem);

        var stopped = await Card();
        stopped.SetU32(1022 * 16 * 512, 5);
        Assert.Equal(MemoryCardProblem.InterruptedWrite, Assert.Throws<MemoryCardException>(() => Pcsx2Card.ToOpl(HandPcsx2(stopped.Bytes))).Problem);
        Assert.Equal(MemoryCardProblem.InterruptedWrite, Assert.Throws<MemoryCardException>(() => Pcsx2Card.FromOpl(McCard.Open(stopped.Bytes))).Problem);
    }

    [Fact]
    public void Ps1_card_of_128_kb_is_said_to_be_a_ps1_card()
    {
        var ps1 = new byte[128 * 1024];
        ps1[0] = (byte)'M';
        ps1[1] = (byte)'C';
        Assert.Equal(MemoryCardProblem.Ps1Card, Assert.Throws<MemoryCardException>(() => Pcsx2Card.ToOpl(ps1)).Problem);
    }
}
