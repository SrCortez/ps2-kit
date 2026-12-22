using System.Text;
using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

/// <summary>The list of translations read field by field: everything in it is untrusted, one bad entry never takes the others.</summary>
public sealed class TranslationCatalogTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Hosts = """["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com", "raw.githubusercontent.com"]""";

    internal static string Entry(string crc = "1A2B3C4D", string group = "Grupo Teste", string version = "1.0", int progress = 100,
        string url = "https://github.com/SrCortez/traducoes-snes/releases/download/v1/jogo.bps", string kind = "bps", long bytes = 1234,
        string sha = Sha, string authorization = "própria", string page = "https://github.com/SrCortez/traducoes-snes",
        bool withDownload = true, string extra = "") =>
        $$"""
        {
          "jogo": "Jogo de Teste", "crcRom": "{{crc}}", "semCabecalho": true, "grupo": "{{group}}", "versao": "{{version}}",
          "progresso": {{progress}}, "pagina": "{{page}}", "autorizacao": "{{authorization}}"{{extra}}
          {{(withDownload ? $$""", "download": { "url": "{{url}}", "bytes": {{bytes}}, "sha256": "{{sha}}", "tipo": "{{kind}}" }""" : "")}}
        }
        """;

    internal static byte[] Catalog(params string[] entries) => Catalog(1, Hosts, entries);

    internal static byte[] Catalog(int format, string hosts, params string[] entries) =>
        Encoding.UTF8.GetBytes($$"""{ "formato": {{format}}, "hosts": {{hosts}}, "traducoes": [ {{string.Join(",", entries)}} ] }""");

    [Fact]
    public void Reads_an_entry_with_a_download()
    {
        var t = Assert.Single(TranslationCatalog.Parse(Catalog(Entry())));
        Assert.Equal("Jogo de Teste", t.Game);
        Assert.Equal(0x1A2B3C4Du, t.RomCrc);
        Assert.Equal("Grupo Teste", t.Group);
        Assert.Equal("1.0", t.Version);
        Assert.Equal(100, t.Progress);
        Assert.Equal(new Uri("https://github.com/SrCortez/traducoes-snes"), t.Page);
        var d = Assert.IsType<TranslationDownload>(t.Download);
        Assert.Equal(new Uri("https://github.com/SrCortez/traducoes-snes/releases/download/v1/jogo.bps"), d.Url);
        Assert.Equal(1234, d.Bytes);
        Assert.Equal(Sha, d.Sha256);
        Assert.Equal("bps", d.Kind);
        Assert.Equal(TranslationCatalog.AllowedHosts, d.Hosts);
    }

    [Fact]
    public void The_address_and_the_hosts_of_the_program_are_fixed()
    {
        Assert.Equal(new Uri("https://raw.githubusercontent.com/SrCortez/traducoes-snes/main/catalogo.json"), TranslationCatalog.Address);
        Assert.Equal(["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com", "raw.githubusercontent.com"],
            TranslationCatalog.AllowedHosts);
    }

    [Fact]
    public void An_entry_without_download_is_only_a_notice()
    {
        var t = Assert.Single(TranslationCatalog.Parse(Catalog(Entry(withDownload: false))));
        Assert.Null(t.Download);
        Assert.NotNull(t.Page);
    }

    [Theory]
    [InlineData("nenhuma")]
    [InlineData(" Nenhuma ")]
    [InlineData("nenhuma (esperando resposta)")]
    [InlineData("Não autorizou")]
    [InlineData("pedido enviado por e-mail em 20/12/2026, sem resposta")]
    [InlineData("autorizadora: não respondeu")]
    public void A_group_that_did_not_authorize_is_never_downloaded(string authorization)
    {
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(Entry(authorization: authorization)))).Download);
    }

    [Theory]
    [InlineData("própria")]
    [InlineData("Autorizado: e-mail de 20/12/2026")]
    [InlineData("autorizada na issue 12, 20/12/2026")]
    public void A_clear_yes_is_downloaded(string authorization) =>
        Assert.NotNull(Assert.Single(TranslationCatalog.Parse(Catalog(Entry(authorization: authorization)))).Download);

    [Fact]
    public void Half_a_character_drops_only_that_entry() =>
        Assert.Equal("Boa", Assert.Single(TranslationCatalog.Parse(Catalog(Entry(group: "\\ud800"), Entry(group: "Boa")))).Group);

    [Fact]
    public void Without_authorization_it_is_never_downloaded()
    {
        var json = Entry().Replace("\"autorizacao\": \"própria\"", "\"outra\": 1", StringComparison.Ordinal);
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(json))).Download);
    }

    [Fact]
    public void A_newer_format_asks_to_update_the_program()
    {
        var e = Assert.Throws<TranslationCatalogException>(() => TranslationCatalog.Parse(Catalog(2, Hosts, Entry())));
        Assert.True(e.TooNew);
        Assert.Contains("Atualize o PS2 Kit", e.Message);
    }

    [Theory]
    [InlineData("{ nada")]
    [InlineData("[]")]
    [InlineData("""{ "formato": "1", "traducoes": [] }""")]
    [InlineData("""{ "formato": 1 }""")]
    [InlineData("""{ "formato": 0, "traducoes": [] }""")]
    [InlineData("")]
    public void Broken_json_gives_a_clear_error(string json)
    {
        var e = Assert.Throws<TranslationCatalogException>(() => TranslationCatalog.Parse(Encoding.UTF8.GetBytes(json)));
        Assert.False(e.TooNew);
        Assert.Equal(TranslationCatalog.UnreadableText, e.Message);
    }

    [Fact]
    public void Text_that_is_not_utf8_gives_the_same_clear_error()
    {
        var bytes = Encoding.Latin1.GetBytes("""{ "formato": 1, "hosts": [], "traducoes": [ { "jogo": "Ação" } ] }""");
        Assert.Throws<TranslationCatalogException>(() => TranslationCatalog.Parse(bytes));
    }

    [Fact]
    public void A_bom_at_the_start_is_accepted()
    {
        Assert.Single(TranslationCatalog.Parse([0xEF, 0xBB, 0xBF, .. Catalog(Entry())]));
    }

    [Theory]
    [InlineData("https://example.com/jogo.bps")]
    [InlineData("https://github.com.example.com/jogo.bps")]
    [InlineData("https://usuario:senha@github.com/jogo.bps")]
    [InlineData("https://github.com:8443/jogo.bps")]
    [InlineData("ftp://github.com/jogo.bps")]
    [InlineData("file:///C:/jogo.bps")]
    [InlineData("jogo.bps")]
    public void A_host_outside_the_list_becomes_a_notice(string url)
    {
        var t = Assert.Single(TranslationCatalog.Parse(Catalog(Entry(url: url))));
        Assert.Null(t.Download);
    }

    [Fact]
    public void Http_without_s_becomes_a_notice()
    {
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(Entry(url: "http://github.com/x/jogo.bps")))).Download);
    }

    [Fact]
    public void The_host_must_be_in_both_lists()
    {
        // Allowed by the program, but the catalogue itself does not name it.
        var narrow = Catalog(1, """["github.com"]""", Entry(url: "https://objects.githubusercontent.com/x/jogo.bps"), Entry(group: "B"));
        var list = TranslationCatalog.Parse(narrow);
        Assert.Null(list.Single(t => t.Group == "Grupo Teste").Download);
        Assert.Equal(["github.com"], list.Single(t => t.Group == "B").Download!.Hosts);

        // Named by the catalogue, but not by the program.
        var wide = Catalog(1, """["github.com", "example.com"]""", Entry(url: "https://example.com/jogo.bps"));
        Assert.Null(Assert.Single(TranslationCatalog.Parse(wide)).Download);

        // No list at all: nothing is downloaded.
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(1, "\"github.com\"", Entry()))).Download);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef00")]
    public void An_invalid_sha_becomes_a_notice(string sha)
    {
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(Entry(sha: sha)))).Download);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(16L * 1024 * 1024 + 1)]
    public void A_size_out_of_range_becomes_a_notice(long bytes)
    {
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(Entry(bytes: bytes)))).Download);
    }

    [Theory]
    [InlineData("exe")]
    [InlineData("")]
    [InlineData("rar")]
    public void An_unknown_kind_becomes_a_notice(string kind)
    {
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(Entry(kind: kind)))).Download);
    }

    [Fact]
    public void Kind_and_sha_are_read_in_any_case()
    {
        var d = Assert.Single(TranslationCatalog.Parse(Catalog(Entry(kind: "ZIP", sha: Sha.ToUpperInvariant())))).Download!;
        Assert.Equal("zip", d.Kind);
        Assert.Equal(Sha, d.Sha256);
    }

    [Theory]
    [InlineData("http://github.com/grupo")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("https://usuario@site.com/")]
    public void A_page_that_is_not_https_is_not_kept(string page)
    {
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(Entry(page: page)))).Page);
    }

    [Fact]
    public void An_entry_with_a_header_is_ignored()
    {
        var json = Entry().Replace("\"semCabecalho\": true", "\"semCabecalho\": false", StringComparison.Ordinal);
        Assert.Equal("Outro", Assert.Single(TranslationCatalog.Parse(Catalog(json, Entry(group: "Outro")))).Group);
        var missing = Entry().Replace("\"semCabecalho\": true,", "", StringComparison.Ordinal);
        Assert.Empty(TranslationCatalog.Parse(Catalog(missing)));
    }

    [Theory]
    [InlineData("1A2B3C")]
    [InlineData("XYZ12345")]
    [InlineData("0x1A2B3C4D")]
    [InlineData("")]
    public void A_bad_crc_drops_only_that_entry(string crc)
    {
        var t = Assert.Single(TranslationCatalog.Parse(Catalog(Entry(crc: crc), Entry(group: "Boa"))));
        Assert.Equal("Boa", t.Group);
    }

    [Fact]
    public void Wrong_types_huge_texts_and_control_characters_drop_only_that_entry()
    {
        var entries = new[]
        {
            """{ "jogo": 5, "crcRom": "1A2B3C4D", "semCabecalho": true, "grupo": "X" }""",
            """{ "jogo": "J", "crcRom": "1A2B3C4D", "semCabecalho": true, "grupo": ["X"] }""",
            "7",
            "null",
            $$"""{ "jogo": "J", "crcRom": "1A2B3C4D", "semCabecalho": true, "grupo": "{{new string('x', 5000)}}" }""",
            """{ "jogo": "J\u0007ogo", "crcRom": "1A2B3C4D", "semCabecalho": true, "grupo": "X" }""",
            """{ "jogo": "J", "crcRom": "1A2B3C4D", "semCabecalho": true, "grupo": "Gru\u202Epo" }""",
            Entry(group: "Boa"),
        };
        var t = Assert.Single(TranslationCatalog.Parse(Catalog(entries)));
        Assert.Equal("Boa", t.Group);
    }

    [Fact]
    public void A_download_of_the_wrong_type_becomes_a_notice()
    {
        var json = Entry(withDownload: false, extra: """, "download": "https://github.com/x.bps" """);
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(json))).Download);
        var bytesAsText = Entry().Replace("\"bytes\": 1234", "\"bytes\": \"1234\"", StringComparison.Ordinal);
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(bytesAsText))).Download);
    }

    [Fact]
    public void Progress_out_of_range_or_missing_is_not_shown()
    {
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(Entry(progress: 250)))).Progress);
        var missing = Entry().Replace("\"progresso\": 100,", "", StringComparison.Ordinal);
        Assert.Null(Assert.Single(TranslationCatalog.Parse(Catalog(missing))).Progress);
    }

    [Fact]
    public void Duplicates_are_listed_once()
    {
        Assert.Single(TranslationCatalog.Parse(Catalog(Entry(), Entry(), Entry(group: "grupo teste"))));
    }

    [Fact]
    public void For_puts_100_percent_and_newest_first()
    {
        var list = TranslationCatalog.Parse(Catalog(
            Entry(group: "Velha", version: "1.2", progress: 100),
            Entry(group: "Parcial", version: "3.0", progress: 80),
            Entry(group: "Nova", version: "1.10", progress: 100),
            Entry(group: "Aviso", version: "9.0", progress: 100, withDownload: false),
            Entry(group: "Outra ROM", crc: "FFFFFFFF")));

        var forRom = TranslationCatalog.For(list, 0x1A2B3C4D);

        Assert.Equal(["Nova", "Velha", "Parcial", "Aviso"], forRom.Select(t => t.Group));
        Assert.Empty(TranslationCatalog.For(list, 0x12345678));
    }

    [Fact]
    public void A_crc_in_lower_case_is_the_same()
    {
        Assert.Equal(0xABCDEF01u, Assert.Single(TranslationCatalog.Parse(Catalog(Entry(crc: "abcdef01")))).RomCrc);
    }

    [Fact]
    public void Too_many_entries_are_cut_not_refused()
    {
        var many = Enumerable.Range(0, TranslationCatalog.MaxEntries + 10).Select(i => Entry(crc: i.ToString("X8"))).ToArray();
        Assert.Equal(TranslationCatalog.MaxEntries, TranslationCatalog.Parse(Catalog(many)).Count);
    }
}
