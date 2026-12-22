using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1FixMatcherTests : IDisposable
{
    private readonly Ps1FixWorld _w = new();
    public void Dispose() => _w.Dispose();

    private static GameCode Code(string s) => GameCode.TryParse(s, out var c) ? c : throw new ArgumentException(s);

    private Ps1FixMatches Match(string? code, string title, Ps1FixTable? table = null) =>
        Ps1FixMatcher.Match(new Ps1FixPackReader().Read(_w.Pack), code is null ? null : Code(code), title, table ?? Ps1FixTable.Empty);

    [Fact]
    public void The_code_in_the_name_finds_the_folder_and_one_by_code_comes_marked()
    {
        _w.PackFile(@"Qualquer [SLUS-01234]\PATCH_1.BIN");
        _w.PackFile(@"Outro\PATCH_1.BIN");

        var m = Match("SLUS_012.34", "Nome no pendrive");

        var s = Assert.Single(m.Suggested);
        Assert.Equal(Ps1FixHow.Code, s.How);
        Assert.Same(s, m.Chosen);
        Assert.Empty(s.Warnings);
        Assert.Equal(2, m.All.Count);
        Assert.Same(s, m.All[0]);
    }

    [Fact]
    public void The_code_in_a_file_name_finds_the_folder()
    {
        _w.PackFile(@"Jogo\PATCH_1.BIN");
        _w.PackText(@"Jogo\SCES_028.34.txt", "x");
        Assert.Equal(Ps1FixHow.Code, Match("SCES_028.34", "Outro nome").Chosen?.How);
    }

    [Fact]
    public void Our_table_finds_the_folder_by_the_code()
    {
        _w.PackFile(@"Crash Bash\Crash Bash (Europe)\PATCH_1.BIN");
        var table = Ps1FixTable.Parse("""{"versao":1,"correcoes":[{"pasta":"Crash Bash\\Crash Bash (Europe)","codigos":["SCES_028.34"]}]}""");

        var m = Match("SCES_028.34", "Outro nome", table);

        Assert.Equal(Ps1FixHow.Code, m.Chosen?.How);
    }

    [Fact]
    public void A_folder_of_the_table_for_other_codes_is_found_only_by_the_title_and_never_comes_marked()
    {
        // The table does not have every release of a game (reprints, countries): the name still finds it, to be checked.
        _w.PackFile(@"Crash Bash [All versions]\PATCH_1.BIN");
        var table = Ps1FixTable.Parse("""{"versao":1,"correcoes":[{"pasta":"Crash Bash [All versions]","codigos":["SCES_028.34"]}]}""");
        var m = Match("SLUS_011.11", "Crash Bash", table);
        Assert.Equal(Ps1FixHow.Title, Assert.Single(m.Suggested).How);
        Assert.Null(m.Chosen);
        Assert.Empty(Match("SLUS_011.11", "Outro jogo", table).Suggested);
    }

    [Fact]
    public void A_folder_that_names_a_disc_version_never_comes_marked_and_says_to_check()
    {
        _w.PackFile(@"Jogo (USA) [v1.0]\PATCH_1.BIN");
        var table = Ps1FixTable.Parse("""{"versao":1,"correcoes":[{"pasta":"Jogo (USA) [v1.0]","codigos":["SLUS_012.34"]}]}""");
        var m = Match("SLUS_012.34", "x", table);
        var s = Assert.Single(m.Suggested);
        Assert.Null(m.Chosen);
        Assert.Contains(s.Warnings, w => w.Contains("v1.0", StringComparison.Ordinal));
    }

    [Fact]
    public void A_folder_whose_names_carry_another_code_is_not_found_by_the_title()
    {
        _w.PackFile(@"Crash Bash [SCES-02834]\PATCH_1.BIN");
        Assert.Empty(Match("SLUS_011.11", "Crash Bash").Suggested);
    }

    [Fact]
    public void The_title_finds_a_folder_but_nothing_comes_marked_and_it_says_to_check()
    {
        _w.PackFile(@"Legend of Dragoon, The (USA)\PATCH_1.BIN");

        var m = Match("SCUS_944.91", "The Legend of Dragoon");

        var s = Assert.Single(m.Suggested);
        Assert.Equal(Ps1FixHow.Title, s.How);
        Assert.Null(m.Chosen);
        Assert.Contains(PS2Kit.Core.Texts.Ps1FixMatcher_ByTitleText, s.Warnings);
    }

    [Fact]
    public void Numbers_are_part_of_the_title()
    {
        _w.PackFile(@"Tekken 3\PATCH_1.BIN");
        _w.PackFile(@"Dino Crisis 2\PATCH_1.BIN");
        Assert.Empty(Match("SLUS_004.02", "Tekken").Suggested);
        Assert.Empty(Match("SLUS_009.22", "Dino Crisis").Suggested);
        Assert.Single(Match("SLUS_004.02", "Tekken III").Suggested);
    }

    [Fact]
    public void A_folder_of_another_region_is_not_suggested_and_shows_in_all_with_the_warning()
    {
        _w.PackFile(@"Crash Bash\Crash Bash (Europe)\PATCH_1.BIN");
        _w.PackFile(@"Crash Bash\Crash Bash (USA)\PATCH_1.BIN");

        var m = Match("SCUS_945.70", "Crash Bash");

        Assert.Equal(@"Crash Bash\Crash Bash (USA)", Assert.Single(m.Suggested).Folder.Name);
        var eu = m.All.Single(x => x.Folder.Name.EndsWith("(Europe)"));
        Assert.True(eu.OtherRegion);
        Assert.Contains(eu.Warnings, w => w.Contains(Ps1FixMatcher.RegionText(Ps1Region.Europe)) && w.Contains(Ps1FixMatcher.RegionText(Ps1Region.Usa)));
    }

    [Fact]
    public void All_versions_serves_every_region()
    {
        _w.PackFile(@"Crash Bash [All versions]\PATCH_1.BIN");
        var s = Assert.Single(Match("SCES_028.34", "Crash Bash").Suggested);
        Assert.DoesNotContain(s.Warnings, w => w == PS2Kit.Core.Texts.Ps1FixMatcher_UnknownRegionText);
        Assert.False(s.OtherRegion);
    }

    [Fact]
    public void Two_folders_with_the_same_code_come_unmarked_and_say_the_program_does_not_know()
    {
        _w.PackFile(@"Jogo [SLUS-01234] [v1.0]\PATCH_1.BIN");
        _w.PackFile(@"Jogo [SLUS-01234] [v1.1]\PATCH_1.BIN");

        var m = Match("SLUS_012.34", "Jogo");

        Assert.Equal(2, m.Suggested.Count);
        Assert.Null(m.Chosen);
        Assert.All(m.Suggested, s => Assert.Contains(PS2Kit.Core.Texts.Ps1FixMatcher_SameCodeTwiceText, s.Warnings));
    }

    [Fact]
    public void A_game_of_unknown_region_warns_on_a_folder_that_says_one()
    {
        _w.PackFile(@"Jogo (USA)\PATCH_1.BIN");
        var s = Assert.Single(Match(null, "Jogo").Suggested);
        Assert.Contains(PS2Kit.Core.Texts.Ps1FixMatcher_UnknownRegionText, s.Warnings);
    }

    [Fact]
    public void A_refused_folder_is_suggested_to_say_why_but_never_comes_marked()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN", Ps1FixWorld.FixBytes("PATCH_2.BIN"));
        var m = Match("SLUS_012.34", "Jogo");
        Assert.NotNull(Assert.Single(m.Suggested).Folder.Refused);
        Assert.Null(m.Chosen);
    }

    [Fact]
    public void A_folder_not_found_says_so_when_chosen_from_all()
    {
        _w.PackFile(@"Outro\PATCH_1.BIN");
        var m = Match("SLUS_012.34", "Jogo");
        Assert.Contains(PS2Kit.Core.Texts.Ps1FixMatcher_NotFoundText, Assert.Single(m.All).Warnings);
    }

    [Fact]
    public void A_code_written_on_the_folder_above_does_not_suggest_the_folder_of_another_region()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\NTSC-U\PATCH_1.BIN");
        _w.PackFile(@"Jogo [SLUS-01234]\PAL\PATCH_1.BIN");

        var m = Match("SLUS_012.34", "Jogo");

        var s = Assert.Single(m.Suggested);
        Assert.EndsWith("NTSC-U", s.Folder.Name);
        Assert.Same(s, m.Chosen);
        Assert.True(m.All.Single(a => a.Folder.Name.EndsWith("PAL", StringComparison.Ordinal)).OtherRegion);
    }
}
