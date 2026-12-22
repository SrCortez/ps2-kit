using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1FixTableTests
{
    private const string One =
        """{"versao":1,"correcoes":[{"pasta":"Crash Bash\\Crash Bash (Europe) (En,Fr,De,Es,It) (v1.0)","codigos":["SCES_028.34"]}]}""";

    [Fact]
    public void The_table_inside_the_program_reads_whole()
    {
        // Every entry of the file is kept: a badly written one would be dropped in silence.
        using var stream = typeof(Ps1FixTable).Assembly.GetManifestResourceStream(Ps1FixTable.ResourceName)!;
        using var doc = System.Text.Json.JsonDocument.Parse(stream);
        var written = doc.RootElement.GetProperty("correcoes").GetArrayLength();
        Assert.True(written > 100);
        Assert.Equal(written, Ps1FixTable.Load().Count);
    }

    [Fact]
    public void The_table_inside_the_program_knows_a_game_by_its_code()
    {
        var codes = Ps1FixTable.Load().CodesFor(@"X:\Pacote\POPS Game Fixes\Street Fighter Alpha 3 [All versions]");
        Assert.Contains(codes!, c => c.ToString() == "SLUS_008.21");
    }

    [Theory]
    [InlineData(@"C:\Pacote\Crash Bash\Crash Bash (Europe) (En,Fr,De,Es,It) (v1.0)")]
    [InlineData(@"D:\x\y\Fixes\Crash Bash\Crash Bash (Europe) (En,Fr,De,Es,It) (v1.0)")]
    [InlineData(@"C:\pacote\CRASH BASH\crash bash (europe) (en,fr,de,es,it) (v1.0)\")]
    public void A_folder_is_found_by_its_last_parts_whatever_level_was_chosen(string path)
    {
        var codes = Ps1FixTable.Parse(One).CodesFor(path);
        Assert.Equal("SCES_028.34", Assert.Single(codes!).Value);
    }

    [Theory]
    [InlineData(@"C:\Pacote\Crash Bash (Europe) (En,Fr,De,Es,It) (v1.0)")]   // the game folder above is another one
    [InlineData(@"C:\Pacote\Outro\Crash Bash (Europe) (En,Fr,De,Es,It) (v1.0)")]
    [InlineData(@"C:\Pacote\Crash Bash")]
    public void A_folder_whose_last_parts_differ_is_not_in_the_table(string path) =>
        Assert.Null(Ps1FixTable.Parse(One).CodesFor(path));

    [Fact]
    public void The_longest_entry_wins()
    {
        var t = Ps1FixTable.Parse("""
            {"versao":1,"correcoes":[
              {"pasta":"USA","codigos":["SLUS_000.01"]},
              {"pasta":"Jogo\\USA","codigos":["SLUS_000.02"]}]}
            """);
        Assert.Equal("SLUS_000.02", Assert.Single(t.CodesFor(@"C:\P\Jogo\USA")!).Value);
        Assert.Equal("SLUS_000.01", Assert.Single(t.CodesFor(@"C:\P\Outro\USA")!).Value);
    }

    [Fact]
    public void A_malformed_entry_drops_only_itself()
    {
        var t = Ps1FixTable.Parse("""
            {"versao":1,"correcoes":[
              {"pasta":"A","codigos":["SLUS_000.01"]},
              {"pasta":"B","codigos":["SLUS-00001"]},
              {"pasta":"C","codigos":["xyz"]},
              {"pasta":"D","codigos":[]},
              {"pasta":"..\\E","codigos":["SLUS_000.01"]},
              {"pasta":"C:\\F","codigos":["SLUS_000.01"]},
              {"pasta":"G\\\\H","codigos":["SLUS_000.01"]},
              {"pasta":"","codigos":["SLUS_000.01"]},
              {"pasta":5,"codigos":["SLUS_000.01"]},
              {"codigos":["SLUS_000.01"]},
              "texto",
              {"pasta":"I","codigos":"SLUS_000.01"},
              {"pasta":"J","codigos":["SLUS_000.01", 7]},
              {"pasta":"K","codigos":["SLES_000.02","SLES_000.03"]}]}
            """);
        Assert.Equal(2, t.Count);
        Assert.NotNull(t.CodesFor(@"C:\P\A"));
        Assert.Equal(2, t.CodesFor(@"C:\P\K")!.Count);
        Assert.Null(t.CodesFor(@"C:\P\B"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("não é json")]
    [InlineData("[]")]
    [InlineData("""{"versao":2,"correcoes":[{"pasta":"A","codigos":["SLUS_000.01"]}]}""")]
    [InlineData("""{"correcoes":[{"pasta":"A","codigos":["SLUS_000.01"]}]}""")]
    [InlineData("""{"versao":1,"correcoes":{}}""")]
    public void A_file_that_is_not_the_format_is_an_empty_table(string json) => Assert.Equal(0, Ps1FixTable.Parse(json).Count);
}
