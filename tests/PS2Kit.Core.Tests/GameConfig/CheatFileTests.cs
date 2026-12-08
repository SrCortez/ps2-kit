using System.Text;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

public class CheatFileTests
{
    private static Cheat C(string name, params string[] codes) => new(name, codes);

    [Fact]
    public void Parses_names_and_codes()
    {
        var r = CheatFile.Parse("Mastercode\n901F0A18 0C0516F9\nInfinite Health\n201F9A54 000003E7\n2012AB10 00000063\n");
        Assert.Equal(2, r.Cheats.Count);
        Assert.Equal("Mastercode", r.Cheats[0].Name);
        Assert.Equal(["901F0A18 0C0516F9"], r.Cheats[0].Codes);
        Assert.Equal("Infinite Health", r.Cheats[1].Name);
        Assert.Equal(["201F9A54 000003E7", "2012AB10 00000063"], r.Cheats[1].Codes);
        Assert.Equal(0, r.Ignored);
    }

    [Fact]
    public void Codes_with_spaces_anywhere_are_codes()
    {
        var r = CheatFile.Parse("Vida\n10B8 DAFA0000 3f00\n");
        Assert.Equal(["10B8DAFA 00003F00"], r.Cheats.Single().Codes);
    }

    [Fact]
    public void Comment_cuts_anywhere()
    {
        var r = CheatFile.Parse("Vida // x\n10B8DAFA 00003F00 # y\n#tudo\n// nada\n");
        Assert.Equal("Vida", r.Cheats.Single().Name);
        Assert.Single(r.Cheats.Single().Codes);
        Assert.Equal(0, r.Ignored);
    }

    [Fact]
    public void Pasted_site_text_parses_like_opl()
    {
        var text = "\"God of War /ID SLUS_123.45\"\r\n\r\nNome sem codigo\r\n\r\nVida\r\n10B8DAFA 00003F0\r\n10B8DAFA 00003F00\r\n\r\nFim sem codigo\r\n";
        var r = CheatFile.Parse(text);
        // The 15-digit line is a name, so it replaces "Vida" as the name of the code below it.
        Assert.Equal("10B8DAFA 00003F0", r.Cheats.Single().Name);
        Assert.Equal(["10B8DAFA 00003F00"], r.Cheats.Single().Codes);
        // Discarded names: "Nome sem codigo", "Vida" and the trailing "Fim sem codigo". The title line is not a loss
        // (the program writes its own): counting it told "1 linha não virou cheat" for every normal file.
        Assert.Equal(3, r.Ignored);
    }

    [Fact]
    public void Widescreen_file_from_the_web_reports_nothing_lost()
    {
        // Arquivo real (OPL-Widescreen-Cheats, SLUS_215.03), achado no teste de 06/12/2026: o título contava como
        // "1 linha não virou cheat".
        var text = "\"God Hand /ID SLUS_215.03\"\n//ELF CRC 6FB69282\n\nMastercode\n90397d48 00832021\n" +
                   "//903b26b0 0c0ec954 // ALTERNATIVE MASTERCODE\n\n\n//Widescreen hack 16:9\n\n2030b8f0 3c013f9f\n" +
                   "2030b8f4 342149f1\n\n//Font fix\n202af4f8 3c013f2c //3c013f66\n";
        var r = CheatFile.Parse(text);
        Assert.Equal("Mastercode", r.Cheats.Single().Name);
        Assert.Equal(4, r.Cheats.Single().Codes.Count);
        Assert.Equal(0, r.Ignored);
    }

    [Fact]
    public void A_title_with_a_code_under_it_is_still_a_cheat_name()
    {
        var r = CheatFile.Parse("\"Vida\"\n10B8DAFA 00003F00\n");
        Assert.Equal("\"Vida\"", r.Cheats.Single().Name);
        Assert.Equal(0, r.Ignored);
    }

