using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1CheatsFileTests
{
    public static TheoryData<string, Ps1Settings> Options => new()
    {
        { "$COMPATIBILITY_0x01", Ps1Settings.Empty with { Sound = Ps1SoundMode.Mode1 } },
        { "$COMPATIBILITY_0x02", Ps1Settings.Empty with { Sound = Ps1SoundMode.Mode2 } },
        { "$COMPATIBILITY_0x03", Ps1Settings.Empty with { Sound = Ps1SoundMode.Mode3 } },
        { "$COMPATIBILITY_0x05", Ps1Settings.Empty with { Sound = Ps1SoundMode.Mode5 } },
        { "$COMPATIBILITY_0x04", Ps1Settings.Empty with { FixImage = true } },
        { "$COMPATIBILITY_0x06", Ps1Settings.Empty with { FixStart = true } },
        { "$HDTVFIX", Ps1Settings.Empty with { HdTvFix = true } },
        { "$SMOOTH", Ps1Settings.Empty with { Smooth = true } },
    };

    /// <summary>The file the review used: comments, codes, a blank line, a command in lower case, a comment after a
    /// command, $SAFEMODE in the middle, and no line break at the end.</summary>
    private const string Review =
        "// codigos…\r\n$80012345 0001\r\n\r\n// para a TV da sala:\r\n$hdtvfix\r\n$SMOOTH // suave\r\n$SAFEMODE\r\n$80012345 0001";

    [Theory]
    [MemberData(nameof(Options))]
    public void Every_option_round_trips(string command, Ps1Settings settings)
    {
        Assert.Equal(settings, Ps1CheatsFile.Parse("$SAFEMODE\r\n" + command + "\r\n"));
        Assert.Equal("$SAFEMODE\r\n" + command + "\r\n", Ps1CheatsFile.Build(settings));
        Assert.Null(Ps1CheatsFile.Problem(settings));
    }

    [Fact]
    public void The_review_file_is_read_as_it_is()
    {
        var s = Ps1CheatsFile.Parse(Review);
        Assert.Equal(new Ps1Settings(Ps1SoundMode.None, false, false, true, true,
            "// codigos…\n$80012345 0001\n\n// para a TV da sala:\n$80012345 0001"), s);
        Assert.Equal(Review, Ps1CheatsFile.Edit(Review, s));   // nothing changed: byte for byte
    }

    [Fact]
    public void A_new_option_goes_right_after_safemode_and_nothing_else_moves()
    {
        var s = Ps1CheatsFile.Parse(Review);
        Assert.Equal(Review.Replace("$SAFEMODE\r\n", "$SAFEMODE\r\n$COMPATIBILITY_0x06\r\n"),
            Ps1CheatsFile.Edit(Review, s with { FixStart = true }));
    }

    [Fact]
    public void Turning_an_option_off_removes_only_its_line()
    {
        var s = Ps1CheatsFile.Parse(Review);
        Assert.Equal(Review.Replace("$SMOOTH // suave\r\n", ""), Ps1CheatsFile.Edit(Review, s with { Smooth = false }));
        Assert.Equal(Review.Replace("$hdtvfix\r\n", ""), Ps1CheatsFile.Edit(Review, s with { HdTvFix = false }));
    }

    [Fact]
    public void Editing_the_free_field_keeps_the_other_lines()
    {
        var s = Ps1CheatsFile.Parse(Review);
        var edited = s with { Other = s.Other.Replace("$80012345 0001", "$80099999 0002")};
        Assert.Equal(Review.Replace("$80012345 0001", "$80099999 0002"), Ps1CheatsFile.Edit(Review, edited));

        var added = s with { Other = s.Other + "\n$USBDELAY_4" };
        Assert.Equal(Review + "\r\n$USBDELAY_4", Ps1CheatsFile.Edit(Review, added));   // still no break at the end
    }

    [Fact]
    public void The_end_of_the_file_is_kept()
    {
        Assert.Equal("// a\n", Ps1CheatsFile.Edit("// a\n$SMOOTH\n", Ps1Settings.Empty with { Other = "// a" }));
        Assert.Equal("// a", Ps1CheatsFile.Edit("// a\n$SMOOTH", Ps1Settings.Empty with { Other = "// a" }));
    }

    [Fact]
    public void A_new_mode_replaces_the_old_one_in_the_fixed_place()
    {
        const string text = "$SAFEMODE\n// x\n$COMPATIBILITY_0x01 // som\n";
        var s = Ps1CheatsFile.Parse(text) with { Sound = Ps1SoundMode.Mode3 };
        Assert.Equal("$SAFEMODE\n$COMPATIBILITY_0x03\n// x\n", Ps1CheatsFile.Edit(text, s));
    }

    [Fact]
    public void Choosing_one_of_two_modes_keeps_its_line()
    {
        const string text = "$COMPATIBILITY_0x01\n$compatibility_0x03 // este\n$SMOOTH\n";
        var s = Ps1CheatsFile.Parse(text);
        Assert.Null(s.Sound);
        Assert.Equal("$compatibility_0x03 // este\n$SMOOTH\n", Ps1CheatsFile.Edit(text, s with { Sound = Ps1SoundMode.Mode3 }));
    }

    [Fact]
    public void Safemode_is_added_with_a_new_option_when_there_is_none()
    {
        Assert.Equal("$SAFEMODE\n$HDTVFIX\n// a\n", Ps1CheatsFile.Edit("// a\n", Ps1Settings.Empty with { HdTvFix = true, Other = "// a" }));
        // Removing an option or editing the free field never adds it.
        Assert.Equal("// a\n", Ps1CheatsFile.Edit("// a\n$SMOOTH\n", Ps1Settings.Empty with { Other = "// a" }));
        Assert.Equal("// b\n", Ps1CheatsFile.Edit("// a\n", Ps1Settings.Empty with { Other = "// b" }));
    }

    [Fact]
    public void A_new_file_starts_with_safemode()
    {
        Assert.Equal("$SAFEMODE\r\n// nota\r\n", Ps1CheatsFile.Build(Ps1Settings.Empty with { Other = "// nota" }));
    }

    [Fact]
    public void A_disabled_safemode_is_respected()
    {
        var s = Ps1CheatsFile.Parse("SAFEMODE\n");
        Assert.Equal("SAFEMODE", s.Other);
        Assert.Equal("$COMPATIBILITY_0x01\nSAFEMODE\n", Ps1CheatsFile.Edit("SAFEMODE\n", s with { Sound = Ps1SoundMode.Mode1 }));
    }

    [Fact]
    public void Only_safemode_is_nothing()
    {
        Assert.Equal(Ps1Settings.Empty, Ps1CheatsFile.Parse("$SAFEMODE\r\n"));
        Assert.Equal("", Ps1CheatsFile.Build(Ps1Settings.Empty));
        Assert.Equal("", Ps1CheatsFile.Build(Ps1Settings.Empty with { Other = "\n  \n" }));
        Assert.Equal("", Ps1CheatsFile.Edit("$SAFEMODE\r\n$SMOOTH\r\n\r\n", Ps1Settings.Empty with { Other = "" }));
    }

    [Fact]
    public void A_longer_word_is_not_the_command()
    {
        var s = Ps1CheatsFile.Parse("$SMOOTHER\n$HDTVFIX2\n");
        Assert.Equal(Ps1Settings.Empty with { Other = "$SMOOTHER\n$HDTVFIX2" }, s);
    }

    [Fact]
    public void Two_exclusive_modes_need_a_choice()
    {
        var s = Ps1CheatsFile.Parse("$COMPATIBILITY_0x01\n$COMPATIBILITY_0x03\n$SMOOTH\n");
        Assert.Null(s.Sound);
        Assert.True(s.Smooth);
        Assert.Equal("O arquivo tem mais de um modo de som ou cena, e o POPStarter só aceita um. Escolha qual fica e salve.",
            Ps1CheatsFile.Problem(s));
        Assert.Null(Ps1CheatsFile.Problem(s with { Sound = Ps1SoundMode.Mode3 }));
    }

    [Fact]
    public void The_same_mode_twice_is_one_mode()
    {
        Assert.Equal(Ps1SoundMode.Mode2, Ps1CheatsFile.Parse("$COMPATIBILITY_0x02\n$COMPATIBILITY_0x02\n").Sound);
    }

    [Fact]
    public void Mode_7_stays_in_other()
    {
        var s = Ps1CheatsFile.Parse("$COMPATIBILITY_0x07");
        Assert.Equal(Ps1Settings.Empty with { Other = "$COMPATIBILITY_0x07" }, s);
        Assert.Null(Ps1CheatsFile.Problem(s));
    }

    [Theory]
    [InlineData("// x\n$Compatibility_0x05 // cenas", "$Compatibility_0x05")]
    [InlineData("$hdtvfix", "$hdtvfix")]
    [InlineData("$SMOOTH", "$SMOOTH")]
    [InlineData("$COMPATIBILITY_0x04", "$COMPATIBILITY_0x04")]
    [InlineData("  $compatibility_0x06", "$compatibility_0x06")]
    public void A_screen_option_typed_by_hand_is_refused(string other, string word)
    {
        var s = Ps1Settings.Empty with { Other = other };
        Assert.Equal($"O comando {word} já tem uma opção acima. Use a opção e apague a linha.", Ps1CheatsFile.Problem(s));
        Assert.Equal($"O comando {word} já tem uma opção acima. Use a opção e apague a linha.",
            Ps1CheatsFile.Problem(s with { Smooth = true, HdTvFix = true }));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("$800AC402 0800\n// nota\n# outra\n\n   \n", 0)]
    [InlineData("800AC402 0800", 1)]
    [InlineData("SAFEMODE\nhdtvfix\n$SMOOTH\n  texto", 3)]
    public void IdleLines_counts_only_dead_lines(string other, int idle)
    {
        Assert.Equal(idle, Ps1CheatsFile.IdleLines(other));
    }

    [Fact]
    public void Windows_line_ends_in_the_free_field_are_the_same_lines()
    {
        var s = Ps1Settings.Empty with { Other = "// a\r\n$800AC402 0800" };
        Assert.Equal("$SAFEMODE\r\n// a\r\n$800AC402 0800\r\n", Ps1CheatsFile.Build(s));
    }
}
