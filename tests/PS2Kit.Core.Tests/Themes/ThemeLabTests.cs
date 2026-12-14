using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Net;
using PS2Kit.Core.Themes;
using static PS2Kit.Core.Tests.Themes.TestThemes;

namespace PS2Kit.Core.Tests.Themes;

public sealed class ThemeLabTests
{
    private const string Site = "https://themelabps.pages.dev/";
    private static readonly string Sum = new('a', 64);

    private static string Own(string ps2 = "", string extra = "") => $$"""
        {"slug":"neon","nome":"Noite Neon","autor":"SrCortez","licenca":"CC BY 4.0","genero":{"pt":"Cidade","en":"City"},
         "comentario":{"pt":"Um beco.","en":"An alley."},"pagina":"{{Site}}tema/neon/"{{extra}},
         "ps3":{"arquivo":"a.p3t","bytes":1,"sha256":"{{Sum}}","url":"{{Site}}a.p3t"},
         "ps2":{{(ps2.Length > 0 ? ps2 : $$"""{"arquivo":"thm_Neon.zip","bytes":500,"sha256":"{{Sum}}","conferido":false,"pasta":"thm_Neon","url":"{{Site}}arquivos/thm_Neon.zip","previa":"{{Site}}p.jpg"}""")}}}
        """;

    private static string Fan(string console = "ps2", string author = "\"GASPAR\"", string url = Site + "t/a.zip", string file = "a-opl.zip") =>
        $$"""{"slug":"{{file}}","nome":"Alternativo","autor":{{author}},"console":"{{console}}","arquivo":"{{file}}","bytes":700,"sha256":"{{Sum}}","url":"{{url}}","previa":"{{Site}}b.jpg"}""";

    private static string Catalog(string own = "", string fans = "", int format = 1) => $$"""{"formato":{{format}},"temas":[{{own}}],"deFas":[{{fans}}]}""";

    private static IReadOnlyList<CatalogTheme> Parse(string json) => ThemeCatalog.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Own_theme_is_read_with_credit_and_licence()
    {
        var t = Assert.Single(Parse(Catalog(Own())));
        Assert.Equal(("Noite Neon", "SrCortez", "CC BY 4.0", "Cidade", "Um beco.", false, (bool?)false, "thm_Neon", 500L),
            (t.Name, t.Author, t.License, t.Genre, t.Comment, t.ByFan, t.Checked, t.Folder, t.Size));
        Assert.Equal(Site + "p.jpg", t.Preview!.AbsoluteUri);
        Assert.Equal(Site + "tema/neon/", t.Page!.AbsoluteUri);
    }

    [Fact]
    public void Only_themes_for_the_PS2_are_listed()
    {
        var list = Parse(Catalog(Own(ps2: "null") + "," + Own(), Fan("ps3", file: "x.p3t") + "," + Fan("ps3", file: "y.zip") + "," + Fan()));
        Assert.Equal([("Noite Neon", false), ("Alternativo", true)], list.Select(t => (t.Name, t.ByFan)));
    }

    [Fact]
    public void Fan_theme_without_licence_or_author_keeps_them_empty()
    {
        var t = Assert.Single(Parse(Catalog(fans: Fan(author: "null"))));
        Assert.Null(t.License);
        Assert.Null(t.Author);
        Assert.Null(t.Checked);
    }

    [Theory]
    [InlineData("http://themelabps.pages.dev/t/a.zip")]
    [InlineData("https://outro.example/t/a.zip")]
    [InlineData("https://themelabps.pages.dev@outro.example/a.zip")]
    [InlineData("https://themelabps.pages.dev:444/a.zip")]
    [InlineData("file:///C:/a.zip")]
    public void File_of_another_site_is_left_out(string url) => Assert.Empty(Parse(Catalog(fans: Fan(url: url))));