    [Fact]
    public void Writes_master_first_crlf_no_bom()
    {
        var bytes = CheatFile.ToBytes("Jogo # x // y", "SLUS_123.45", [C("Vida", "10B8DAFA 00003F00"), C("Master Code", "901F0A18 0C0516F9")]);
        Assert.NotEqual(0xEF, bytes[0]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Equal("\"Jogo   x   y /ID SLUS_123.45\"\r\nMaster Code\r\n901F0A18 0C0516F9\r\nVida\r\n10B8DAFA 00003F00\r\n", text);
    }

    [Fact]
    public void Round_trip()
    {
        var cheats = new[] { C("Master Code", "901F0A18 0C0516F9"), C("Vida", "10B8DAFA 00003F00", "20000000 00000001") };
        var back = CheatFile.Parse(Encoding.UTF8.GetString(CheatFile.ToBytes("Jogo", "SLUS_123.45", cheats)));
        Assert.Equal(2, back.Cheats.Count);
        Assert.Equal(cheats[0].Codes, back.Cheats[0].Codes);
        Assert.Equal("Vida", back.Cheats[1].Name);
        Assert.Equal(cheats[1].Codes, back.Cheats[1].Codes);
        Assert.Equal(0, back.Ignored);   // the title line is not counted
    }

    [Fact]
    public void Problem_names_the_bad_cheat()
    {
        Assert.Null(CheatFile.Problem([]));
        Assert.Null(CheatFile.Problem([C("A", "10B8DAFA 00003F00"), C("A", "10B8DAFA 00003F00")]));
        var p = CheatFile.Problem([C("A", "10B8DAFA 00003F00"), C("Vida # x", "10B8DAFA 00003F00")]);
        Assert.StartsWith("Cheat 2 (Vida # x): o nome não pode ter # nem //.", p);
        Assert.Contains("Cheat 1 ()", CheatFile.Problem([C("  ", "10B8DAFA 00003F00")])!);
        Assert.Contains("Cheat 1 (A)", CheatFile.Problem([C("A")])!);
        Assert.Contains("Cheat 1 (A)", CheatFile.Problem([C("A", "ZZZZ")])!);
        Assert.Contains("Cheat 1 (", CheatFile.Problem([C(new string('x', 129), "10B8DAFA 00003F00")])!);
        Assert.Null(CheatFile.Problem([C(new string('x', 128), "10B8DAFA 00003F00")]));
        Assert.Null(CheatFile.Problem([C("  " + new string('x', 128) + "  ", "10B8DAFA 00003F00")]));
    }

    [Fact]
    public void Limits_250_cheats_but_more_than_255_code_lines_is_not_a_problem()
    {
        var ok = Enumerable.Range(0, 250).Select(i => C("c" + i, "10B8DAFA 00003F00")).ToList();
        Assert.Null(CheatFile.Problem(ok));
        ok.Add(C("extra", "10B8DAFA 00003F00"));
        Assert.NotNull(CheatFile.Problem(ok));

        var codes = Enumerable.Repeat("10B8DAFA 00003F00", 255).ToArray();
        Assert.Null(CheatFile.Problem([C("a", codes)]));
        Assert.Null(CheatFile.Problem([C("a", codes), C("b", "10B8DAFA 00003F00")]));
    }

    [Theory]
    [InlineData("mastercode", true)]
    [InlineData("  Master   CODE ", true)]
    [InlineData("Enable Code (Must Be On)", true)]
    [InlineData("Vida", false)]
    public void Master_name_variants(string name, bool expected) => Assert.Equal(expected, CheatFile.IsMaster(name));

    [Fact]
    public void Name_that_reads_back_as_a_code_or_has_a_line_break_is_refused()
    {
        var code = "10B8DAFA 00003F00";
        Assert.Contains("parece um código", CheatFile.Problem([C("10B8DAFA00003F00", code)])!);
        Assert.Contains("parece um código", CheatFile.Problem([C("10B8 DAFA 0000 3f00", code)])!);
        Assert.Contains("quebra de linha", CheatFile.Problem([C("Vida" + "\n" + "infinita", code)])!);
        Assert.Contains("quebra de linha", CheatFile.Problem([C("Vida" + "\r" + "infinita", code)])!);
        Assert.Null(CheatFile.Problem([C("10B8DAFA00003F0", code)]));
        Assert.Null(CheatFile.Problem([C("Vida 10B8DAFA00003F00", code)]));
    }
}
