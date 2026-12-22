using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

public sealed class UlSetTests : IDisposable
{
    private readonly UlSample _s = new();

    public void Dispose() => _s.Dispose();

    private UlPartSet OnlySet() => Assert.Single(UlPartScanner.Scan(_s.Root));

    [Fact]
    public void Part_names_are_parsed_in_any_letter_case()
    {
        Assert.True(UlCfgFile.TryParsePartName("UL.30c76171.slus_203.12.0A", out var crc, out var code, out var index));
        Assert.Equal(0x30C76171u, crc);
        Assert.Equal("SLUS_203.12", code.Value);
        Assert.Equal(10, index);
    }

    [Theory]
    [InlineData("ul.cfg")]
    [InlineData("ul.cfg.tmp")]
    [InlineData("ul.30C76171.SLUS_203.12.00.part")]
    [InlineData("ul.XYZ.SLUS_203.12.00")]
    [InlineData("..\\ul.30C76171.SLUS_203.12.00")]
    [InlineData("C:\\ul.30C76171.SLUS_203.12.00")]
    [InlineData("ul.30C76171.SLUS-20312.00")]
    public void Other_names_are_not_parts(string name) =>
        Assert.False(UlCfgFile.TryParsePartName(name, out _, out _, out _));

    [Fact]
    public async Task Scan_groups_by_crc_and_code_not_only_by_code()
    {
        await _s.PutAsync("SLUS_203.12", "Alpha");
        var other = Path.Combine(_s.Dir, "other");
        Directory.CreateDirectory(other);
        var e2 = await _s.PutAsync("SLUS_203.12", "Beta", root: other);
        for (int i = 0; i < e2.Parts; i++)
            File.Copy(Path.Combine(other, e2.PartFileName(i)), Path.Combine(_s.Root, e2.PartFileName(i)));

        var sets = UlPartScanner.Scan(_s.Root);

        Assert.Equal(2, sets.Count);
        Assert.All(sets, s => Assert.Equal("SLUS_203.12", s.Code.Value));
        Assert.Contains(sets, s => s.NameCrc == UsbaCrc32.Compute("Alpha"));
        Assert.Contains(sets, s => s.NameCrc == UsbaCrc32.Compute("Beta"));
    }

    [Fact]
    public void Parts_are_ordered_by_hex_number()
    {
        foreach (var n in new[] { "0b", "09", "0a" })
            File.WriteAllBytes(Path.Combine(_s.Root, "ul.0000ABCD.SLUS_200.00." + n), [1]);
        File.WriteAllBytes(Path.Combine(_s.Root, "ul.cfg.tmp"), [1]);

        var set = OnlySet();

        Assert.Equal([9, 10, 11], set.Parts.Select(p => p.Index));
        Assert.Equal(3, set.TotalBytes);
    }

    [Fact]
    public async Task Stream_reads_across_the_border_of_two_parts()
    {
        var iso = _s.NewIso("SLUS_203.12");
        var whole = File.ReadAllBytes(iso);
        await _s.PutAsync("SLUS_203.12", "Alpha");
        var set = OnlySet();

        using var stream = new UlPartsStream(set.Parts);
        Assert.Equal(whole.Length, stream.Length);
        stream.Seek(UlSample.Part - 5, SeekOrigin.Begin);
        var ten = new byte[10];
        stream.ReadExactly(ten);
        Assert.Equal(whole.AsSpan((int)UlSample.Part - 5, 10).ToArray(), ten);

        stream.Seek(-10, SeekOrigin.Current);
        stream.ReadExactly(ten);
        Assert.Equal(whole.AsSpan((int)UlSample.Part - 5, 10).ToArray(), ten);

        stream.Seek(-4, SeekOrigin.End);
        var four = new byte[4];
        stream.ReadExactly(four);
        Assert.Equal(whole.AsSpan(whole.Length - 4).ToArray(), four);
        Assert.Equal(0, stream.Read(four));

        stream.Position = 0;
        using var all = new MemoryStream();
        await stream.CopyToAsync(all);
        Assert.Equal(whole, all.ToArray());
    }

    [Fact]
    public async Task Whole_set_is_fine_and_gives_the_disc_code()
    {
        await _s.PutAsync("SLUS_203.12", "Alpha");

        var r = UlSetInspector.Inspect(OnlySet(), UlSample.Limits);

        Assert.Equal(UlSetProblem.None, r.Problem);
        Assert.Null(r.Text);
        Assert.Equal("SLUS_203.12", r.DiscCode!.Value.Value);
        Assert.Equal(DiscMedia.CD, r.Media);
    }

    [Fact]
    public async Task Gap_in_the_middle_is_missing_parts()
    {
        var e = await _s.PutAsync("SLUS_203.12", "Alpha");
        File.Delete(_s.PartPath(e, 1));

        var r = UlSetInspector.Inspect(OnlySet(), UlSample.Limits);

        Assert.Equal(UlSetProblem.MissingParts, r.Problem);
        Assert.Contains("Falta a parte 2", r.Text);
    }

