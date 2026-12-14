using System.Text;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

/// <summary>Reading a file of the widescreen collection. Every code here is made up: no cheat of the collection is kept in the repository.</summary>
public sealed class WideCheatFileTests
{
    private const string Glued =
        "\"Jogo Inventado /ID SLES_000.01\"\r\n//ELF CRC=0C881B25\r\nMastercode\r\n90100000 0c040000\r\n\r\n" +
        "//[Widescreen 16:9]\r\n// author: alguem\r\n20100010 3c013f40 //3c013f80\r\n20100014 00000001\r\n\r\n" +
        "//[480p Mode]\r\n20100020 00000050\r\n";

    [Fact]
    public void Codes_glued_to_the_mastercode_become_their_own_cheat()
    {
        var w = WideCheatFile.Read(Glued)!;
        Assert.Equal(["90100000 0C040000"], w.Hooks);
        var c = Assert.Single(w.Cheats);
        Assert.Equal("Tela larga (16:9)", c.Name);
        Assert.Equal(["20100010 3C013F40", "20100014 00000001"], c.Codes);
    }

    // Promised in public to whoever keeps the collection: the author comments stay.
    [Fact]
    public void Author_comments_are_shown_and_survive_saving_and_reading_again()
    {
        var w = WideCheatFile.Read(Glued)!;
        Assert.Equal(["author: alguem"], w.Authors);

        var bytes = CheatFile.ToBytes("Jogo", "SLES_000.01", CheatMerge.Plan([], w).ToAdd);
        var saved = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\r\n// author: alguem\r\n20100010 3c013f40 //3c013f80\r\n20100014 00000001\r\n", saved);
        var again = CheatFile.Parse(saved);
        Assert.Equal(["Mastercode", "Tela larga (16:9)"], again.Cheats.Select(c => c.Name));
        Assert.Equal(w.Cheats[0].Codes, again.Cheats[1].Codes);
        Assert.Equal(bytes, CheatFile.ToBytes("Jogo", "SLES_000.01", again.Cheats));
    }

    [Fact]
    public void Other_sections_are_left_out_and_named()
    {
        var w = WideCheatFile.Read(Glued)!;
        Assert.Equal(["480p Mode"], w.LeftOut);
        Assert.DoesNotContain(w.Cheats.SelectMany(c => c.Codes), k => k.StartsWith("20100020", StringComparison.Ordinal));
    }

    [Fact]
    public void A_left_out_section_with_only_commented_codes_is_not_mentioned() =>
        Assert.Empty(WideCheatFile.Read(Glued.Replace("\r\n20100020", "\r\n//20100020"))!.LeftOut);

    [Theory]
    [InlineData("//ELF CRC=0C881B25", 0x0C881B25u)]
    [InlineData("//ELF CRC CFCBDF0C", 0xCFCBDF0Cu)]
    [InlineData("//ELF_CRC=F5C7B45F", 0xF5C7B45Fu)]
    public void Crc_is_read_in_every_way_it_is_written(string line, uint crc) =>
        Assert.Equal(crc, WideCheatFile.Read(Glued.Replace("//ELF CRC=0C881B25", line))!.ElfCrc);

    [Fact]
    public void No_crc_is_null() => Assert.Null(WideCheatFile.Read(Glued.Replace("//ELF CRC=0C881B25", ""))!.ElfCrc);

    [Fact]
    public void Byte_order_mark_is_dropped()
    {
        var w = WideCheatFile.Read("﻿" + Glued)!;
        Assert.Equal("Tela larga (16:9)", Assert.Single(w.Cheats).Name);
        Assert.Single(w.Hooks);
    }

    [Fact]
    public void A_named_cheat_keeps_its_name()
    {
        var w = WideCheatFile.Read("Mastercode\n90100000 0c040000\nWidescreen hack\n20100010 00000001\n")!;
        Assert.Equal("Widescreen hack", Assert.Single(w.Cheats).Name);
    }

    [Theory]
    [InlineData("*/")]
    [InlineData("s")]
    [InlineData("gametitle=Jogo (E)(SLES-00001)")]
    [InlineData("* Widescreen hack by Fulano.")]
    public void Loose_text_is_not_a_name_but_is_kept_as_a_comment(string text)
    {
        var w = WideCheatFile.Read($"Mastercode\n90100000 0c040000\n{text}\n20100010 00000001\n")!;
        var c = Assert.Single(w.Cheats);
        Assert.Equal("Tela larga (16:9)", c.Name);
        Assert.Contains("//" + text, c.Body!);
    }

    [Fact]
    public void Title_line_used_as_name_gets_the_default_name()
    {
        var w = WideCheatFile.Read("\"Jogo /ID SLES_000.01\"\n90100000 0c040000\n20100010 00000001\n")!;
        Assert.Equal(["90100000 0C040000"], w.Hooks);
        Assert.Equal("Tela larga (16:9)", Assert.Single(w.Cheats).Name);
    }

    [Theory]
    [InlineData("\"Jogo /ID SLES_000.01\"\nMastercode\n90100000 0c040000\n")]
    [InlineData("<!DOCTYPE html>\n<html><body>Entre na rede do hotel</body></html>")]
    [InlineData("")]
    public void Nothing_usable_is_null(string text) => Assert.Null(WideCheatFile.Read(text));

    [Fact]
    public void More_than_five_hooks_keeps_five()
    {
        var hooks = string.Concat(Enumerable.Range(0, 7).Select(i => $"9010000{i} 0c040000\n"));
        Assert.Equal(5, WideCheatFile.Read("Mastercode\n" + hooks + "20100010 00000001\n")!.Hooks.Count);
    }

    [Fact]
    public void HasGluedMaster_needs_the_widescreen_word()
    {
        Assert.True(WideCheatFile.HasGluedMaster(Glued, CheatFile.Parse(Glued)));
        var silent = Glued.Replace("[Widescreen 16:9]", "[Outra coisa]");
        Assert.False(WideCheatFile.HasGluedMaster(silent, CheatFile.Parse(silent)));
        const string apart = "Mastercode\n90100000 0c040000\nWidescreen\n20100010 00000001\n";
        Assert.False(WideCheatFile.HasGluedMaster(apart, CheatFile.Parse(apart)));
    }

    [Fact]
    public void SplitMaster_keeps_the_other_cheats_in_order()
    {
        var parsed = CheatFile.Parse("Vida\n20000000 00000001\nMastercode\n90100000 0c040000\n// author: alguem\n20100010 00000001\nDinheiro\n20000004 00000001\n");
        var split = WideCheatFile.SplitMaster(parsed);
        Assert.Equal(["Vida", "Mastercode", "Tela larga (16:9)", "Dinheiro"], split.Cheats.Select(c => c.Name));
        Assert.Equal(["90100000 0C040000"], split.Cheats[1].Codes);
        Assert.Equal(["20100010 00000001"], split.Cheats[2].Codes);
        Assert.Contains("// author: alguem", split.Cheats[2].Body!);
    }
}
