using PS2Kit.Core.Art;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Art;

/// <summary>
/// The art of a translation or hack whose disc code the art source does not know, found through the title list
/// (<see cref="ArtByTitle"/>). Fake HTTP only: never touches the network.
/// </summary>
public sealed class ArtByTitleTests : IDisposable
{
    private const string Base = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2/";
    private static readonly GameCode Hack = new("MALL_026.04");
    private static readonly GameCode Original = new("SLPS_256.75");
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "ps2kit-artbytitle-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_cache, true); } catch (IOException) { } }

    private static string Url(GameCode code, string type) => $"{Base}{code.Value}/{code.Value}_{type}.png";

    private ArtCatalog Catalog(FakeHttpSource http) => new(http, _cache, ArtSourceConfig.LoadDefault());

    internal sealed class FakeTitles(params (string Code, string Title)[] rows) : ITitleSearch
    {
        public string? Find(GameCode code) => rows.FirstOrDefault(r => r.Code == code.Value).Title;

        public IReadOnlyList<GameCode> CodesWithTitle(string title)
        {
            var key = TitleKey.Normalize(title);
            return key.Length == 0 ? [] : rows.Where(r => TitleKey.Normalize(r.Title) == key).Select(r => new GameCode(r.Code)).ToList();
        }
    }

    [Theory]
    [InlineData("Battle Stadium D.O.N (BR)", "Battle Stadium D.O.N.")]
    [InlineData("Ação Total [PT-BR]", "Acao Total")]
    [InlineData("Spider-Man - Tradução PT-BR", "Spider Man")]
    [InlineData("Kingdom Hearts (Dublado)", "KINGDOM HEARTS")]
    [InlineData("Shadow of the Colossus (USA) (DUB)", "Shadow of the Colossus")]
    public void Normalize_ignores_case_accents_punctuation_and_translation_marks(string a, string b) =>
        Assert.Equal(TitleKey.Normalize(b), TitleKey.Normalize(a));

    [Theory]
    [InlineData("Final Fantasy X", "Final Fantasy X-2")]
    [InlineData("Tekken 4", "Tekken 5")]
    [InlineData("Ratchet & Clank", "Ratchet & Clank 2")]
    public void Normalize_keeps_different_games_apart(string a, string b) =>
        Assert.NotEqual(TitleKey.Normalize(b), TitleKey.Normalize(a));

    [Theory]
    [InlineData("")]
    [InlineData("(BR)")]
    [InlineData("  [PT-BR] tradução ")]
    public void Normalize_of_nothing_but_marks_is_empty(string title) => Assert.Equal("", TitleKey.Normalize(title));

    [Fact]
    public async Task Translation_with_a_changed_code_gets_the_art_of_the_original()
    {
        var http = new FakeHttpSource().Respond(Url(Original, "COV"), 200).Respond(Url(Original, "ICO"), 200);
        var titles = new FakeTitles(("SLPS_256.75", "Battle Stadium D.O.N."), ("SLUS_203.12", "Final Fantasy X"));

        var found = await ArtByTitle.LookupAsync(Catalog(http), Hack, "Battle Stadium D.O.N (BR)", titles, default);

        Assert.Equal(Original, found.BorrowedFrom);
        Assert.Equal("Battle Stadium D.O.N.", found.BorrowedTitle);
        Assert.Equal(Url(Original, "COV"), found.Lookup.Options[ArtType.COV][0].Source.ToString());
        Assert.Equal("capas de Battle Stadium D.O.N. (SLPS_256.75)", found.Origin);
    }

    [Fact]
    public async Task A_code_that_has_any_art_never_borrows()
    {
        var http = new FakeHttpSource().Respond(Url(Hack, "ICO"), 200).Respond(Url(Original, "COV"), 200);
        var titles = new FakeTitles(("SLPS_256.75", "Battle Stadium D.O.N."));

        var found = await ArtByTitle.LookupAsync(Catalog(http), Hack, "Battle Stadium D.O.N (BR)", titles, default);

        Assert.Null(found.BorrowedFrom);
        Assert.Null(found.Origin);
        Assert.Equal([ArtType.ICO], found.Lookup.Options.Keys);
        Assert.DoesNotContain(http.Requested, u => u.ToString().Contains("SLPS_256.75"));
    }

