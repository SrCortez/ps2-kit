using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Client;

public sealed class GameListCsvTests
{
    private static InstalledGame G(string? code, string title, GameStorage s, long bytes) =>
        new(code is null ? null : new GameCode(code), title, s, "x", bytes, []);

    [Fact]
    public void Header_and_rows() =>
        Assert.Equal("Título;Código;Tipo;Tamanho (GB)\r\nGOD HAND;SLUS_215.03;DVD;1,46\r\n",
            GameListCsv.Build([G("SLUS_215.03", "GOD HAND", GameStorage.IsoDvd, 1567686656)]));

    [Fact]
    public void No_sep_line() => Assert.DoesNotContain("sep=", GameListCsv.Build([G("SLUS_215.03", "A", GameStorage.IsoDvd, 1)]));

    [Fact]
    public void Semicolon_and_quotes_are_escaped()
    {
        var csv = GameListCsv.Build([G("SLUS_215.03", "Ação; \"X\"", GameStorage.Ul, 0)]);
        Assert.Contains("\r\n\"Ação; \"\"X\"\"\";SLUS_215.03;ul;0,00\r\n", csv);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+55 Futebol", "'+55 Futebol")]
    [InlineData("-Jogo", "'-Jogo")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("=A1;\"x\"", "\"'=A1;\"\"x\"\"\"")]
    [InlineData("Ratchet - Clank", "Ratchet - Clank")]
    public void Title_that_looks_like_a_formula_is_written_as_text(string title, string cell)
    {
        // B-13: a title from the stick's file name or ul.cfg must never run as a formula when the list opens in Excel.
        var csv = GameListCsv.Build([G("SLUS_215.03", title, GameStorage.IsoDvd, 0)]);
        Assert.Contains("\r\n" + cell + ";SLUS_215.03;DVD;", csv);
    }

    [Fact]
    public void Null_code_is_a_dash() =>
        Assert.Contains("\r\nPS1 Foo;—;PS1;", GameListCsv.Build([G(null, "PS1 Foo", GameStorage.Ps1, 1)]));

    [Fact]
    public void Save_writes_utf8_with_bom()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ps2kit-csv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "lista.csv");
            GameListCsv.Save(path, [G("SLUS_215.03", "Ação", GameStorage.IsoCd, 1)]);
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
            Assert.StartsWith("Título;Código", System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
            Assert.Single(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
