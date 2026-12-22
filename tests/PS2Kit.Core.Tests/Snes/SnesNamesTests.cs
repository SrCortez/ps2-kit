using System.Text.RegularExpressions;
using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

public sealed class SnesNamesTests
{
    private static SnesRomInfo Rom(string file, string? header = null, string? entry = null) =>
        new(Path.Combine(@"C:\roms", file), file, 1024 * 1024, header, 0x1234, false, entry, null);

    private static HashSet<string> Taken(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void The_suggestion_uses_the_file_name_without_marks()
    {
        Assert.Equal("Super Metroid", SnesNames.SuggestTitle(Rom("Super Metroid (JU) [!].smc", "SUPER METROID")));
        Assert.Equal("EarthBound", SnesNames.SuggestTitle(Rom("EarthBound (USA).sfc", "EARTH BOUND")));
    }

    [Fact]
    public void The_suggestion_uses_the_header_when_the_file_name_is_a_code()
    {
        Assert.Equal("Chrono Trigger", SnesNames.SuggestTitle(Rom("ct.sfc", "CHRONO TRIGGER")));
        Assert.Equal("Final Fantasy III", SnesNames.SuggestTitle(Rom("ff3.smc", "FINAL FANTASY III")));
    }

    [Fact]
    public void The_suggestion_of_a_zip_uses_the_name_inside()
    {
        Assert.Equal("Jogo Bom", SnesNames.SuggestTitle(Rom("x.zip", null, "Jogo Bom (Brazil).sfc")));
    }

    [Fact]
    public void Without_header_a_short_name_is_kept()
    {
        Assert.Equal("ct", SnesNames.SuggestTitle(Rom("ct.sfc")));
    }

    [Fact]
    public void The_elf_has_the_prefix_and_fits_in_64()
    {
        var elf = SnesNames.ElfName(new string('a', 120), Taken());
        Assert.StartsWith("SN_", elf);
        Assert.EndsWith(".ELF", elf);
        Assert.True(elf.Length <= 64);
        Assert.Matches(new Regex("^[A-Z0-9_]+\\.ELF$"), elf);
        Assert.Equal("SN_ZELDA_A_LINK_TO_THE_PAST.ELF", SnesNames.ElfName("Zelda: A Link to the Past", Taken()));
        Assert.Equal("SN_POKEMON.ELF", SnesNames.ElfName("Pokémon", Taken()));
        Assert.Equal("SN_JOGO.ELF", SnesNames.ElfName("???", Taken()));
    }

    [Fact]
    public void The_elf_never_repeats()
    {
        Assert.Equal("SN_MARIO_2.ELF", SnesNames.ElfName("Mario", Taken("sn_mario.elf")));
        Assert.Equal("SN_MARIO_3.ELF", SnesNames.ElfName("Mario", Taken("SN_MARIO.ELF", "SN_MARIO_2.ELF")));
        var longOne = SnesNames.ElfName(new string('b', 120), Taken(SnesNames.ElfName(new string('b', 120), Taken())));
        Assert.EndsWith("_2.ELF", longOne);
        Assert.True(longOne.Length <= 64);
    }

    [Fact]
    public void The_folder_drops_forbidden_characters()
    {
        Assert.Equal("SNES - Zelda - A Link", SnesNames.FolderName("Zelda: A Link?"));
        Assert.Equal("SNES - A B", SnesNames.FolderName("A/B\\\"*<>|"));
        Assert.Equal("SNES - Jogo", SnesNames.FolderName("..."));
        Assert.True(SnesNames.FolderName(new string('x', 300)).Length <= SnesNames.FolderMax);
    }

    [Fact]
    public void Argv1_fits_in_128()
    {
        Assert.Equal(SnesNames.ArgvPrefix + "jogo.sfc", SnesNames.Argv1("jogo.sfc"));
        Assert.StartsWith("mass:/SNES/", SnesNames.Argv1("jogo.sfc"));
        var e = Assert.Throws<ArgumentException>(() => SnesNames.Argv1(new string('a', 130) + ".sfc"));
        Assert.Contains("nome", e.Message);
    }

    [Fact]
    public void The_rom_name_is_safe_and_never_repeats()
    {
        Assert.Equal("Super_Metroid_JU.smc", SnesNames.RomFileName(Rom("Super Metroid (JU) [!].SMC"), Taken()));
        Assert.Equal("Pokemon_Acao.sfc", SnesNames.RomFileName(Rom("Pokémon Ação.sfc"), Taken()));
        Assert.Equal("Jogo_Bom.sfc", SnesNames.RomFileName(Rom("x.zip", null, "Jogo Bom.sfc"), Taken()));
        Assert.Equal("ct_2.sfc", SnesNames.RomFileName(Rom("ct.sfc"), Taken("CT.SFC")));
        Assert.Equal("jogo.sfc", SnesNames.RomFileName(Rom("(((.sfc"), Taken()));
        Assert.Equal("ct_traduzido.sfc", SnesNames.RomFileName(Rom("ct.smc"), Taken(), patched: true));
        var longName = SnesNames.RomFileName(Rom(new string('z', 200) + ".sfc"), Taken());
        Assert.Matches(new Regex("^[A-Za-z0-9_]+\\.sfc$"), longName);
        Assert.True(SnesNames.Argv1(longName).Length <= 128);
        Assert.True(SnesNames.IsOurRomName(longName));
        Assert.False(SnesNames.IsOurRomName("Jogo de Teste (USA).sfc"));
    }

    [Fact]
    public void The_title_is_cleaned_and_cut()
    {
        Assert.Equal("A B", SnesNames.CleanTitle("  A\r\n\tB  "));
        Assert.Equal(SnesNames.TitleMax, SnesNames.CleanTitle(new string('t', 300)).Length);
    }
}