    [Fact]
    public async Task A_title_without_a_match_borrows_nothing()
    {
        var http = new FakeHttpSource().Respond(Url(Original, "COV"), 200);
        var titles = new FakeTitles(("SLPS_256.75", "Battle Stadium D.O.N. 2"));

        var found = await ArtByTitle.LookupAsync(Catalog(http), Hack, "Battle Stadium D.O.N (BR)", titles, default);

        Assert.Null(found.BorrowedFrom);
        Assert.Empty(found.Lookup.Options);
    }

    [Fact]
    public async Task Same_title_in_several_regions_prefers_usa_then_europe_then_japan_among_those_with_art()
    {
        var titles = new FakeTitles(("SLPS_250.01", "Jogo Teste"), ("SLES_500.01", "Jogo Teste"), ("SLUS_200.01", "Jogo Teste"));
        // The American one has no art: the European one is next.
        var http = new FakeHttpSource().Respond(Url(new GameCode("SLES_500.01"), "COV"), 200)
            .Respond(Url(new GameCode("SLPS_250.01"), "COV"), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Hack, "Jogo Teste (BR)", titles, default);

        Assert.Equal(new GameCode("SLES_500.01"), found.BorrowedFrom);
        Assert.Equal([new GameCode("SLUS_200.01"), new GameCode("SLES_500.01"), new GameCode("SLPS_250.01")],
            ArtByTitle.Candidates(Hack, "Jogo Teste", titles));
    }

    [Fact]
    public async Task Same_title_where_no_candidate_has_art_borrows_nothing()
    {
        var titles = new FakeTitles(("SLES_500.01", "Jogo Teste"), ("SLUS_200.01", "Jogo Teste"));

        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Hack, "Jogo Teste", titles, default);

        Assert.Null(found.BorrowedFrom);
        Assert.Empty(found.Lookup.Options);
    }

    [Fact]
    public async Task No_internet_for_the_own_code_never_borrows()
    {
        var titles = new FakeTitles(("SLPS_256.75", "Battle Stadium D.O.N."));

        var found = await ArtByTitle.LookupAsync(Catalog(FakeHttpSource.Offline()), Hack, "Battle Stadium D.O.N", titles, default);

        Assert.Null(found.BorrowedFrom);
        Assert.NotEmpty(found.Lookup.Unreachable);
    }

    [Fact]
    public void Candidates_leave_out_the_own_code_and_empty_or_code_titles()
    {
        var titles = new FakeTitles(("MALL_026.04", "Jogo Teste"), ("SLUS_200.01", "Jogo Teste"));

        Assert.Equal([new GameCode("SLUS_200.01")], ArtByTitle.Candidates(Hack, "Jogo Teste", titles));
        Assert.Empty(ArtByTitle.Candidates(Hack, null, titles));
        Assert.Empty(ArtByTitle.Candidates(Hack, "(BR)", titles));
        Assert.Empty(ArtByTitle.Candidates(Hack, "MALL_026.04", titles));
    }

    [Fact]
    public async Task Title_database_finds_codes_by_title()
    {
        const string csv = "ID,ID2,Title\nSLPS-25675,SLPS_256.75,\"Battle Stadium D.O.N.\"\nSLUS-20312,SLUS_203.12,\"Final Fantasy X\"\n";
        var db = await TitleDatabase.LoadAsync(new FakeHttpSource(csv), Path.Combine(_cache, "t"), default);

        Assert.Equal([Original], db.CodesWithTitle("Battle Stadium D.O.N (BR)"));
        Assert.Empty(db.CodesWithTitle("Battle Stadium"));
        Assert.Empty(db.CodesWithTitle(""));
    }
}
