using System.Text;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1TitleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-title-" + Guid.NewGuid().ToString("N"));
    public Ps1TitleTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Cfg => Path.Combine(_dir, "title.cfg");

    [Fact]
    public void Only_the_title_line_changes()
    {
        File.WriteAllText(Cfg, "title=Velho\r\nboot=XX.a.ELF\r\n");
        Ps1Title.Write(_dir, "  Novo (BR) ");
        Assert.Equal("title=Novo (BR)\r\nboot=XX.a.ELF\r\n", File.ReadAllText(Cfg));
        Assert.False(File.ReadAllBytes(Cfg).AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
    }

    [Fact]
    public void Key_is_case_insensitive_and_lf_is_kept()
    {
        File.WriteAllText(Cfg, "boot=XX.a.ELF\nTitle=Velho\n");
        Ps1Title.Write(_dir, "Novo");
        Assert.Equal("boot=XX.a.ELF\ntitle=Novo\n", File.ReadAllText(Cfg));
    }

    [Fact]
    public void Missing_title_line_is_added_first()
    {
        File.WriteAllText(Cfg, "boot=XX.a.ELF\n");
        Ps1Title.Write(_dir, "Novo");
        Assert.Equal("title=Novo\nboot=XX.a.ELF\n", File.ReadAllText(Cfg));
    }

    [Fact]
    public void Newlines_in_the_title_are_dropped()
    {
        File.WriteAllText(Cfg, "title=A\nboot=B\n");
        Ps1Title.Write(_dir, "No\r\nvo");
        Assert.Equal("title=Novo\nboot=B\n", File.ReadAllText(Cfg));
    }

    [Fact]
    public void Write_refuses_a_title_that_fails_the_check()
    {
        File.WriteAllText(Cfg, "title=A\n");
        var e = Assert.Throws<ArgumentException>(() => Ps1Title.Write(_dir, "  "));
        Assert.Equal("Digite um nome.", e.Message);
        Assert.Throws<ArgumentException>(() => Ps1Title.Write(_dir, new string('a', 65)));
        Assert.Equal("title=A\n", File.ReadAllText(Cfg));
    }

    [Fact]
    public void Missing_file_throws() =>
        Assert.Throws<FileNotFoundException>(() => Ps1Title.Write(_dir, "x"));

    [Fact]
    public void Check_rejects_empty_and_too_long()
    {
        Assert.Null(Ps1Title.Check("Abc"));
        Assert.Equal("Digite um nome.", Ps1Title.Check("   "));
        Assert.Null(Ps1Title.Check(new string('a', 64)));
        Assert.Equal("O nome passa do limite do OPL. Use um nome mais curto.", Ps1Title.Check(new string('a', 65)));
        Assert.Equal("O nome passa do limite do OPL. Use um nome mais curto.", Ps1Title.Check(new string('ã', 33)));
    }

    [Fact]
    public void Read_gives_the_title()
    {
        Assert.Null(Ps1Title.Read(_dir));
        File.WriteAllText(Cfg, "boot=B\r\ntitle=Meu Jogo \r\n");
        Assert.Equal("Meu Jogo", Ps1Title.Read(_dir));
    }
}
