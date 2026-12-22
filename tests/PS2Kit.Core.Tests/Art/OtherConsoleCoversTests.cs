using System.Globalization;
using System.Text;
using PS2Kit.Core.Art;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Art;

/// <summary>
/// Covers of games of other consoles (stage 17, part 3): the rules of the names, the download with its links, the list of names, the
/// title key and the order of the names, and the finder of one operation. Fake HTTP and pictures drawn here: never the network, never
/// a picture of the base.
/// </summary>
public sealed class OtherConsoleCoversTests : IDisposable
{
    private const string Snes = OtherConsoleCovers.SuperNintendo;
    private const string N64 = "Nintendo - Nintendo 64";
    private static readonly ArtSourceConfig Config = ArtSourceConfig.LoadDefault();
    private static readonly byte[] Wide = TestImages.Png(512, 357);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-outros-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_root, "cache");

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    internal static string Cover(string console, string file) => OtherConsoleCovers.CoverUri(Config, console, file)!.ToString();

    internal static string Index(string console) => OtherConsoleCovers.IndexUri(Config, console)!.ToString();

    internal static byte[] Tree(bool truncated, params (string Path, string Type, string Mode)[] entries) => Encoding.UTF8.GetBytes(
        "{ \"sha\": \"x\", \"tree\": [ " + string.Join(", ", entries.Select(e =>
            $$"""{ "path": "{{e.Path}}", "mode": "{{e.Mode}}", "type": "{{e.Type}}", "sha": "y" }""")) + $" ], \"truncated\": {(truncated ? "true" : "false")} }}");

    internal static byte[] Names(params string[] names) => Tree(false, names.Select(n => (n + ".png", "blob", "100644")).ToArray());

    private OtherConsoleCovers Covers(FakeHttpSource http) => new(http, Cache, Config);

    // ---- the rules of the names

    [Theory]
    [InlineData("Nintendo - Nintendo 64", true)]
    [InlineData("Nintendo - Super Nintendo Entertainment System", true)]
    [InlineData("Sega - Mega Drive - Genesis", true)]
    [InlineData("Atari - 2600", true)]
    [InlineData("", false)]
    [InlineData(" Nintendo", false)]
    [InlineData("Nintendo ", false)]
    [InlineData(".Nintendo", false)]
    [InlineData("Nintendo.", false)]
    [InlineData("Nin..tendo", false)]
    [InlineData("Nintendo/64", false)]
    [InlineData("Nintendo_64", false)]
    [InlineData("Nintendô", false)]
    [InlineData("a\tb", false)]
    public void A_console_name_follows_the_rule(string console, bool ok) => Assert.Equal(ok, OtherConsoleCovers.IsConsole(console));

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    [InlineData("LPT9.x")]
    [InlineData("Aux")]
    public void A_name_Windows_keeps_for_a_device_is_not_a_console(string console) => Assert.False(OtherConsoleCovers.IsConsole(console));

    [Fact]
    public void Forgetting_takes_only_a_cover_of_this_cache()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ps2kit-forget-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cover = OtherConsoleCovers.CachePathFor(dir, "Nintendo - Nintendo 64", "Jogo (USA)");
            var other = Path.Combine(dir, "art", "SLUS_999.99", "0123456789abcdef.png");
            var list = OtherConsoleCovers.IndexCachePathFor(dir, "Nintendo - Nintendo 64");
            foreach (var file in new[] { cover, other, list })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, [1]);
            }

            OtherConsoleCovers.Forget(cover);
            OtherConsoleCovers.Forget(other);
            OtherConsoleCovers.Forget(list);

            Assert.False(File.Exists(cover));
            Assert.True(File.Exists(other));
            Assert.True(File.Exists(list));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_console_name_has_at_most_80_characters()
    {
        Assert.True(OtherConsoleCovers.IsConsole(new string('a', 80)));
        Assert.False(OtherConsoleCovers.IsConsole(new string('a', 81)));
    }

    [Theory]
    [InlineData("Super Mario 64 (USA)", true)]
    [InlineData("Donkey Kong Country 2 - Diddy's Kong Quest (Europe) (En,Fr) (Rev 1)", true)]
    [InlineData("Pokémon #1 & [b]", true)]
    [InlineData("", false)]
    [InlineData(".oculto", false)]
    [InlineData("Jogo.png", false)]
    [InlineData("Jogo.PNG", false)]
    [InlineData("../Outro", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("a:b", false)]
    [InlineData("a*b", false)]
    [InlineData("a?b", false)]
    [InlineData("a\"b", false)]
    [InlineData("a<b", false)]
    [InlineData("a>b", false)]
    [InlineData("a|b", false)]
    [InlineData("a\nb", false)]
    public void A_file_name_follows_the_rule(string file, bool ok) => Assert.Equal(ok, OtherConsoleCovers.IsFileName(file));

    [Fact]
    public void A_file_name_has_at_most_200_characters()
    {
        Assert.True(OtherConsoleCovers.IsFileName(new string('a', 200)));
        Assert.False(OtherConsoleCovers.IsFileName(new string('a', 201)));
    }

    [Fact]
    public void The_addresses_are_built_with_the_repository_and_escaped_names()
    {
        var uri = OtherConsoleCovers.CoverUri(Config, N64, "Super Mario 64 (USA) #1")!;
        Assert.Equal("raw.githubusercontent.com", uri.Host);
        Assert.Equal("/libretro-thumbnails/Nintendo_-_Nintendo_64/master/Named_Boxarts/Super%20Mario%2064%20%28USA%29%20%231.png",
            uri.AbsolutePath);
        Assert.Equal("https://api.github.com/repos/libretro-thumbnails/Nintendo_-_Nintendo_64/git/trees/master:Named_Boxarts",
            OtherConsoleCovers.IndexUri(Config, N64)!.AbsoluteUri);
        Assert.Null(OtherConsoleCovers.CoverUri(Config, "../x", "Jogo"));
        Assert.Null(OtherConsoleCovers.CoverUri(Config, N64, "../Jogo"));
        Assert.Null(OtherConsoleCovers.CoverUri(Config with { OtherConsoleCoverPattern = null }, N64, "Jogo"));
    }

    [Fact]
    public void The_cache_is_in_a_folder_of_the_console_named_by_the_hash_of_the_name()
    {
        var path = OtherConsoleCovers.CachePathFor(Cache, N64, "Super Mario 64 (USA)");
        Assert.Equal(Path.Combine(Cache, "art", "outros-consoles", "Nintendo_-_Nintendo_64"), Path.GetDirectoryName(path));
        Assert.Matches("^[0-9a-f]{16}\\.png$", Path.GetFileName(path));
        Assert.NotEqual(path, OtherConsoleCovers.CachePathFor(Cache, N64, "Super Mario 64 (Europe)"));
        Assert.Equal(Path.Combine(Cache, "art", "outros-consoles", "Nintendo_-_Nintendo_64.nomes.json"),
            OtherConsoleCovers.IndexCachePathFor(Cache, N64));
    }

    // ---- links

    [Theory]
    [InlineData("ActRaiser (Europe).png", "ActRaiser (Europe)")]
    [InlineData("ActRaiser (Europe).png\n", "ActRaiser (Europe)")]
    [InlineData("ActRaiser (Europe).png\r\n", "ActRaiser (Europe)")]
    [InlineData("ActRaiser (Europe).png\n\n", null)]
    [InlineData("ActRaiser\n(Europe).png", null)]
    [InlineData("ActRaiser (Europe)", null)]
    [InlineData("ActRaiser (Europe).jpg", null)]
    [InlineData("../Outro/ActRaiser.png", null)]
    [InlineData("Outro/ActRaiser.png", null)]
    [InlineData("C:ActRaiser.png", null)]
    [InlineData(".png", null)]
    [InlineData("<html>.png", null)]
    public void A_link_is_one_short_line_with_a_valid_name(string body, string? target) =>
        Assert.Equal(target, OtherConsoleCovers.LinkTarget(Encoding.UTF8.GetBytes(body)));

    [Fact]
    public void A_link_too_long_or_not_utf8_is_not_one()
    {
        Assert.Null(OtherConsoleCovers.LinkTarget(Encoding.UTF8.GetBytes(new string('a', 397) + ".png")));
        Assert.Equal(new string('a', 196), OtherConsoleCovers.LinkTarget(Encoding.UTF8.GetBytes(new string('a', 196) + ".png")));
        Assert.Null(OtherConsoleCovers.LinkTarget([0x41, 0xC3, 0x28, (byte)'.', (byte)'p', (byte)'n', (byte)'g']));
    }

    // ---- one cover

    [Fact]
    public async Task A_png_is_the_cover_and_goes_to_the_cache_once()
    {
        var http = new FakeHttpSource().Respond(Cover(N64, "Super Mario 64 (USA)"), 200, Wide);

        var (outcome, path) = await Covers(http).FetchAsync(N64, "Super Mario 64 (USA)", default);

        Assert.Equal(CoverFetch.Ok, outcome);
        Assert.Equal(OtherConsoleCovers.CachePathFor(Cache, N64, "Super Mario 64 (USA)"), path);
        Assert.Equal(Wide, File.ReadAllBytes(path));
        Assert.Equal(CoverFetch.Ok, (await Covers(http).FetchAsync(N64, "Super Mario 64 (USA)", default)).Outcome);
        Assert.Equal(1, http.GetCalls);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Links_are_followed_twice_at_most(int hops)
    {
        var http = new FakeHttpSource();
        for (var i = 0; i < hops; i++) http.Respond(Cover(Snes, $"Jogo {i}"), 200, $"Jogo {i + 1}.png");
        http.Respond(Cover(Snes, $"Jogo {hops}"), 200, Wide);

        var (outcome, path) = await Covers(http).FetchAsync(Snes, "Jogo 0", default);

        Assert.Equal(CoverFetch.Ok, outcome);
        Assert.Equal(Wide, File.ReadAllBytes(path));
        Assert.Equal(OtherConsoleCovers.CachePathFor(Cache, Snes, "Jogo 0"), path);   // kept under the name asked
        Assert.Equal(hops + 1, http.GetCalls);
    }

    [Fact]
    public async Task A_third_link_is_a_failure()
    {
        var http = new FakeHttpSource();
        for (var i = 0; i < 3; i++) http.Respond(Cover(Snes, $"Jogo {i}"), 200, $"Jogo {i + 1}.png");
        http.Respond(Cover(Snes, "Jogo 3"), 200, Wide);

        var (outcome, path) = await Covers(http).FetchAsync(Snes, "Jogo 0", default);

        Assert.Equal(CoverFetch.Failed, outcome);
        Assert.Equal(3, http.GetCalls);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("../Nintendo_-_Nintendo_64/Named_Boxarts/Jogo.png")]
    [InlineData("Outra/Jogo.png")]
    [InlineData("https://example.com/Jogo.png")]
    [InlineData("<html><body>Wi-Fi do hotel</body></html>")]
    public async Task A_link_out_of_the_folder_or_a_page_is_a_failure(string body)
    {
        var http = new FakeHttpSource().Respond(Cover(Snes, "Jogo"), 200, body);

        Assert.Equal(CoverFetch.Failed, (await Covers(http).FetchAsync(Snes, "Jogo", default)).Outcome);
        Assert.Equal(1, http.GetCalls);
    }

    [Theory]
    [InlineData(404, CoverFetch.NotFound)]
    [InlineData(410, CoverFetch.NotFound)]
    [InlineData(403, CoverFetch.Failed)]
    [InlineData(429, CoverFetch.Failed)]
    [InlineData(500, CoverFetch.Failed)]
    [InlineData(200, CoverFetch.Failed)]   // with no body
    public async Task Not_found_is_only_404_or_410(int status, CoverFetch expected)
    {
        var http = new FakeHttpSource().Respond(Cover(Snes, "Jogo"), status);
        Assert.Equal(expected, (await Covers(http).FetchAsync(Snes, "Jogo", default)).Outcome);
    }

    [Fact]
    public async Task A_link_to_a_name_the_base_does_not_have_is_not_found()
    {
        var http = new FakeHttpSource().Respond(Cover(Snes, "Jogo (Germany)"), 200, "Jogo (Europe).png");
        Assert.Equal(CoverFetch.NotFound, (await Covers(http).FetchAsync(Snes, "Jogo (Germany)", default)).Outcome);
    }

    [Fact]
    public async Task Without_internet_or_with_a_body_too_big_it_could_not_be_checked()
    {
        Assert.Equal(CoverFetch.Failed, (await Covers(FakeHttpSource.Offline()).FetchAsync(Snes, "Jogo", default)).Outcome);
        var huge = new byte[ArtInstaller.MaxArtBytes + 1];
        var http = new FakeHttpSource().Respond(Cover(Snes, "Jogo"), 200, huge);
        Assert.Equal(CoverFetch.Failed, (await Covers(http).FetchAsync(Snes, "Jogo", default)).Outcome);
    }

    [Fact]
    public async Task A_name_that_breaks_the_rule_never_becomes_a_request()
    {
        var http = new FakeHttpSource();
        Assert.Equal(CoverFetch.NotFound, (await Covers(http).FetchAsync(Snes, "../Jogo", default)).Outcome);
        Assert.Equal(CoverFetch.NotFound, (await Covers(http).FetchAsync("Nintendo/x", "Jogo", default)).Outcome);
        Assert.Empty(http.Requested);
    }

    [Fact]
    public async Task A_spoiled_file_in_the_cache_is_downloaded_again_over_it()
    {
        var path = OtherConsoleCovers.CachePathFor(Cache, Snes, "Jogo");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "não é PNG");
        var http = new FakeHttpSource().Respond(Cover(Snes, "Jogo"), 200, Wide);

        Assert.Equal(CoverFetch.Ok, (await Covers(http).FetchAsync(Snes, "Jogo", default)).Outcome);

        Assert.Equal(Wide, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task Cancelling_throws()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        var http = new FakeHttpSource().Respond(Cover(Snes, "Jogo"), 200, Wide);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Covers(http).FetchAsync(Snes, "Jogo", cancel.Token));
        Assert.Equal(0, http.GetCalls);
    }

    // ---- the list of names

    [Fact]
    public void The_index_keeps_the_png_blobs_without_the_extension()
    {
        var names = OtherConsoleCovers.ParseIndex(Tree(true,
            ("ActRaiser (Europe).png", "blob", "100644"),
            ("ActRaiser (Germany).png", "blob", "120000"),
            ("Pasta", "tree", "040000"),
            ("LEIA.txt", "blob", "100644"),
            ("Ruim.PNG", "blob", "100644"),
            (".oculto.png", "blob", "100644")));
        Assert.Equal(["ActRaiser (Europe)", "ActRaiser (Germany)"], names);
        Assert.Null(OtherConsoleCovers.ParseIndex("{ \"message\": \"API rate limit exceeded\" }"u8.ToArray()));
        Assert.Null(OtherConsoleCovers.ParseIndex("<html>"u8.ToArray()));
    }

    [Fact]
    public async Task The_list_is_kept_and_asked_again_after_30_days()
    {
        var http = new FakeHttpSource().Respond(Index(Snes), 200, Names("Um (USA)", "Dois (Japan)"));

        Assert.Equal(["Um (USA)", "Dois (Japan)"], await Covers(http).NamesAsync(Snes, default));
        Assert.Equal(["Um (USA)", "Dois (Japan)"], await Covers(http).NamesAsync(Snes, default));
        Assert.Equal(1, http.GetCalls);

        File.SetLastWriteTimeUtc(OtherConsoleCovers.IndexCachePathFor(Cache, Snes), DateTime.UtcNow.AddDays(-31));
        http.Respond(Index(Snes), 200, Names("Tres (USA)"));
        Assert.Equal(["Tres (USA)"], await Covers(http).NamesAsync(Snes, default));
        Assert.Equal(2, http.GetCalls);
    }

    [Fact]
    public async Task A_renewal_that_fails_keeps_the_old_list()
    {
        await Covers(new FakeHttpSource().Respond(Index(Snes), 200, Names("Um (USA)"))).NamesAsync(Snes, default);
        File.SetLastWriteTimeUtc(OtherConsoleCovers.IndexCachePathFor(Cache, Snes), DateTime.UtcNow.AddDays(-31));

        Assert.Equal(["Um (USA)"], await Covers(FakeHttpSource.Offline()).NamesAsync(Snes, default));
        Assert.Equal(["Um (USA)"], await Covers(new FakeHttpSource().Respond(Index(Snes), 429, "{}")).NamesAsync(Snes, default));
    }

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(500)]
    public async Task Too_many_requests_is_never_kept_as_an_empty_list(int status)
    {
        var http = new FakeHttpSource().Respond(Index(Snes), status, "{ \"message\": \"API rate limit exceeded\" }");

        Assert.Null(await Covers(http).NamesAsync(Snes, default));
        Assert.False(File.Exists(OtherConsoleCovers.IndexCachePathFor(Cache, Snes)));
        Assert.Null(await Covers(http).NamesAsync(Snes, default));
        Assert.Equal(2, http.GetCalls);
    }

    [Fact]
    public async Task A_console_the_base_does_not_have_has_no_names()
    {
        Assert.Empty((await Covers(new FakeHttpSource()).NamesAsync("Console Inventado", default))!);
        Assert.Null(await Covers(FakeHttpSource.Offline()).NamesAsync(Snes, default));
    }

    // ---- the title key and the order of the names

    [Theory]
    [InlineData("Super Mario World (USA)", "supermarioworld")]
    [InlineData("Super Mario World [!]", "supermarioworld")]
    [InlineData("super_mario_world", "supermarioworld")]
    [InlineData("SUPER MARIO WORLD", "supermarioworld")]
    [InlineData("Legend of Zelda, The - A Link to the Past (USA)", "thelegendofzeldaalinktothepast")]
    [InlineData("The Legend of Zelda: A Link to the Past", "thelegendofzeldaalinktothepast")]
    [InlineData("Lost Vikings, The (USA)", "thelostvikings")]
    [InlineData("Donkey Kong Country 2 - Diddy's Kong Quest (Europe) (En,Fr) (Rev 1)", "donkeykongcountry2diddyskongquest")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void The_title_key_keeps_only_letters_and_digits_of_the_title(string? title, string key) =>
        Assert.Equal(key, OtherConsoleNames.Key(title));

    [Fact]
    public void The_name_as_the_base_writes_it()
    {
        Assert.Equal("Tom _ Jerry_ The Movie _ _ _ _ _ _ _ _", OtherConsoleNames.AsBaseName("Tom & Jerry: The Movie * / ` < > ? \\ |"));
        Assert.Equal("A_B_", OtherConsoleNames.AsBaseName("A\"B\""));
    }

    [Fact]
    public void The_best_name_is_the_game_as_sold_of_the_region_of_the_rom_then_usa_world_europe_japan()
    {
        string[] names =
        [
            "Jogo (Japan)", "Jogo (Europe)", "Jogo (World)", "Jogo (USA) (Beta)", "Jogo (USA) (Proto 2)", "Jogo (Brazil)",
            "Jogo (USA) (Rev 1)", "Jogo (USA)", "Outro (USA)",
        ];
        Assert.Equal("Jogo (USA)", OtherConsoleNames.Best(names, "jogo", null));
        Assert.Equal("Jogo (Brazil)", OtherConsoleNames.Best(names, "jogo", "Brazil"));
        Assert.Equal("Jogo (World)", OtherConsoleNames.Best(names.Where(n => !n.StartsWith("Jogo (USA)")), "jogo", null));
        Assert.Equal("Jogo (Europe)", OtherConsoleNames.Best(["Jogo (Japan)", "Jogo (Europe)", "Jogo (Brazil)"], "jogo", "Germany"));
        Assert.Equal("Jogo (Japan)", OtherConsoleNames.Best(["Jogo (Brazil)", "Jogo (Japan)"], "jogo", null));
        Assert.Equal("Jogo (USA) (Beta)", OtherConsoleNames.Best(["Jogo (USA) (Beta)", "Jogo (Japan) (Demo)"], "jogo", null));
        Assert.Equal("Jogo (USA, Europe)", OtherConsoleNames.Best(["Jogo (Europe)", "Jogo (USA, Europe)"], "jogo", null));
        Assert.Equal("Jogo (Japan) (Unl)", OtherConsoleNames.Best(["Jogo (Japan) (Unl)", "Jogo (Japan) (Pirate)"], "jogo", null));   // the shorter name
        Assert.Null(OtherConsoleNames.Best(names, "jog", null));   // only an equal key
        Assert.Null(OtherConsoleNames.Best(names, "", null));
    }

    [Fact]
    public void The_region_is_the_first_group_of_the_name()
    {
        Assert.Equal("USA", OtherConsoleNames.Region("Jogo (USA) (Rev 1)"));
        Assert.Null(OtherConsoleNames.Region("Super_Mario_World_USA"));
        Assert.Null(OtherConsoleNames.Region(null));
    }

    // ---- the finder of one operation

    [Fact]
    public async Task The_name_of_the_rom_is_asked_first_and_then_the_list_is_not()
    {
        var http = new FakeHttpSource().Respond(Cover(Snes, "Tom _ Jerry (USA)"), 200, Wide);
        var finder = new OtherConsoleCoverFinder(Covers(http), Snes);

        var found = await finder.FindAsync("Tom & Jerry (USA).sfc", "Tom e Jerry", "TOM AND JERRY", default);

        Assert.Equal(CoverFetch.Ok, found.Outcome);
        Assert.Equal("Tom _ Jerry (USA)", found.File);
        Assert.DoesNotContain(http.Requested, u => u.Host == "api.github.com");
    }

    [Fact]
    public async Task The_list_is_asked_once_in_an_operation_and_only_when_the_name_missed()
    {
        var http = new FakeHttpSource()
            .Respond(Index(Snes), 200, Names("Super Mario World (USA)", "Super Mario World (Japan)", "F-Zero (USA)"))
            .Respond(Cover(Snes, "Super Mario World (USA)"), 200, Wide)
            .Respond(Cover(Snes, "F-Zero (USA)"), 200, Wide);
        var finder = new OtherConsoleCoverFinder(Covers(http), Snes);

        var mario = await finder.FindAsync("Super_Mario_World_USA.sfc", "Super Mario World", "SUPER MARIOWORLD", default);
        var zero = await finder.FindAsync("fzero.sfc", "F-Zero", null, default);
        var none = await finder.FindAsync("nada.sfc", "Nada", null, default);

        Assert.Equal(("Super Mario World (USA)", "F-Zero (USA)"), (mario.File, zero.File));
        Assert.Equal(CoverFetch.NotFound, none.Outcome);
        Assert.Equal(1, http.Requested.Count(u => u.Host == "api.github.com"));
    }

    [Fact]
    public async Task The_keys_are_tried_in_order_name_of_the_rom_name_given_title_inside()
    {
        var http = new FakeHttpSource().Respond(Index(Snes), 200, Names("Pelo Titulo (USA)", "Pelo Nome (USA)"))
            .Respond(Cover(Snes, "Pelo Titulo (USA)"), 200, Wide).Respond(Cover(Snes, "Pelo Nome (USA)"), 200, Wide);
        var finder = new OtherConsoleCoverFinder(Covers(http), Snes);

        Assert.Equal("Pelo Nome (USA)", (await finder.FindAsync("x.sfc", "Pelo Nome", "PELO TITULO", default)).File);
        Assert.Equal("Pelo Titulo (USA)", (await finder.FindAsync("x.sfc", "Outro", "PELO TITULO", default)).File);
    }

    [Fact]
    public async Task The_region_of_the_rom_chooses_among_equal_names()
    {
        var http = new FakeHttpSource().Respond(Index(Snes), 200, Names("Jogo (USA)", "Jogo (Europe)"))
            .Respond(Cover(Snes, "Jogo (USA)"), 200, Wide).Respond(Cover(Snes, "Jogo (Europe)"), 200, Wide);
        var finder = new OtherConsoleCoverFinder(Covers(http), Snes);

        Assert.Equal("Jogo (Europe)", (await finder.FindAsync("Jogo (Europe) [!].smc", null, null, default)).File);
    }

    [Fact]
    public async Task Without_a_list_and_without_internet_it_could_not_be_checked()
    {
        var finder = new OtherConsoleCoverFinder(Covers(new FakeHttpSource().Respond(Index(Snes), 429, "{}")), Snes);
        Assert.Equal(CoverFetch.Failed, (await finder.FindAsync("Jogo.sfc", "Jogo", null, default)).Outcome);

        var offline = new OtherConsoleCoverFinder(Covers(FakeHttpSource.Offline()), Snes);
        Assert.Equal(CoverFetch.Failed, (await offline.FindAsync("Jogo.sfc", "Jogo", null, default)).Outcome);
    }

    // ---- the picture is always redrawn

    [Fact]
    public async Task A_cover_of_another_console_is_redrawn_even_when_opl_would_show_it()
    {
        var shows = TestImages.Png(140, 200);   // OPL shows this one as it is; still redrawn
        var http = new FakeHttpSource().Respond(Cover(N64, "Jogo (USA)"), 200, shows);
        var converter = new FakeArtConverter();
        var option = OtherConsoleCovers.Option(Config, Cache, new OtherConsoleCover(N64, "Jogo (USA)"))!;
        var stick = Path.Combine(_root, "stick");
        Directory.CreateDirectory(stick);

        var result = await new ArtInstaller(http, Cache, converter).InstallAsync(new GameCode("SLUS_999.99"), stick,
            new Dictionary<ArtType, ArtOption> { [ArtType.COV] = option }, default);

        Assert.Equal([ArtType.COV], result.Installed);
        Assert.Equal((option.CachePath, ArtType.COV), Assert.Single(converter.Calls));
        Assert.Equal(FakeArtConverter.Output, File.ReadAllBytes(Path.Combine(stick, "ART", "SLUS_999.99_COV.png")));
    }

    [Fact]
    public async Task A_cover_of_another_console_the_base_does_not_have_is_not_found_and_a_failure_is_failed()
    {
        var option = OtherConsoleCovers.Option(Config, Cache, new OtherConsoleCover(N64, "Jogo (USA)"))!;
        var stick = Path.Combine(_root, "stick");
        Directory.CreateDirectory(stick);
        var chosen = new Dictionary<ArtType, ArtOption> { [ArtType.COV] = option };

        var missing = await new ArtInstaller(new FakeHttpSource(), Cache).InstallAsync(new GameCode("SLUS_999.99"), stick, chosen, default);
        var failed = await new ArtInstaller(FakeHttpSource.Offline(), Cache).InstallAsync(new GameCode("SLUS_999.99"), stick, chosen, default);

        Assert.Equal([ArtType.COV], missing.NotFound);
        Assert.Equal([ArtType.COV], failed.Failed);
    }

    [Fact]
    public async Task A_local_picture_is_redrawn_only_when_asked()
    {
        var stick = Path.Combine(_root, "stick");
        Directory.CreateDirectory(stick);
        var image = Path.Combine(_root, "capa.png");
        File.WriteAllBytes(image, TestImages.Png(140, 200));
        var converter = new FakeArtConverter();
        var installer = new ArtInstaller(new FakeHttpSource(), Cache, converter);

        await installer.InstallLocalAsync("SN_JOGO.ELF", stick, ArtType.COV, image);
        Assert.Empty(converter.Calls);
        await installer.InstallLocalAsync("SN_JOGO.ELF", stick, ArtType.COV, image, redraw: true);
        Assert.Single(converter.Calls);
    }

    [Fact]
    public void The_text_of_the_origin_is_said_in_english_too()
    {
        var en = CultureInfo.GetCultureInfo("en");
        Assert.Equal("cover of the Nintendo - Nintendo 64 game (Super Mario 64 (USA)), from the libretro-thumbnails base",
            TextFormat.With(Texts.ResourceManager.GetString("ArtByTitle_OtherConsoleText", en)!, N64, "Super Mario 64 (USA)"));
    }
}
