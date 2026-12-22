using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1FixNamesTests
{
    private static GameCode Code(string s) => GameCode.TryParse(s, out var c) ? c : throw new ArgumentException(s);

    [Theory]
    [InlineData("SLUS_012.34", Ps1Region.Usa)]
    [InlineData("SCUS_944.26", Ps1Region.Usa)]
    [InlineData("SLES_012.34", Ps1Region.Europe)]
    [InlineData("SCES_028.34", Ps1Region.Europe)]
    [InlineData("SLPS_012.34", Ps1Region.Japan)]
    [InlineData("SLPM_860.01", Ps1Region.Japan)]
    [InlineData("SCPS_100.01", Ps1Region.Japan)]
    [InlineData("SCED_012.34", Ps1Region.Unknown)]
    public void The_region_comes_from_the_start_of_the_code(string code, Ps1Region region) =>
        Assert.Equal(region, Ps1FixNames.RegionOf(Code(code)));

    [Fact]
    public void No_code_has_no_region() => Assert.Equal(Ps1Region.Unknown, Ps1FixNames.RegionOf(null));

    [Theory]
    [InlineData("Crash Bash (Europe) (En,Fr,De,Es,It) (v1.0)", Ps1Region.Europe)]
    [InlineData("Jogo (USA) [v1.1]", Ps1Region.Usa)]
    [InlineData("Jogo (USA, Europe)", Ps1Region.Usa | Ps1Region.Europe)]
    [InlineData("Jogo [All versions]", Ps1Region.All)]
    [InlineData("USA", Ps1Region.Usa)]
    [InlineData("PAL", Ps1Region.Europe)]
    [InlineData("NTSC-J", Ps1Region.Japan)]
    [InlineData("Jogo (J)", Ps1Region.Japan)]
    [InlineData("Jogo SLUS_012.34", Ps1Region.Usa)]
    [InlineData("Jogo", Ps1Region.Unknown)]
    [InlineData("Jogo (En,Fr,De)", Ps1Region.Unknown)]
    [InlineData("Usa Ship Simulator", Ps1Region.Unknown)]   // a word of the title is no region
    public void The_region_of_a_name(string name, Ps1Region region) => Assert.Equal(region, Ps1FixNames.RegionOfName(name));

    [Theory]
    [InlineData("SLUS_012.34", "SLUS_012.34")]
    [InlineData("Jogo [SLUS-01234]", "SLUS_012.34")]
    [InlineData("slus01234 patch", "SLUS_012.34")]
    [InlineData("SCES_028.34 e SCES_028.35", "SCES_028.34|SCES_028.35")]
    [InlineData("PATCH_1.BIN", "")]
    [InlineData("XSLUS_012.345", "")]
    public void Codes_written_in_a_name(string name, string codes) =>
        Assert.Equal(codes, string.Join("|", Ps1FixNames.CodesIn(name)));

    [Theory]
    [InlineData("Crash Bash (Europe) (En,Fr,De,Es,It) (v1.0)", "crash bash")]
    [InlineData("The Legend of Dragoon", "legend of dragoon")]
    [InlineData("Legend of Dragoon, The", "legend of dragoon")]
    [InlineData("Pokémon Stadium: Édition", "pokemon stadium edition")]
    [InlineData("Final Fantasy VII", "final fantasy 7")]
    [InlineData("Final Fantasy 7", "final fantasy 7")]
    [InlineData("Tekken 3", "tekken 3")]
    [InlineData("Dino Crisis 2 [SLUS-01234]", "dino crisis 2")]
    [InlineData("(USA)", "")]
    public void The_title_key(string name, string key) => Assert.Equal(key, Ps1FixNames.TitleKey(name));

    [Fact]
    public void Numbers_are_part_of_the_title()
    {
        Assert.NotEqual(Ps1FixNames.TitleKey("Tekken"), Ps1FixNames.TitleKey("Tekken 3"));
        Assert.NotEqual(Ps1FixNames.TitleKey("Dino Crisis"), Ps1FixNames.TitleKey("Dino Crisis 2"));
    }

    [Theory]
    [InlineData("USA", "")]
    [InlineData("16-9", "")]
    [InlineData("4-3", "")]
    [InlineData("Game Fix", "")]
    [InlineData("Widescreen", "")]
    [InlineData("v1.1", "")]
    [InlineData("Crash Bash (USA)", "crash bash")]
    [InlineData("Dino Crisis 2", "dino crisis 2")]
    public void The_core_key_drops_what_only_names_a_variant(string name, string key) => Assert.Equal(key, Ps1FixNames.CoreKey(name));
}
