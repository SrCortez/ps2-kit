using System.Text;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

/// <summary>Who made a cheat is written in its comments: opening, changing and saving must not erase it nor give it to another cheat.</summary>
public sealed class CheatCommentsTests
{
    private static string Write(IReadOnlyList<Cheat> cheats) => Encoding.UTF8.GetString(CheatFile.ToBytes("x", "SLUS_215.03", cheats));

    [Fact]
    public void Comments_outside_the_codes_survive()
    {
        var parsed = CheatFile.Parse("// Feito por A\n\"Black /ID SLUS_213.76\"\n// hack by B\nMastercode // by C\n90100000 0C040000 // by D\n// by E\n");
        Assert.Equal(0, parsed.Ignored);
        var text = Write(parsed.Cheats);
        foreach (var who in "ABCDE") Assert.Contains("y " + who, text.Replace("por", "by"));
        Assert.Equal(text, Write(CheatFile.Parse(text).Cheats));
    }

    [Fact]
    public void A_credit_above_a_name_follows_that_cheat()
    {
        var cheats = CheatFile.Parse("Vidas\n20100000 00000001\n// por Fulano\nTela larga\n20200000 00000002\n").Cheats;
        Assert.Null(cheats[0].Body);
        Assert.Contains("// por Fulano", cheats[1].Body!);

        var moved = CheatFile.Parse(Write([cheats[1], cheats[0]])).Cheats;
        Assert.Contains("// por Fulano", moved[0].Body!);
        Assert.Null(moved[1].Body);
    }

    [Fact]
    public void A_closing_comment_does_not_move_to_a_cheat_added_after_it()
    {
        var first = CheatFile.Parse("Vidas\n20100000 00000001\n// por Fulano\n").Cheats[0];
        var back = CheatFile.Parse(Write([first, new Cheat("Outra", ["20200000 00000002"])])).Cheats;
        Assert.Contains("// por Fulano", back[0].Body!);
        Assert.Null(back[1].Body);
    }

    [Fact]
    public void Text_that_is_no_cheat_is_counted_and_kept_as_a_comment()
    {
        var parsed = CheatFile.Parse("* Widescreen hack by nemesis\nTela larga\n20100000 00000001\n");
        Assert.Equal(1, parsed.Ignored);
        Assert.Contains("hack by nemesis", Write(parsed.Cheats));
    }

    [Fact]
    public void A_tab_between_the_halves_is_still_a_code() =>
        Assert.Equal(["E0100000 00000001", "20100000 00000002"],
            Assert.Single(CheatFile.Parse("Vidas\nE0100000\t00000001\n20100000 \t 00000002\n").Cheats).Codes);

    [Fact]
    public void Old_windows_text_keeps_its_accents()
    {
        Assert.Equal("// por José", CheatFile.Decode(Encoding.Latin1.GetBytes("// por José")));
        Assert.Equal("// por José", CheatFile.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("// por José")]));
    }

    [Fact]
    public void A_long_comment_is_split_so_OPL_never_reads_it_as_a_name()
    {
        var text = Write(CheatFile.Parse("Vidas\n20100000 00000001 //" + string.Concat(Enumerable.Repeat("ção ", 150)) + "\n").Cheats);
        Assert.All(text.Split("\r\n"), l => Assert.True(Encoding.UTF8.GetByteCount(l) <= 250));
        Assert.Equal("Vidas", Assert.Single(CheatFile.Parse(text).Cheats).Name);
        Assert.Equal(0, CheatFile.Parse(text).Ignored);
    }

    [Fact]
    public void Widescreen_file_keeps_the_credits_beside_the_name_and_the_hook()
    {
        var wide = WideCheatFile.Read("Mastercode // by A\n90100000 0C040000 // hook by B\nWidescreen 16:9 // by C\n20100010 00000001\n")!;
        Assert.Equal(3, wide.Authors.Count);
        var text = Write(CheatMerge.Plan([], wide).ToAdd);
        foreach (var who in "ABC") Assert.Contains("by " + who, text);

        var split = WideCheatFile.SplitMaster(CheatFile.Parse("Mastercode\n90100000 0C040000 // hook by B\n20100010 00000001 // by C\n"));
        Assert.Contains("hook by B", Write([split.Cheats[0]]));
        Assert.Contains("by C", Write([split.Cheats[1]]));
    }

    [Fact]
    public void A_hook_in_a_cheat_with_another_name_is_pointed_out()
    {
        var wide = WideCheatFile.Read("Mastercode\n90100000 0C040000\n20100010 00000001\n")!;
        Assert.Equal("Ligar tudo", CheatMerge.Plan([new Cheat("Ligar tudo", ["90200000 0C050000"])], wide).HookIn);
        Assert.Null(CheatMerge.Plan([new Cheat("Mastercode", ["90200000 0C050000"])], wide).HookIn);
        Assert.Null(CheatMerge.Plan([], wide).HookIn);
    }
}
