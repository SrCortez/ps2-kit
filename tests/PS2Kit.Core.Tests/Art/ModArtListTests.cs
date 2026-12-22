using System.Text;
using PS2Kit.Core.Art;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Art;

/// <summary>Our list of mods and the code of the original game (<see cref="ModArtList"/>). Fake HTTP only.</summary>
public sealed class ModArtListTests : IDisposable
{
    private static readonly GameCode Mod = new("MALL_026.04");
    private static readonly GameCode Original = new("SLPS_256.75");
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "ps2kit-mods-" + Guid.NewGuid().ToString("N"));
    private string CacheFile => Path.Combine(_cache, "titles", ModArtList.ResourceName);

    public void Dispose() { try { Directory.Delete(_cache, true); } catch (IOException) { } }

    private static string Row(string code, string name, string original, string originalName) =>
        $$"""{ "codigo": "{{code}}", "nome": "{{name}}", "original": "{{original}}", "nomeOriginal": "{{originalName}}" }""";

    private static string Json(params string[] rows) => $$"""{ "versao": 1, "jogos": [ {{string.Join(", ", rows)}} ] }""";

    private static ModArtList Parse(params string[] rows) => ModArtList.TryParse(Encoding.UTF8.GetBytes(Json(rows)))!;

    private sealed class Titles(ModArtList mods, params (string Code, string Title)[] rows) : ITitleSearch
    {
        private readonly ArtByTitleTests.FakeTitles _titles = new(rows);
        public Task<ModArtList> ModsAsync(CancellationToken ct) => Task.FromResult(mods);
        public string? Find(GameCode code) => _titles.Find(code);
        public IReadOnlyList<GameCode> CodesWithTitle(string title) => _titles.CodesWithTitle(title);
    }

    private static IReadOnlyList<(GameCode Code, string? Name)> Sources(GameCode code, string? title, Titles titles) =>
        ArtByTitle.Sources(code, title, titles, titles.ModsAsync(default).Result);

    private static FakeHttpSource Serving(string body) => new FakeHttpSource().Respond(ProductInfo.ModArtListUrl, 200, body);

    /// <summary>The file people send changes to: every line must be one the program accepts, and none may contradict another.</summary>
    [Fact]
    public void The_list_of_the_repository_has_only_good_lines()
    {
        using var stream = typeof(ModArtList).Assembly.GetManifestResourceStream(ModArtList.ResourceName)!;
        using var doc = System.Text.Json.JsonDocument.Parse(stream);
        var list = ModArtList.LoadBuiltIn();

        Assert.Equal(doc.RootElement.GetProperty("jogos").GetArrayLength(), list.Entries.Count);
        Assert.All(list.Entries, e => Assert.True(e.Original is not null || e.Art is not null));
        Assert.All(list.Entries.Where(e => e.Original is not null),
            e => Assert.Matches("^(SLUS|SCUS|SLES|SCES|SLPS|SLPM|SCPS|SCAJ|SLKA|SCKA|SLAJ|PBPX|SCED|SLED)_", e.Original!.Value.Value));
        // A line whose art was refused would still be read (with its original), so the art must be all there.
        Assert.Equal(doc.RootElement.GetProperty("jogos").EnumerateArray().Count(j => j.TryGetProperty("artes", out _)),
            list.Entries.Count(e => e.Art is not null));
        Assert.Equal(list.Entries.Count, list.Entries.Select(e => (e.Code, TitleKey.Normalize(e.Name))).Distinct().Count());
        Assert.Equal(Original, list.FindByName(Mod, "Battle Stadium D.O.N (BR)")!.Original);
    }

    [Fact]
    public void A_mod_with_a_name_of_its_own_is_found_by_the_code()
    {
        var titles = new Titles(Parse(Row("MALL_026.04", "Batalha dos Heróis", "SLPS_256.75", "Battle Stadium D.O.N.")));
        Assert.Equal([(Original, "Battle Stadium D.O.N.")], Sources(Mod, "Anime Brasil 2026", titles));
        Assert.Equal([(Original, "Battle Stadium D.O.N.")], Sources(Mod, null, titles));
        Assert.Empty(Sources(new GameCode("MALL_999.99"), "Batalha dos Heróis", titles));
    }

    /// <summary>Another mod that reused the code but kept its own game's name: the name wins over the list.</summary>
    [Fact]
    public void The_name_of_the_game_comes_before_the_code_alone()
    {
        var titles = new Titles(Parse(Row("MALL_026.04", "Batalha", "SLPS_256.75", "Battle Stadium D.O.N.")), ("SLUS_200.01", "Jogo Teste"));
        Assert.Equal([new GameCode("SLUS_200.01"), Original], Sources(Mod, "Jogo Teste (BR)", titles).Select(s => s.Code));
        Assert.Equal([Original], Sources(Mod, "Batalha", titles).Select(s => s.Code));
    }

    [Fact]
    public void A_code_of_two_mods_needs_the_name()
    {
        var mods = Parse(Row("MALL_026.04", "Mod Um", "SLPS_256.75", "Original Um"), Row("MALL_026.04", "Mod Dois", "SLUS_200.01", "Original Dois"));
        Assert.Equal(new GameCode("SLUS_200.01"), mods.FindByName(Mod, "Mod Dois (BR)")!.Original);
        Assert.Null(mods.FindByCode(Mod));
        Assert.Empty(Sources(Mod, "Mod Três", new Titles(mods)));
    }

    [Fact]
    public async Task The_art_of_a_listed_mod_comes_from_the_original()
    {
        var url = ArtSourceConfig.LoadDefault().FullSetUri(Original, "COV").ToString();
        var titles = new Titles(Parse(Row("MALL_026.04", "Batalha", "SLPS_256.75", "Battle Stadium D.O.N.")));
        var catalog = new ArtCatalog(new FakeHttpSource().Respond(url, 200), _cache);

        var found = await ArtByTitle.LookupAsync(catalog, Mod, "Outro nome", titles, default);

        Assert.Equal("capas de Battle Stadium D.O.N. (SLPS_256.75)", found.Origin);
    }

    [Fact]
    public void Bad_lines_are_left_out_and_the_others_stay()
    {
        var list = Parse(Row("MALL_026.04", "Bom", "SLPS_256.75", "Original"), Row("../x", "Ruim", "SLPS_256.75", "Original"),
            Row("MALL_026.05", "", "SLPS_256.75", "Original"), Row("SLPS_256.75", "Igual", "SLPS_256.75", "Original"), "7", "{}",
            """{ "codigo": 5, "nome": "x", "original": "SLPS_256.75", "nomeOriginal": "y" }""");
        Assert.Equal([Mod], list.Entries.Select(e => e.Code));
    }

    [Theory]
    [InlineData("<html>Entre no Wi-Fi</html>")]
    [InlineData("[]")]
    [InlineData("""{ "versao": 2, "jogos": [] }""")]
    [InlineData("""{ "versao": "1", "jogos": [] }""")]
    [InlineData("""{ "versao": 1 }""")]
    public async Task Something_that_is_not_the_list_is_neither_used_nor_kept(string body)
    {
        var list = await ModArtList.LoadAsync(Serving(body), _cache, default);
        Assert.Equal(ModArtList.LoadBuiltIn().Entries, list.Entries);
        Assert.False(File.Exists(CacheFile));
    }

    [Fact]
    public async Task The_download_is_kept_for_a_day_and_then_renewed()
    {
        var first = Json(Row("MALL_000.01", "Um", "SLUS_200.01", "Um"));
        Assert.Single((await ModArtList.LoadAsync(Serving(first), _cache, default)).Entries);

        var second = Serving(Json());
        Assert.Single((await ModArtList.LoadAsync(second, _cache, default)).Entries);
        Assert.Equal(0, second.GetCalls);

        File.SetLastWriteTimeUtc(CacheFile, DateTime.UtcNow.AddDays(-2));
        Assert.Single((await ModArtList.LoadAsync(FakeHttpSource.Offline(), _cache, default)).Entries);   // old is better than none
        Assert.Empty((await ModArtList.LoadAsync(second, _cache, default)).Entries);
    }

    [Fact]
    public async Task No_internet_and_no_download_uses_the_list_of_the_program() =>
        Assert.NotNull((await ModArtList.LoadAsync(FakeHttpSource.Offline(), _cache, default)).FindByCode(Mod));

    private sealed class Stuck : PS2Kit.Core.Net.IHttpSource
    {
        public async Task<PS2Kit.Core.Net.HttpResult> GetAsync(Uri uri, CancellationToken ct) { await Task.Delay(Timeout.Infinite, ct); throw new InvalidOperationException(); }
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_stuck_server_does_not_hold_the_program_and_the_persons_cancel_does_stop_it()
    {
        var list = await ModArtList.LoadAsync(new Stuck(), _cache, default, TimeSpan.FromMilliseconds(50));
        Assert.NotEmpty(list.Entries);
        using var cancel = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModArtList.LoadAsync(new Stuck(), _cache, cancel.Token));
    }

    [Fact]
    public async Task The_titles_of_the_program_bring_the_list_along()
    {
        var http = Serving(Json(Row("MALL_000.01", "Um", "SLUS_200.01", "Um")))
            .Respond(TitleDatabase.DefaultUrl, 200, "ID,ID2,Title\nSLUS-20001,SLUS_200.01,\"Um\"\n");
        var titles = await SharedTitles.LoadAsync(http, _cache, default);
        Assert.DoesNotContain(http.Requested, u => u.ToString() == ProductInfo.ModArtListUrl);   // nobody waits for it before it is needed

        Assert.Single((await titles.ModsAsync(default)).Entries);
        await titles.ModsAsync(default);
        Assert.Single(http.Requested, u => u.ToString() == ProductInfo.ModArtListUrl);

        var offline = await SharedTitles.LoadAsync(FakeHttpSource.Offline(), Path.Combine(_cache, "x"), default);
        Assert.NotNull((await offline.ModsAsync(default)).FindByCode(Mod));
    }

    /// <summary>A file saved as ANSI, or with half a character: the JSON opens, and only reading the text fails.</summary>
    [Fact]
    public void Text_that_cannot_be_read_is_not_the_list()
    {
        Assert.Null(ModArtList.TryParse(Encoding.Latin1.GetBytes(Json(Row("MALL_026.04", "Heróis", "SLPS_256.75", "Original")))));
        Assert.Null(ModArtList.TryParse(Encoding.UTF8.GetBytes(Json(Row("MALL_026.04", "\\uD800", "SLPS_256.75", "Original")))));
    }
}
