using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

public sealed class UlNameFinderTests
{
    private static readonly GameCode Ffx = new("SLUS_203.12");
    private static uint Crc(string s) => UsbaCrc32.Compute(s);

    [Fact]
    public void Base_title_that_matches_is_found()
    {
        var n = UlNameFinder.Find(0x30C76171, Ffx, [], "Final Fantasy X");
        Assert.Equal(new UlName("Final Fantasy X", true), n);
    }

    [Fact]
    public void Title_with_colon_is_found_without_the_colon_too()
    {
        var n = UlNameFinder.Find(Crc("Metal Gear Solid 3 Snake Eater"), Ffx, [], "Metal Gear Solid 3: Snake Eater");
        Assert.Equal(new UlName("Metal Gear Solid 3 Snake Eater", true), n);
    }

    [Fact]
    public void Title_cut_at_32_with_a_trailing_space_is_found()
    {
        const string title = "Grand Theft Auto San Andreas XY Edition";   // the 32nd letter is a space
        var cut = title[..32];
        Assert.EndsWith(" ", cut);
        Assert.Equal(new UlName(cut, true), UlNameFinder.Find(Crc(cut), Ffx, [], title));
    }

    [Fact]
    public void Title_cut_at_31_is_found()
    {
        const string title = "Harry Potter and the Prisoner of Azkaban";
        var cut = title[..31];
        Assert.Equal(new UlName(cut, true), UlNameFinder.Find(Crc(cut), Ffx, [], title));
    }

    [Fact]
    public void Upper_case_title_is_found() =>
        Assert.Equal(new UlName("FINAL FANTASY X", true), UlNameFinder.Find(Crc("FINAL FANTASY X"), Ffx, [], "Final Fantasy X"));

    [Theory]
    [InlineData("SLUS_203.12")]
    [InlineData("SLUS-20312")]
    [InlineData("SLUS20312")]
    public void Code_used_as_the_name_is_found(string name) =>
        Assert.Equal(new UlName(name, true), UlNameFinder.Find(Crc(name), Ffx, [], null));

    [Fact]
    public void Known_name_wins_over_the_base_title()
    {
        var n = UlNameFinder.Find(Crc("FFX meu"), Ffx, ["Outro", "FFX meu"], "Final Fantasy X");
        Assert.Equal(new UlName("FFX meu", true), n);
    }

    [Fact]
    public void Known_names_outside_ascii_are_ignored()
    {
        var n = UlNameFinder.Find(0x12345678, Ffx, ["Pok" + (char)0xE9 + "mon", new string('A', 40), ""], "Final Fantasy X");
        Assert.False(n.Matches);
    }

    [Fact]
    public void No_match_suggests_the_base_title_and_says_so()
    {
        Assert.Equal(new UlName("Final Fantasy X", false), UlNameFinder.Find(0x12345678, Ffx, ["Outro jogo"], "Final Fantasy X"));
        Assert.Equal(new UlName("SLUS_203.12", false), UlNameFinder.Find(0x12345678, Ffx, ["Outro jogo"], null));
    }

    [Fact]
    public void Variants_are_ascii_distinct_and_at_most_32_letters()
    {
        var v = UlNameFinder.Variants("Pokémon: Edição Especial Muito Comprida Demais", Ffx);
        Assert.Equal("Pokemon - Edicao Especial Muito", v[0]);
        Assert.Equal(v.Count, v.Distinct(StringComparer.Ordinal).Count());
        Assert.All(v, x => Assert.InRange(x.Length, 1, 32));
        Assert.All(v, x => Assert.All(x, c => Assert.InRange(c, ' ', '~')));
        Assert.Contains("SLUS-20312", v);
    }

    [Fact]
    public void Typed_name_that_matches_is_kept_exactly()
    {
        var n = UlNameFinder.FromTyped(Crc("final fantasy x"), Ffx, "final fantasy x");
        Assert.Equal(new UlName("final fantasy x", true), n);
        Assert.Equal(new UlName("Final Fantasy X", true), UlNameFinder.FromTyped(0x30C76171, Ffx, "  Final Fantasy X  "));
    }

    [Fact]
    public void Typed_name_that_does_not_match_becomes_a_valid_ul_name() =>
        Assert.Equal(new UlName("Pokemon", false), UlNameFinder.FromTyped(0x12345678, Ffx, "Pokémon"));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("???")]
    public void Nothing_usable_typed_gives_null(string typed) =>
        Assert.Null(UlNameFinder.FromTyped(0x12345678, Ffx, typed));
}
