using System.IO.Compression;
using System.Text;
using PS2Kit.Core.Games;
using PS2Kit.Core.Redump;

namespace PS2Kit.Core.Tests.Redump;

/// <summary>Every list here is written by the test, with made-up names and sums: no Redump data in the repository.</summary>
public sealed class RedumpListTests : IDisposable
{
    internal const string Md5A = "0123456789abcdef0123456789abcdef";
    internal const string Md5B = "fedcba9876543210fedcba9876543210";
    internal const string Md5C = "00000000000000000000000000000abc";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-redump-" + Guid.NewGuid().ToString("N"));
    public RedumpListTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    internal static string Xml(string system = "Sony - PlayStation 2", string version = "2026-12-17 04-20-45", string? games = null) => $"""
        <?xml version="1.0"?>
        <datafile>
          <header><name>{system}</name><description>{system}</description><version>{version}</version></header>
          {games ?? $"""
          <game name="Jogo Inventado (Brasil)"><rom name="Jogo Inventado (Brasil).iso" size="4700000000" crc="01234567" md5="{Md5A}" sha1="x"/></game>
          <game name="Outro Jogo (Europa)"><rom name="Outro Jogo (Europa).iso" size="4700000000" crc="89abcdef" md5="{Md5B.ToUpperInvariant()}"/></game>
          """}
        </datafile>
        """;

    private static RedumpList Read(string xml) => RedumpList.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    private const long Dvd = 4_700_000_000, Cd = 600_000_000;

    [Fact]
    public void Finds_by_md5_in_any_case()
    {
        var list = Read(Xml());
        Assert.Equal(2, list.Games);
        Assert.Equal("2026-12-17 04-20-45", list.Version);
        var a = list.Find(Md5A.ToUpperInvariant(), Dvd);
        Assert.Equal(RedumpVerdict.Known, a.Verdict);
        Assert.Equal(["Jogo Inventado (Brasil)"], a.Names);
        Assert.Equal(RedumpVerdict.Known, list.Find(Md5B, Dvd).Verdict);
    }

    [Fact]
    public void The_same_md5_in_two_games_gives_both_names()
    {
        var list = Read(Xml(games: $"""
            <game name="Um"><rom name="a.iso" size="1" md5="{Md5A}"/></game>
            <game name="Dois"><rom name="b.iso" size="1" md5="{Md5A}"/></game>
            """));
        Assert.Equal(["Um", "Dois"], list.Find(Md5A, Dvd).Names);
    }

    [Fact]
    public void A_dvd_not_in_the_list_is_different()
    {
        var a = Read(Xml()).Find(Md5C, Dvd);
        Assert.Equal(RedumpVerdict.Different, a.Verdict);
        Assert.Empty(a.Names);
    }

    [Fact]
    public void A_cd_not_in_the_list_cannot_be_compared() =>
        Assert.Equal(RedumpVerdict.NotComparable, Read(Xml()).Find(Md5C, Cd).Verdict);

    [Fact]
    public void A_cd_size_image_that_is_in_the_list_is_known() =>
        Assert.Equal(RedumpVerdict.Known, Read(Xml()).Find(Md5A, Cd).Verdict);

    [Fact]
    public void The_limit_is_the_one_of_the_disc_inspector()
    {
        var list = Read(Xml());
        Assert.Equal(RedumpVerdict.NotComparable, list.Find(Md5C, DiscInspector.CdMaxBytes).Verdict);
        Assert.Equal(RedumpVerdict.Different, list.Find(Md5C, DiscInspector.CdMaxBytes + 1).Verdict);
    }

    [Fact]
    public void Entries_without_a_good_md5_are_skipped()
    {
        var list = Read(Xml(games: $"""
            <game name="Sem md5"><rom name="a.iso" size="1"/></game>
            <game name="Curto"><rom name="b.iso" size="1" md5="0123"/></game>
            <game name="Letras"><rom name="c.iso" size="1" md5="zz23456789abcdef0123456789abcdef"/></game>
            <game name="Bom"><rom name="d.iso" size="1" md5="{Md5A}"/></game>
            """));
        Assert.Equal(1, list.Games);
        Assert.Equal(["Bom"], list.Find(Md5A, Dvd).Names);
    }

    [Fact]
    public void A_list_without_any_good_entry_is_refused()
    {
        var e = Assert.Throws<RedumpListException>(() => Read(Xml(games: """<game name="x"><rom name="a.iso" md5="1"/></game>""")));
        Assert.Equal(RedumpListException.NotAListText, e.Message);
    }

    [Fact]
    public void A_list_of_another_console_is_refused_with_its_name()
    {
        var e = Assert.Throws<RedumpListException>(() => Read(Xml(system: "Sega - Dreamcast")));
        Assert.Equal("Esta lista é de outro videogame (Sega - Dreamcast). Escolha a lista do PlayStation 2.", e.Message);
    }

