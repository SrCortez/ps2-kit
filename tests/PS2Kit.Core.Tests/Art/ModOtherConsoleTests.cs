using PS2Kit.Core.Art;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;
using static PS2Kit.Core.Tests.Art.ModOwnArtTests;

namespace PS2Kit.Core.Tests.Art;

/// <summary>
/// A mod of PS2 that is a game of another console: our list points at the cover of that game in the base of other consoles
/// (<c>capaDeOutroConsole</c>). Fake HTTP only.
/// </summary>
public sealed class ModOtherConsoleTests : IDisposable
{
    private const string ArtBase = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2/";
    private const string N64 = "Nintendo - Nintendo 64";
    private static readonly GameCode Mod = new("SLUS_999.99");
    private static readonly GameCode Original = new("SLPS_256.75");
    private static readonly byte[] Cover = TestImages.Png(140, 200);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-modother-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_root, "cache");

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private static string Other(string console, string file) =>
        $$"""{ "console": "{{console}}", "arquivo": "{{file}}" }""";

    /// <summary>A line of the list with <c>capaDeOutroConsole</c> (and, optionally, art of its own and an original).</summary>
    private static string LineWith(string code, string name, string? other, string? arts = null, string? original = null, string? originalName = null)
    {
        var row = Row(code, name, arts, original, originalName);
        return other is null ? row : row[..row.LastIndexOf('}')].TrimEnd() + $", \"capaDeOutroConsole\": {other} }}";
    }

    private static string Url(GameCode code, ArtType type) => $"{ArtBase}{code.Value}/{code.Value}_{type}.png";

    private sealed class Titles(ModArtList mods) : ITitleSearch
    {
        public Task<ModArtList> ModsAsync(CancellationToken ct) => Task.FromResult(mods);
        public string? Find(GameCode code) => null;
        public IReadOnlyList<GameCode> CodesWithTitle(string title) => [];
    }

    private ArtCatalog Catalog(FakeHttpSource http) => new(http, Cache, ArtSourceConfig.LoadDefault());

    // ---- reading the list

    [Fact]
    public void A_line_with_only_the_cover_of_another_console_is_read_as_written()
    {
        var entry = Assert.Single(Parse(LineWith("SLUS_999.99", "Mario 64 no PS2", Other(N64, "Super Mario 64 (USA)"))).Entries);
        Assert.Equal(new OtherConsoleCover(N64, "Super Mario 64 (USA)"), entry.OtherConsole);
        Assert.Null(entry.Art);
        Assert.Null(entry.Original);
        Assert.True(entry.HasListedArt);
    }

    public static TheoryData<string> BadOthers => new()
    {
        Other("Nintendo/64", "Jogo"),
        Other(" Nintendo - Nintendo 64", "Jogo"),           // read as written: no trimming
        Other(N64, "../Jogo"),
        Other(N64, "Jogo.png"),
        Other(N64, ".Jogo"),
        Other(N64, ""),
        Other(N64, new string('a', 201)),
        $$"""{ "console": "{{N64}}" }""",
        $$"""{ "arquivo": "Jogo" }""",
        $$"""{ "console": 64, "arquivo": "Jogo" }""",
        "\"Super Mario 64\"",
        $$"""{ "console": "{{N64}}", "arquivo": "Jo\u0007go" }""",
    };

    [Theory, MemberData(nameof(BadOthers))]
    public void A_bad_cover_of_another_console_takes_only_that_away(string other)
    {
        var list = Parse(LineWith("SLUS_999.99", "So capa", other), LineWith("SLUS_999.98", "Com original", other, null, "SLPS_256.75", "Original"));

        var entry = Assert.Single(list.Entries);
        Assert.Equal("Com original", entry.Name);
        Assert.Null(entry.OtherConsole);
    }

    [Fact]
    public void With_lines_of_the_same_name_art_comes_first_then_the_other_console_then_the_rest()
    {
        var all = Parse(Row("SLUS_999.99", "Foo", null, "SLPS_256.75", "Foo"),
            LineWith("SLUS_999.99", "Foo", Other(N64, "Foo (USA)")),
            Row("SLUS_999.99", "Foo", Arts("foo", FileRow("COV", Cover))));
        Assert.Equal("foo", all.FindByName(Mod, "Foo")!.Art?.Folder);

        var two = Parse(Row("SLUS_999.99", "Foo", null, "SLPS_256.75", "Foo"), LineWith("SLUS_999.99", "Foo", Other(N64, "Foo (USA)")));
        Assert.Equal("Foo (USA)", two.FindByName(Mod, "Foo")!.OtherConsole?.File);
    }

    [Fact]
    public void Two_lines_of_a_code_with_different_covers_need_the_name()
    {
        var list = Parse(LineWith("SLUS_999.99", "Um", Other(N64, "Um (USA)")), LineWith("SLUS_999.99", "Dois", Other(N64, "Dois (USA)")));
        Assert.Null(list.FindByCode(Mod));
        var same = Parse(LineWith("SLUS_999.99", "Um", Other(N64, "Um (USA)")), LineWith("SLUS_999.99", "Um v2", Other(N64, "Um (USA)")));
        Assert.Equal("Um", same.FindByCode(Mod)!.Name);
    }

    // ---- the search

    [Fact]
    public async Task The_line_gives_the_cover_of_the_other_console_as_cov_and_says_where_it_came_from()
    {
        var titles = new Titles(Parse(LineWith("SLUS_999.99", "Mario 64 no PS2", Other(N64, "Super Mario 64 (USA)"))));

        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mario 64 no PS2", titles, default);

        var option = Assert.Single(found.Lookup.Options[ArtType.COV]);
        Assert.Equal(OtherConsoleCoversTests.Cover(N64, "Super Mario 64 (USA)"), option.Source.ToString());
        Assert.Equal(new OtherConsoleCover(N64, "Super Mario 64 (USA)"), option.OtherConsole);
        Assert.Null(option.Sha256);
        Assert.Equal([ArtType.COV], found.Lookup.Options.Keys);
        Assert.Equal("Mario 64 no PS2", found.MadeFor!.Name);
        Assert.Equal("capa do jogo de Nintendo - Nintendo 64 (Super Mario 64 (USA)), da base libretro-thumbnails", found.Origin);
    }

    [Fact]
    public async Task The_original_fills_the_other_types_and_is_cited()
    {
        var titles = new Titles(Parse(LineWith("SLUS_999.99", "Mod", Other(N64, "Jogo (USA)"), null, "SLPS_256.75", "Battle Stadium D.O.N.")));
        var http = new FakeHttpSource().Respond(Url(Original, ArtType.COV), 200).Respond(Url(Original, ArtType.ICO), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Mod", titles, default);

        Assert.NotNull(found.Lookup.Options[ArtType.COV][0].OtherConsole);
        Assert.Equal(Url(Original, ArtType.ICO), found.Lookup.Options[ArtType.ICO][0].Source.ToString());
        Assert.Equal(Original, found.BorrowedFrom);
        Assert.Equal("capa do jogo de Nintendo - Nintendo 64 (Jogo (USA)), da base libretro-thumbnails, "
                     + "e as que faltavam de Battle Stadium D.O.N. (SLPS_256.75)", found.Origin);
    }

    [Fact]
    public async Task The_text_never_names_a_cover_of_the_other_console_that_did_not_go_in()
    {
        var titles = new Titles(Parse(LineWith("SLUS_999.99", "Mod", Other(N64, "Jogo (USA)"), null, "SLPS_256.75", "Battle Stadium D.O.N.")));
        var http = new FakeHttpSource().Respond(Url(Original, ArtType.ICO), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Mod", titles, default);

        Assert.Equal("capas de Battle Stadium D.O.N. (SLPS_256.75)", found.OriginOf([ArtType.ICO]));
        Assert.Equal(found.Origin, found.OriginOf([ArtType.COV, ArtType.ICO]));
        Assert.Contains("libretro-thumbnails", found.Origin);
    }

    [Fact]
    public async Task Art_made_for_the_mod_with_a_cover_wins_over_the_other_console()
    {
        var titles = new Titles(Parse(LineWith("SLUS_999.99", "Mod", Other(N64, "Jogo (USA)"), Arts("mod", FileRow("COV", Cover)))));

        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mod", titles, default);

        Assert.NotNull(found.Lookup.Options[ArtType.COV][0].Sha256);
        Assert.Null(found.OtherConsole);
        Assert.Equal("capas feitas para Mod, por Fulano", found.Origin);
    }

    [Fact]
    public async Task Art_made_for_the_mod_without_a_cover_takes_the_cover_of_the_other_console()
    {
        var icon = TestImages.Png(128, 128, 8, PngColor.Rgba);
        var titles = new Titles(Parse(LineWith("SLUS_999.99", "Mod", Other(N64, "Jogo (USA)"), Arts("mod", FileRow("ICO", icon)))));

        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mod", titles, default);

        Assert.NotNull(found.Lookup.Options[ArtType.COV][0].OtherConsole);
        Assert.NotNull(found.Lookup.Options[ArtType.ICO][0].Sha256);
        Assert.Equal("capas feitas para Mod, por Fulano, e capa do jogo de Nintendo - Nintendo 64 (Jogo (USA)), da base libretro-thumbnails",
            found.Origin);
    }

    [Fact]
    public async Task The_line_found_by_the_code_alone_gives_the_cover_too()
    {
        var titles = new Titles(Parse(LineWith("SLUS_999.99", "Nome do mod", Other(N64, "Jogo (USA)"))));

        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Outro nome qualquer", titles, default);

        Assert.NotNull(Assert.Single(found.Lookup.Options[ArtType.COV]).OtherConsole);
    }

    [Fact]
    public async Task A_code_with_art_in_the_base_never_uses_the_line()
    {
        var titles = new Titles(Parse(LineWith("SLUS_999.99", "Mod", Other(N64, "Jogo (USA)"))));
        var http = new FakeHttpSource().Respond(Url(Mod, ArtType.LAB), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Mod", titles, default);

        Assert.Equal([ArtType.LAB], found.Lookup.Options.Keys);
        Assert.Null(found.Origin);
    }

    [Fact]
    public async Task Download_covers_that_are_missing_puts_the_cover_redrawn_and_says_where_it_came_from()
    {
        var titles = new Titles(Parse(LineWith("SLUS_999.99", "Mario 64 no PS2", Other(N64, "Super Mario 64 (USA)"))));
        var wide = TestImages.Png(512, 357);
        var http = new FakeHttpSource().Respond(OtherConsoleCoversTests.Cover(N64, "Super Mario 64 (USA)"), 200, wide);
        var converter = new FakeArtConverter();
        var filler = new PS2Kit.Core.Client.StickArtFiller(Catalog(http), new ArtCatalog(http, Path.Combine(Cache, "ps1")),
            new ArtInstaller(http, Cache, converter), _ => Task.FromResult<ITitleSearch?>(titles));
        var game = new PS2Kit.Core.Drive.InstalledGame(Mod, "Mario 64 no PS2", PS2Kit.Core.Drive.GameStorage.IsoDvd, "x", 1, []);
        var stick = Path.Combine(_root, "stick");
        Directory.CreateDirectory(stick);

        var report = await filler.FillAsync(stick, [game], null, default);

        Assert.Equal(1, report.CoversPut);
        Assert.Equal([("Mario 64 no PS2", "capa do jogo de Nintendo - Nintendo 64 (Super Mario 64 (USA)), da base libretro-thumbnails")],
            report.MadeFor);
        Assert.Single(converter.Calls);
        Assert.Equal(FakeArtConverter.Output, File.ReadAllBytes(Path.Combine(stick, "ART", "SLUS_999.99_COV.png")));
    }
}
