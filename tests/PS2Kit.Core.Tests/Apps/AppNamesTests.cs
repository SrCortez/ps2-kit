using PS2Kit.Core.Apps;

namespace PS2Kit.Core.Tests.Apps;

public class AppNamesTests
{
    [Fact]
    public void Check_and_folder_clean_the_name()
    {
        Assert.Equal("Digite um nome.", AppNames.Check(""));
        Assert.Null(AppNames.Check("a:b?"));
        Assert.Equal("ab", AppNames.Folder("a:b?"));
        Assert.Equal("Use um nome com letras ou números.", AppNames.Check("???"));
        Assert.Equal("Use um nome com letras ou números.", AppNames.Check(" . "));
        Assert.Equal("SNES Station", AppNames.Folder("  SNES Station. "));
        Assert.NotNull(AppNames.Check(new string('a', 100)));
    }

    [Theory]
    [InlineData("snes.elf", "snes.elf")]
    [InlineData("Jogo Ótimo ção.ELF", "Jogo_Otimo_cao.ELF")]
    [InlineData("a&b (v2) [x].elf", "a_b__v2___x_.elf")]
    [InlineData("já-está_ok.1.elf", "ja-esta_ok.1.elf")]
    [InlineData("日本語.elf", "app.elf")]
    [InlineData("semextensao", "semextensao.elf")]
    public void File_name_on_the_stick_is_ascii_safe(string picked, string expected)
    {
        Assert.Equal(expected, AppNames.FileName(picked));
    }

    [Fact]
    public void File_name_stem_is_cut_at_32_characters_and_keeps_the_extension()
    {
        var name = AppNames.FileName(new string('a', 50) + ".ELF");
        Assert.Equal(new string('a', 32) + ".ELF", name);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("com1")]
    [InlineData("LPT9")]
    [InlineData("con.txt")]
    [InlineData("Aux.x.y")]
    public void Reserved_windows_names_get_an_underscore(string name)
    {
        Assert.Equal(name + "_", AppNames.Folder(name));
        Assert.Null(AppNames.Check(name));
    }

    [Fact]
    public void Names_that_only_start_like_reserved_ones_are_kept()
    {
        Assert.Equal("console", AppNames.Folder("console"));
        Assert.Equal("COM10", AppNames.Folder("COM10"));
    }

    [Theory]
    [InlineData("neutrino.elf")]
    [InlineData("config/system.toml")]
    [InlineData("modules/udnl-t300.irx")]
    [InlineData("modules/IEEE1394_bd_mini.irx")]
    public void Recipe_path_accepts_a_name_or_one_folder(string path) => Assert.Null(AppNames.CheckRecipePath(path));

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../a.elf")]
    [InlineData("config/../../a.elf")]
    [InlineData("config/..")]
    [InlineData("/a.elf")]
    [InlineData("C:/a.elf")]
    [InlineData("C:a.elf")]
    [InlineData("config\\a.toml")]
    [InlineData("a/b/c.toml")]
    [InlineData("config/")]
    [InlineData("config//a.toml")]
    [InlineData("CON")]
    [InlineData("CON/a.toml")]
    [InlineData("config/NUL.toml")]
    [InlineData("a.elf.")]
    [InlineData("config./a.toml")]
    [InlineData("a b.elf")]
    [InlineData("confíg/a.toml")]
    public void Recipe_path_refuses_anything_else(string path) => Assert.NotNull(AppNames.CheckRecipePath(path));
}