    [Fact]
    public void A_list_without_a_header_is_refused() =>
        Assert.Throws<RedumpListException>(() => Read($"""<datafile><game name="a"><rom md5="{Md5A}"/></game></datafile>"""));

    [Theory]
    [InlineData("isto não é xml")]
    [InlineData("")]
    [InlineData("<datafile><header><name>Sony - PlayStation 2</name></header>")]
    public void Text_that_is_not_xml_is_refused(string text)
    {
        var e = Assert.Throws<RedumpListException>(() => Read(text));
        Assert.Equal(RedumpListException.NotAListText, e.Message);
    }

    [Fact]
    public void A_doctype_is_ignored_and_nothing_is_fetched()
    {
        var missing = Path.Combine(_dir, "nao-existe.dtd");
        var xml = Xml().Replace("<datafile>", $"""<!DOCTYPE datafile SYSTEM "file:///{missing.Replace('\\', '/')}"><datafile>""");
        Assert.Equal(2, Read(xml).Games);
        Assert.False(File.Exists(missing));
    }

    [Fact]
    public void Entity_expansion_is_refused()
    {
        var xml = """
            <?xml version="1.0"?>
            <!DOCTYPE datafile [<!ENTITY a "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">]>
            <datafile><header><name>Sony - PlayStation 2 &b;</name></header>
            <game name="g"><rom name="a.iso" md5="0123456789abcdef0123456789abcdef"/></game></datafile>
            """;
        Assert.Throws<RedumpListException>(() => Read(xml));
    }

    [Fact]
    public void Too_many_files_is_refused()
    {
        var sb = new StringBuilder();
        for (int i = 0; i <= RedumpList.MaxFiles; i++) sb.Append($"<game name=\"g{i}\"><rom md5=\"{Md5A}\"/></game>");
        var e = Assert.Throws<RedumpListException>(() => Read(Xml(games: sb.ToString())));
        Assert.Equal(RedumpListException.NotAListText, e.Message);
    }

    /// <summary>Gives an endless run of spaces after a valid start, without holding it in memory.</summary>
    private sealed class EndlessSpaces(byte[] start) : Stream
    {
        private long _pos;
        public long Given => _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++, _pos++) buffer[offset + i] = _pos < start.Length ? start[_pos] : (byte)' ';
            return count;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void More_than_the_limit_is_refused()
    {
        var src = new EndlessSpaces(Encoding.UTF8.GetBytes("<datafile><header><name>Sony - PlayStation 2</name></header>"));
        var e = Assert.Throws<RedumpListException>(() => RedumpList.Read(src));
        Assert.Equal(RedumpListException.NotAListText, e.Message);
        Assert.True(src.Given <= RedumpList.MaxBytes + 1024 * 1024, $"leu {src.Given}");
    }

    [Fact]
    public void Cancelling_stops_the_reading()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            RedumpList.Read(new MemoryStream(Encoding.UTF8.GetBytes(Xml())), cts.Token));
    }

    private string ZipWith(params (string Name, string Text)[] entries)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(Encoding.UTF8.GetBytes(text));
        }
        return path;
    }

    [Fact]
    public void A_zip_with_one_list_is_read()
    {
        var list = RedumpList.ReadFile(ZipWith(("Sony - PlayStation 2 (2026).dat", Xml()), ("leia.txt", "x")));
        Assert.Equal(2, list.Games);
    }

    [Fact]
    public void A_zip_with_two_is_refused()
    {
        var e = Assert.Throws<RedumpListException>(() => RedumpList.ReadFile(ZipWith(("a.dat", Xml()), ("b.xml", Xml()))));
        Assert.Equal(RedumpListException.NotAListText, e.Message);
    }

    [Fact]
    public void A_zip_with_a_broken_entry_list_is_refused()
    {
        var path = ZipWith(("lista.dat", Xml()));
        PS2Kit.Core.Tests.Packages.TestPackages.BreakZipEntryCount(path);
        var e = Assert.Throws<RedumpListException>(() => RedumpList.ReadFile(path));
        Assert.Equal(RedumpListException.NotAListText, e.Message);
        File.Delete(path); // released
    }

    [Fact]
    public void A_broken_zip_is_refused()
    {
        var path = Path.Combine(_dir, "ruim.zip");
        File.WriteAllText(path, "PK nada");
        Assert.Throws<RedumpListException>(() => RedumpList.ReadFile(path));
    }

    [Fact]
    public void A_dat_file_is_read()
    {
        var path = Path.Combine(_dir, "lista.dat");
        File.WriteAllText(path, Xml());
        Assert.Equal(2, RedumpList.ReadFile(path).Games);
    }
}
