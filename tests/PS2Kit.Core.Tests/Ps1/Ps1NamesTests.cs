using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1NamesTests
{
    private static Ps1Game Game(string name, int discs) =>
        new("C:\\x\\" + name + ".cue", name, Ps1Names.OplTitle(name),
            Enumerable.Range(1, discs)
                .Select(n => new Ps1Disc(n, Ps1SourceKind.Cue, $"C:\\x\\{name} (Disc {n}).cue", 0x100000, DateTime.UtcNow))
                .ToList(),
            null, null);

    [Fact]
    public void AsciiAndCapped()
    {
        Assert.Equal("Pokemon Edicao Azul Acao", Ps1Names.FileBase("Pokémon Edição Azul: Ação"));

        var longName = "Abcdefghij Abcdefghij Abcdefghij Abcdefghij Abc Abcdefghijkl"; // 60 chars, space at index 47
        Assert.Equal(60, longName.Length);
        Assert.Equal("Abcdefghij Abcdefghij Abcdefghij Abcdefghij Abc", Ps1Names.FileBase(longName));
        Assert.Equal(48, Ps1Names.FileBase(new string('a', 60)).Length);

        Assert.Equal("Street Fighter Alpha 3", Ps1Names.OplTitle("Street Fighter Alpha 3 (USA)"));
    }

    [Fact]
    public void FileBaseReplacesFatForbiddenCharacters() =>
        Assert.Equal("A B C D E F G H I J", Ps1Names.FileBase("A\\B/C:D*E?F\"G<H>I|J"));

    [Fact]
    public void OplTitleRemovesBracketsAndCollapsesSpaces() =>
        Assert.Equal("Final Fantasy VII", Ps1Names.OplTitle("Final Fantasy VII [SCUS-94163]  (USA) (v1.1)"));

    [Fact]
    public void BaseNameStripsDiscAndTrack()
    {
        Assert.Equal("Final Fantasy VIII (USA)", Ps1Names.BaseName("Final Fantasy VIII (USA) (Disc 2)"));
        Assert.Equal("Final Fantasy VIII (Brasil)", Ps1Names.BaseName("Final Fantasy VIII (Brasil) (disco 3)"));
        Assert.Equal("Road Rash 3D (USA)", Ps1Names.BaseName("Road Rash 3D (USA) (Track 1)"));
    }

    [Fact]
    public void VcdAndElfNames()
    {
        var one = Game("Road Rash 3D (USA)", 1);
        Assert.Equal("Road Rash 3D (USA).VCD", Ps1Names.VcdFileName(one, 1));
        Assert.Equal("XX.Road Rash 3D (USA).ELF", Ps1Names.ElfName(one));

        var many = Game("Final Fantasy VIII (USA)", 4);
        Assert.Equal("D2_Final Fantasy VIII (USA).VCD", Ps1Names.VcdFileName(many, 2));
        Assert.Equal("XX.D1_Final Fantasy VIII (USA).ELF", Ps1Names.ElfName(many));
    }
}