    [Fact]
    public async Task Missing_first_part_is_missing_parts()
    {
        var e = await _s.PutAsync("SLUS_203.12", "Alpha");
        File.Delete(_s.PartPath(e, 0));

        var r = UlSetInspector.Inspect(OnlySet(), UlSample.Limits);

        Assert.Equal(UlSetProblem.MissingParts, r.Problem);
        Assert.Contains("Falta a parte 1", r.Text);
    }

    [Fact]
    public async Task Missing_last_part_is_found_by_the_size_of_the_disc()
    {
        var e = await _s.PutAsync("SLUS_203.12", "Alpha");
        File.Delete(_s.PartPath(e, 2));   // two full parts are left: the numbering looks whole

        var r = UlSetInspector.Inspect(OnlySet(), UlSample.Limits);

        Assert.Equal(UlSetProblem.MissingEnd, r.Problem);
        Assert.Contains("Falta o fim do jogo", r.Text);
    }

    [Fact]
    public async Task Short_part_in_the_middle_is_wrong_size()
    {
        var e = await _s.PutAsync("SLUS_203.12", "Alpha");
        using (var f = new FileStream(_s.PartPath(e, 0), FileMode.Open)) f.SetLength(UlSample.Part - 1);

        var r = UlSetInspector.Inspect(OnlySet(), UlSample.Limits);

        Assert.Equal(UlSetProblem.WrongSize, r.Problem);
        Assert.Contains("Parte 1 com tamanho errado", r.Text);
    }

    [Fact]
    public async Task Empty_last_part_is_wrong_size()
    {
        var e = await _s.PutAsync("SLUS_203.12", "Alpha");
        using (var f = new FileStream(_s.PartPath(e, 2), FileMode.Open)) f.SetLength(0);

        var r = UlSetInspector.Inspect(OnlySet(), UlSample.Limits);

        Assert.Equal(UlSetProblem.WrongSize, r.Problem);
        Assert.Contains("Parte 3 com tamanho errado", r.Text);
    }

    [Fact]
    public async Task Short_last_part_is_only_trimmed()
    {
        var e = await _s.PutAsync("SLUS_203.12", "Alpha");
        var last = _s.PartPath(e, 2);
        using (var f = new FileStream(last, FileMode.Open)) f.SetLength(f.Length - 2048);

        var r = UlSetInspector.Inspect(OnlySet(), UlSample.Limits);

        Assert.Equal(UlSetProblem.None, r.Problem);
        Assert.Equal("SLUS_203.12", r.DiscCode!.Value.Value);
    }

    [Fact]
    public void Set_that_is_not_a_ps2_disc_is_unreadable()
    {
        File.WriteAllBytes(Path.Combine(_s.Root, "ul.0000ABCD.SLUS_200.00.00"), new byte[40_000]);

        var r = UlSetInspector.Inspect(OnlySet(), UlSample.Limits);

        Assert.Equal(UlSetProblem.Unreadable, r.Problem);
        Assert.Contains("Não consegui ler o disco", r.Text);
    }

    [Fact]
    public void Disc_without_boot2_is_unreadable()
    {
        var iso = new TestIso.TestIsoBuilder().AddRootFile("SYSTEM.CNF", "VER = 1.00\r\n"u8.ToArray()).Build(Path.Combine(_s.Dir, "src"));
        File.Copy(iso, Path.Combine(_s.Root, "ul.0000ABCD.SLUS_200.00.00"));

        var r = UlSetInspector.Inspect(OnlySet(), new UlLimits(4 * 1024 * 1024));

        Assert.Equal(UlSetProblem.Unreadable, r.Problem);
    }

    [Fact]
    public void Two_hundred_and_fifty_six_parts_are_too_many()
    {
        var parts = Enumerable.Range(0, 256).Select(i => new UlPart(i, Path.Combine(_s.Root, "nada" + i), 1)).ToList();
        var set = new UlPartSet(1, new GameCode("SLUS_200.00"), parts);

        var r = UlSetInspector.Inspect(set, new UlLimits(1));

        Assert.Equal(UlSetProblem.TooMany, r.Problem);
        Assert.Contains("mais de 255 partes", r.Text);
    }

    [Fact]
    public async Task Media_follows_the_total_size()
    {
        await _s.PutAsync("SLUS_203.12", "Alpha");

        var r = UlSetInspector.Inspect(OnlySet(), new UlLimits(UlSample.Part, CdMaxBytes: 1000));

        Assert.Equal(DiscMedia.DVD, r.Media);
    }

    [Fact]
    public void Cd_limit_is_the_one_of_the_rest_of_the_program() =>
        Assert.Equal(734_003_200, DiscInspector.CdMaxBytes);
}
