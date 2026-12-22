using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Games;

public class GameFileNameTests
{
    private static readonly GameCode Code = new("SLUS_203.12");

    [Fact]
    public void Iso_name_with_empty_title_uses_the_code()
    {
        Assert.Equal("SLUS_203.12.SLUS_203.12.iso", GameFileName.ForIso(Code, "???"));
        Assert.Equal("SLUS_203.12.SLUS_203.12.iso", GameFileName.ForIso(Code, ""));
    }

    [Fact]
    public void Iso_truncation_does_not_split_surrogate_pair()
    {
        var room = GameFileName.IsoTitleMaxBytes;
        var emoji = char.ConvertFromUtf32(0x1F600);
        var name = GameFileName.ForIso(Code, new string('A', room - 1) + emoji + "tail");
        Assert.Equal("SLUS_203.12." + new string('A', room - 1) + ".iso", name);
        Assert.All(name, c => Assert.False(char.IsSurrogate(c)));
    }

    [Theory]
    [InlineData("Ørn", "Orn")]
    [InlineData("Straße", "Strasse")]
    [InlineData("Æon Œuvre", "AEon OEuvre")]
    [InlineData("Łódź Đ", "Lodz D")]
    public void Ul_transliterates_special_letters(string input, string expected) =>
        Assert.Equal(expected, GameFileName.ForUl(input, Code));

    [Fact]
    public void Ul_falls_back_to_code_when_nothing_ascii_is_left() =>
        Assert.Equal("SLUS_203.12", GameFileName.ForUl("" + (char)0x30D5 + (char)0x30A1, Code));

    [Theory]
    [InlineData("Ratchet: Gladiator", "Ratchet - Gladiator")]
    [InlineData("What? \"Quoted\" / Slash", "What Quoted - Slash")]
    [InlineData("  Spaces   Everywhere  ", "Spaces Everywhere")]
    [InlineData("A|B\\C", "A - B - C")]
    [InlineData("Star*<Wars>", "StarWars")]
    public void Sanitizes_forbidden_chars(string input, string expected) =>
        Assert.Equal(expected, GameFileName.SanitizeTitle(input));

    [Fact]
    public void Ul_name_is_ascii_and_max_32_bytes()
    {
        var name = GameFileName.ForUl("Pokémon Édition Spéciale Très Longue 2", Code);
        Assert.True(name.Length <= 32);
        Assert.All(name, c => Assert.True(c < 128));
        Assert.StartsWith("Pokemon Edition Speciale", name);
        Assert.Equal(name.Trim(), name);
    }

    [Fact]
    public void Ul_name_drops_non_ascii_without_decomposition()
    {
        Assert.Equal("Final Fantasy", GameFileName.ForUl("Final Fantasy " + (char)0x30D5 + (char)0x30A1, Code));
    }

    [Fact]
    public void Iso_name_format() =>
        Assert.Equal("SLUS_203.12.Final Fantasy X.iso",
            GameFileName.ForIso(new GameCode("SLUS_203.12"), "Final Fantasy X"));

    [Fact]
    public void New_naming_has_no_code()
    {
        Assert.Equal("Final Fantasy X.iso", GameFileName.ForIso(new GameCode("SLUS_203.12"), "Final Fantasy X", IsoNaming.New));
        Assert.Equal("SLUS_203.12.iso", GameFileName.ForIso(new GameCode("SLUS_203.12"), "???", IsoNaming.New));
    }

    [Theory]
    [InlineData("Aux", "Aux_.iso")]
    [InlineData("CON", "CON_.iso")]
    [InlineData("nul", "nul_.iso")]
    [InlineData("prn", "prn_.iso")]
    [InlineData("COM1", "COM1_.iso")]
    [InlineData("LPT9", "LPT9_.iso")]
    [InlineData("Con.Air", "Con_.Air.iso")]      // reserved with any extension: the mark goes right after the reserved word
    [InlineData("Aux: The Game", "Aux - The Game.iso")]   // only the whole word is reserved
    [InlineData("Console", "Console.iso")]
    [InlineData("COM10", "COM10.iso")]
    public void Title_only_name_that_windows_reserves_gets_an_underscore(string title, string expected)
    {
        // The title comes from a downloaded list: "AUX.iso" would open a device instead of creating a file.
        Assert.Equal(expected, GameFileName.ForIso(new GameCode("SLUS_203.12"), title, IsoNaming.New));
    }

    [Fact]
    public void Name_with_the_code_in_front_is_never_reserved_and_stays_as_it_is()
    {
        Assert.Equal("SLUS_203.12.Aux.iso", GameFileName.ForIso(new GameCode("SLUS_203.12"), "Aux"));
    }

    [Theory]
    [InlineData(IsoNaming.Old, 12)]
    [InlineData(IsoNaming.New, 0)]
    public void Title_is_cut_at_64_bytes_so_opl_up_to_1_1_lists_it(IsoNaming naming, int prefix)
    {
        var code = new GameCode("SLUS_203.12");
        Assert.Equal(prefix + 64 + 4, GameFileName.ForIso(code, new string('A', 64), naming).Length);
        Assert.Equal(prefix + 64 + 4, GameFileName.ForIso(code, new string('A', 65), naming).Length);
        var accented = GameFileName.ForIso(code, new string((char)0xE9, 60), naming);   // 2 bytes each in UTF-8
        Assert.Equal(prefix + 32 + 4, accented.Length);
    }

    /// <summary>
    /// A character with no ASCII form leaves two spaces in the ul name. They stay: versions already out wrote names like this,
    /// the sum of the name (in the names of the parts) would change, and joining them would make the program ask to rename
    /// games that are fine (revisão de 17/12/2026).
    /// </summary>
    [Fact]
    public void Ul_name_keeps_the_two_spaces_left_by_a_symbol_because_joining_changes_the_sum()
    {
        var written = GameFileName.ForUl("Jogo ★ Dois", Code);

        Assert.Equal("Jogo  Dois", written);
        Assert.NotEqual(PS2Kit.Core.Ul.UsbaCrc32.Compute("Jogo Dois"), PS2Kit.Core.Ul.UsbaCrc32.Compute(written));
    }
}