    [Theory]
    [InlineData("\"bytes\":700", "\"bytes\":0")]
    [InlineData("\"bytes\":700", "\"bytes\":99999999999")]
    [InlineData("\"bytes\":700", "\"bytes\":\"x\"")]
    [InlineData("\"sha256\":\"a", "\"sha256\":\"z")]
    [InlineData("\"nome\":\"Alternativo\"", "\"nome\":5")]
    [InlineData("a-opl.zip", "a-opl.elf")]
    public void Broken_item_is_skipped_and_the_others_stay(string from, string to) =>
        Assert.Equal(["Noite Neon"], Parse(Catalog(Own(), Fan().Replace(from, to) + ",7,null")).Select(t => t.Name));

    [Fact]
    public void Unreadable_and_newer_catalogues_are_told_apart()
    {
        foreach (var bad in new[] { "<html>", "[]", "{}", """{"formato":1,"temas":5}""" })
            Assert.Contains("não veio como esperado", Assert.Throws<ThemeLabException>(() => Parse(bad)).Message);
        Assert.Contains("versão mais nova do PS2 Kit", Assert.Throws<ThemeLabException>(() => Parse(Catalog(format: 2))).Message);
        Assert.Empty(Parse("""{"formato":1,"temas":[]}"""));   // no "deFas" at all is fine
    }

    // ---- the site ----

    private sealed class FakeHttp(Func<Uri, HttpResult> answer) : IHttpSource
    {
        public List<string> Asked { get; } = [];
        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Asked.Add(uri.AbsoluteUri);
            return Task.FromResult(answer(uri));
        }
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => Task.FromResult(true);
    }

    private static CatalogTheme ThemeOf(byte[] zip) => Parse(Catalog(fans: Fan()))[0] with { Size = zip.Length, Sha256 = Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant() };

    [Fact]
    public async Task Download_opens_the_theme_only_when_size_and_sum_match()
    {
        var zip = ZipBytes(("thm_Azul/conf_theme.cfg", ConfigBytes));
        var lab = new ThemeLab(new FakeHttp(_ => new HttpResult(200, zip)));
        using (var p = await lab.DownloadAsync(ThemeOf(zip), null, default)) Assert.Equal("Azul", Assert.Single(p.Themes).Name);

        var other = ThemeOf(zip) with { Sha256 = new string('0', 64) };
        Assert.Contains("não é o que o ThemeLab PS publicou", (await Assert.ThrowsAsync<ThemeLabException>(() => lab.DownloadAsync(other, null, default))).Message);
        foreach (var size in new[] { zip.Length - 1, zip.Length + 1 })
            await Assert.ThrowsAsync<ThemeLabException>(() => lab.DownloadAsync(ThemeOf(zip) with { Size = size }, null, default));
    }

    [Fact]
    public async Task Offline_and_missing_have_their_own_texts()
    {
        var off = new ThemeLab(new FakeHttp(_ => throw new HttpRequestException("x")));
        Assert.Contains("internet", (await Assert.ThrowsAsync<ThemeLabException>(() => off.ListAsync(default))).Message);
        var gone = new ThemeLab(new FakeHttp(_ => new HttpResult(404, null)));
        Assert.Contains("404", (await Assert.ThrowsAsync<ThemeLabException>(() => gone.ListAsync(default))).Message);
        Assert.Null(await off.PreviewAsync(ThemeOf([1]), default));
        Assert.Null(await gone.PreviewAsync(ThemeOf([1]), default));
    }

    [Fact]
    public async Task List_asks_only_the_catalogue_and_cancel_is_not_an_error()
    {
        var http = new FakeHttp(_ => new HttpResult(200, Encoding.UTF8.GetBytes(Catalog(Own()))));
        Assert.Single(await new ThemeLab(http).ListAsync(default));
        Assert.Equal([ThemeCatalog.Address.AbsoluteUri], http.Asked);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ThemeLab(http).ListAsync(new CancellationToken(true)));
    }
}
