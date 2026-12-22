using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Art;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Art;

/// <summary>
/// Art made for a mod and kept in our repository (<c>listas/artes-de-mods/</c>), named by the list (<see cref="ModArtList"/>).
/// Fake HTTP only: never touches the network.
/// </summary>
public sealed class ModOwnArtTests : IDisposable
{
    private const string ArtBase = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2/";
    private const string OwnBase = "https://raw.githubusercontent.com/SrCortez/ps2-kit/main/listas/artes-de-mods/";
    private static readonly GameCode Mod = new("SLUS_999.99");
    private static readonly GameCode Original = new("SLPS_256.75");
    private static readonly byte[] Cover = TestImages.Png(140, 200);
    private static readonly byte[] Icon = TestImages.Png(128, 128, 8, PngColor.Rgba);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-ownart-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_root, "cache");
    private string Stick => Path.Combine(_root, "stick");
    private string StickArt => Path.Combine(Stick, "ART");

    public ModOwnArtTests() => Directory.CreateDirectory(Stick);

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    internal static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    internal static string FileRow(string type, byte[] bytes) => FileRow(type, Sha(bytes), bytes.Length);

    internal static string FileRow(string type, string sha, long bytes) =>
        $$"""{ "tipo": "{{type}}", "sha256": "{{sha}}", "bytes": {{bytes}} }""";

    internal static string Arts(string folder, params string[] files) => ArtsBy(folder, "Fulano", "CC BY 4.0", files);

    internal static string ArtsBy(string folder, string author, string license, params string[] files) =>
        $$"""{ "pasta": "{{folder}}", "autor": "{{author}}", "licenca": "{{license}}", "arquivos": [ {{string.Join(", ", files)}} ] }""";

    internal static string Row(string code, string name, string? arts, string? original = null, string? originalName = null)
    {
        var parts = new List<string> { $"\"codigo\": \"{code}\"", $"\"nome\": \"{name}\"" };
        if (original is not null) parts.Add($"\"original\": \"{original}\"");
        if (originalName is not null) parts.Add($"\"nomeOriginal\": \"{originalName}\"");
        if (arts is not null) parts.Add($"\"artes\": {arts}");
        return "{ " + string.Join(", ", parts) + " }";
    }

    internal static ModArtList Parse(params string[] rows) =>
        ModArtList.TryParse(Encoding.UTF8.GetBytes($$"""{ "versao": 1, "jogos": [ {{string.Join(", ", rows)}} ] }"""))!;

    private static string Own(string folder, ArtType type) => $"{OwnBase}{folder}/{type}.png";

    private static string Url(GameCode code, ArtType type) => $"{ArtBase}{code.Value}/{code.Value}_{type}.png";

    private sealed class Titles(ModArtList mods, params (string Code, string Title)[] rows) : ITitleSearch
    {
        private readonly ArtByTitleTests.FakeTitles _titles = new(rows);
        public Task<ModArtList> ModsAsync(CancellationToken ct) => Task.FromResult(mods);
        public string? Find(GameCode code) => _titles.Find(code);
        public IReadOnlyList<GameCode> CodesWithTitle(string title) => _titles.CodesWithTitle(title);
    }

    private ArtCatalog Catalog(FakeHttpSource http) => new(http, Cache, ArtSourceConfig.LoadDefault());

    // ---- reading the list ----

    [Fact]
    public void A_line_with_only_art_of_its_own_is_read()
    {
        var list = Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario-no-ps2", FileRow("COV", Cover), FileRow("ICO", Icon))));

        var entry = Assert.Single(list.Entries);
        Assert.Null(entry.Original);
        Assert.Null(entry.OriginalName);
        var art = entry.Art!;
        Assert.Equal("mario-no-ps2", art.Folder);
        Assert.Equal("Fulano", art.Author);
        Assert.Equal("CC BY 4.0", art.License);
        Assert.Equal([ArtType.COV, ArtType.ICO], art.Files.Select(f => f.Type));
        Assert.Equal(Sha(Cover), art.Files[0].Sha256);
        Assert.Equal(Cover.Length, art.Files[0].Bytes);
        Assert.Equal(Own("mario-no-ps2", ArtType.COV), ModArtList.ArtUri("mario-no-ps2", ArtType.COV).ToString());
    }

    [Fact]
    public void A_line_with_art_and_original_keeps_both()
    {
        var entry = Assert.Single(Parse(Row("SLUS_999.99", "Mod", Arts("mod", FileRow("COV", Cover)), "SLPS_256.75", "Battle Stadium D.O.N.")).Entries);
        Assert.Equal(Original, entry.Original);
        Assert.Equal("Battle Stadium D.O.N.", entry.OriginalName);
        Assert.Equal("mod", entry.Art!.Folder);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("a\\\\b")]
    [InlineData("Mario")]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("mário")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]   // 61
    public void A_bad_folder_takes_the_art_away(string folder)
    {
        var list = Parse(Row("SLUS_999.99", "So artes", Arts(folder, FileRow("COV", Cover))),
            Row("SLUS_999.98", "Com original", Arts(folder, FileRow("COV", Cover)), "SLPS_256.75", "Original"));

        var entry = Assert.Single(list.Entries);   // without art and without original the line is gone
        Assert.Equal("Com original", entry.Name);
        Assert.Null(entry.Art);
        Assert.Equal(Original, entry.Original);
    }

    public static TheoryData<string> BadArts => new()
    {
        Arts("mod", FileRow("COV", Cover), FileRow("COV", Cover)),                       // type twice
        Arts("mod", FileRow("CAPA", Cover)),                                           // unknown type
        Arts("mod", FileRow("cov", Cover)),                                            // not the exact name
        Arts("mod", FileRow("1", Cover)),                                              // a number is not a type
        Arts("mod", FileRow("COV", Sha(Cover)[..63], Cover.Length)),                    // sha short
        Arts("mod", FileRow("COV", Sha(Cover)[..63] + "g", Cover.Length)),              // not hex
        Arts("mod", FileRow("COV", Sha(Cover), 0)),                                    // no bytes
        Arts("mod", FileRow("COV", Sha(Cover), 2 * 1024 * 1024 + 1)),                  // over the ceiling
        Arts("mod"),                                                                // no file
        Arts("mod", [.. Enum.GetNames<ArtType>().Select(t => FileRow(t, Cover)), FileRow("COV", Cover)]),   // nine
        ArtsBy("mod", "", "CC BY 4.0", FileRow("COV", Cover)),                           // no author
        ArtsBy("mod", "Fulano", "  ", FileRow("COV", Cover)),                            // no license
        ArtsBy("mod", "Fu\\u0007lano", "CC BY 4.0", FileRow("COV", Cover)),              // control character
        ArtsBy("mod", new string('a', 201), "CC BY 4.0", FileRow("COV", Cover)),         // too long
        """{ "pasta": "mod", "autor": "Fulano", "licenca": "CC BY 4.0", "arquivos": [ { "tipo": "COV", "sha256": "x", "bytes": "45" } ] }""",
        """{ "pasta": "mod", "autor": "Fulano", "licenca": "CC BY 4.0", "arquivos": [ 7 ] }""",
        """{ "pasta": "mod", "autor": "Fulano", "licenca": "CC BY 4.0", "arquivos": {} }""",
        """{ "pasta": "mod", "autor": "Fulano", "licenca": "CC BY 4.0", "url": "https://example.com/x.png" }""",
        "\"mod\"",
    };

    [Theory, MemberData(nameof(BadArts))]
    public void Bad_art_takes_only_the_art_away(string arts)
    {
        var list = Parse(Row("SLUS_999.99", "So artes", arts), Row("SLUS_999.98", "Com original", arts, "SLPS_256.75", "Original"),
            Row("SLUS_999.97", "Boa", Arts("boa", FileRow("COV", Cover))));

        Assert.Equal(["Com original", "Boa"], list.Entries.Select(e => e.Name));
        Assert.Null(list.Entries[0].Art);
        Assert.NotNull(list.Entries[1].Art);
    }

    [Fact]
    public void Eight_files_one_of_each_type_are_fine_and_the_sha_is_kept_in_small_letters()
    {
        var files = Enum.GetNames<ArtType>().Select(t => FileRow(t, Sha(Cover).ToUpperInvariant(), Cover.Length)).ToArray();
        var art = Assert.Single(Parse(Row("SLUS_999.99", "Mod", Arts("mod-1", files))).Entries).Art!;
        Assert.Equal(8, art.Files.Count);
        Assert.All(art.Files, f => Assert.Equal(Sha(Cover), f.Sha256));
    }

    /// <summary>An old program skips a line without <c>original</c>; this one must still read the list of today the same way.</summary>
    [Fact]
    public void The_list_of_today_reads_as_before()
    {
        var entry = Assert.Single(ModArtList.LoadBuiltIn().Entries);
        Assert.Equal(new GameCode("MALL_026.04"), entry.Code);
        Assert.Equal(Original, entry.Original);
        Assert.Equal("Battle Stadium D.O.N.", entry.OriginalName);
        Assert.Null(entry.Art);
    }

    [Fact]
    public void The_original_name_finds_the_line_even_without_an_original_code()
    {
        var list = Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover)), originalName: "Super Mario 64"));
        Assert.Equal("Mario no PS2", list.FindByName(Mod, "Super Mario 64 (BR)")!.Name);
        Assert.Null(list.Entries[0].Original);
    }

    [Fact]
    public void Half_a_character_in_the_art_is_not_the_list_as_in_the_rest_of_it()
    {
        var json = $$"""{ "versao": 1, "jogos": [ {{Row("SLUS_999.99", "Ruim", ArtsBy("ruim", "\\ud800", "CC BY 4.0", FileRow("COV", Cover)))}}, {{Row("SLUS_999.98", "Boa", Arts("boa", FileRow("COV", Cover)))}} ] }""";
        Assert.Null(ModArtList.TryParse(Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData(" COV", null)]
    [InlineData("cov", null)]
    [InlineData("COV", " ")]
    public void The_type_and_the_sha_are_read_exactly_as_written(string type, string? pad)
    {
        var list = Parse(Row("SLUS_999.99", "Mod", Arts("mod", FileRow(type, (pad ?? "") + Sha(Cover)[(pad?.Length ?? 0)..], Cover.Length)), "SLPS_256.75", "Original"));
        Assert.Null(Assert.Single(list.Entries).Art);
    }

    [Fact]
    public void With_two_lines_of_the_same_name_the_one_with_art_of_its_own_comes_first()
    {
        var list = Parse(Row("SLUS_999.99", "Outro nome", null, "SLPS_256.75", "Foo"),
            Row("SLUS_999.99", "Foo", Arts("foo", FileRow("COV", Cover))));
        Assert.Equal("foo", list.FindByName(Mod, "Foo")!.Art!.Folder);
    }

    // ---- the search ----

    [Fact]
    public async Task One_the_line_by_code_and_name_with_art_of_its_own()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover)))), ("SLUS_200.01", "Mario no PS2"));
        var http = new FakeHttpSource().Respond(Url(new GameCode("SLUS_200.01"), ArtType.COV), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Mario no PS2", titles, default);

        var option = Assert.Single(found.Lookup.Options[ArtType.COV]);
        Assert.Equal(Own("mario", ArtType.COV), option.Source.ToString());
        Assert.Equal(Sha(Cover), option.Sha256);
        Assert.Equal(Cover.Length, option.Bytes);
        Assert.Equal([ArtType.COV], found.Lookup.Options.Keys);
        Assert.Empty(found.Lookup.Unreachable);
        Assert.Null(found.BorrowedFrom);
        Assert.Equal("Mario no PS2", found.MadeFor!.Name);
        Assert.Equal("capas feitas para Mario no PS2, por Fulano", found.Origin);
        Assert.DoesNotContain(http.Requested, u => u.ToString().Contains("SLUS_200.01"));
    }

    [Fact]
    public async Task Art_of_its_own_and_the_original_mix_type_by_type()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Batalha", Arts("batalha", FileRow("COV", Cover)), "SLPS_256.75", "Battle Stadium D.O.N.")));
        var http = new FakeHttpSource().Respond(Url(Original, ArtType.COV), 200).Respond(Url(Original, ArtType.ICO), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Batalha", titles, default);

        Assert.Equal(Own("batalha", ArtType.COV), Assert.Single(found.Lookup.Options[ArtType.COV]).Source.ToString());
        Assert.Equal(Url(Original, ArtType.ICO), Assert.Single(found.Lookup.Options[ArtType.ICO]).Source.ToString());
        Assert.Null(found.Lookup.Options[ArtType.ICO][0].Sha256);
        Assert.Equal(Original, found.BorrowedFrom);
        Assert.Equal("capas feitas para Batalha, por Fulano, e as que faltavam de Battle Stadium D.O.N. (SLPS_256.75)", found.Origin);
    }

    [Fact]
    public async Task Art_of_its_own_with_an_original_that_adds_nothing_cites_only_the_own()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Batalha", Arts("batalha", FileRow("COV", Cover)), "SLPS_256.75", "Battle Stadium D.O.N.")));
        var http = new FakeHttpSource().Respond(Url(Original, ArtType.COV), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Batalha", titles, default);

        Assert.Equal([ArtType.COV], found.Lookup.Options.Keys);
        Assert.Equal(Own("batalha", ArtType.COV), found.Lookup.Options[ArtType.COV][0].Source.ToString());
        Assert.Equal("capas feitas para Batalha, por Fulano", found.Origin);
    }

    [Fact]
    public async Task Two_the_line_by_code_and_name_with_only_an_original_still_comes_before_the_titles()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Batalha", null, "SLPS_256.75", "Battle Stadium D.O.N.")), ("SLUS_200.01", "Batalha"));
        var http = new FakeHttpSource().Respond(Url(Original, ArtType.COV), 200).Respond(Url(new GameCode("SLUS_200.01"), ArtType.COV), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Batalha", titles, default);

        Assert.Equal(Original, found.BorrowedFrom);
        Assert.Null(found.MadeFor);
    }

    [Fact]
    public async Task Three_the_titles_come_before_art_of_its_own_found_by_the_code_alone()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Outro nome", Arts("outro", FileRow("COV", Cover)))), ("SLUS_200.01", "Jogo Teste"));
        var http = new FakeHttpSource().Respond(Url(new GameCode("SLUS_200.01"), ArtType.COV), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Jogo Teste (BR)", titles, default);

        Assert.Equal(new GameCode("SLUS_200.01"), found.BorrowedFrom);
        Assert.Null(found.MadeFor);
    }

    [Fact]
    public async Task Four_the_code_alone_finds_art_of_its_own()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Outro nome", Arts("outro", FileRow("COV", Cover)))), ("SLUS_200.01", "Jogo Teste"));

        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Jogo Teste (BR)", titles, default);

        Assert.Equal(Own("outro", ArtType.COV), Assert.Single(found.Lookup.Options[ArtType.COV]).Source.ToString());
        Assert.Equal("capas feitas para Outro nome, por Fulano", found.Origin);
    }

    [Fact]
    public async Task Two_mods_with_the_code_and_different_folders_need_the_name()
    {
        var mods = Parse(Row("SLUS_999.99", "Mod Um", Arts("mod-um", FileRow("COV", Cover))),
            Row("SLUS_999.99", "Mod Dois", Arts("mod-dois", FileRow("COV", Cover))));
        Assert.Null(mods.FindByCode(Mod));

        var unknown = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mod Tres", new Titles(mods), default);
        Assert.Empty(unknown.Lookup.Options);
        Assert.Null(unknown.Origin);

        var named = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mod Dois", new Titles(mods), default);
        Assert.Equal(Own("mod-dois", ArtType.COV), named.Lookup.Options[ArtType.COV][0].Source.ToString());
    }

    [Fact]
    public void The_same_original_with_and_without_art_is_not_one_thing()
    {
        var mods = Parse(Row("SLUS_999.99", "Mod Um", Arts("mod-um", FileRow("COV", Cover)), "SLPS_256.75", "Original"),
            Row("SLUS_999.99", "Mod Dois", null, "SLPS_256.75", "Original"));
        Assert.Null(mods.FindByCode(Mod));

        var same = Parse(Row("SLUS_999.99", "Mod Um", Arts("mod-um", FileRow("COV", Cover))), Row("SLUS_999.99", "Mod Um (v2)", Arts("mod-um", FileRow("COV", Cover))));
        Assert.Equal("Mod Um", same.FindByCode(Mod)!.Name);
    }

    [Fact]
    public async Task A_code_with_art_in_the_base_never_uses_the_list()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover)))));
        var http = new FakeHttpSource().Respond(Url(Mod, ArtType.LAB), 200);

        var found = await ArtByTitle.LookupAsync(Catalog(http), Mod, "Mario no PS2", titles, default);

        Assert.Equal([ArtType.LAB], found.Lookup.Options.Keys);
        Assert.Null(found.MadeFor);
        Assert.Null(found.Origin);
    }

    [Fact]
    public async Task A_check_that_failed_for_lack_of_internet_never_uses_the_list()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover)))));

        var found = await ArtByTitle.LookupAsync(Catalog(FakeHttpSource.Offline()), Mod, "Mario no PS2", titles, default);

        Assert.Empty(found.Lookup.Options);
        Assert.NotEmpty(found.Lookup.Unreachable);
        Assert.Null(found.MadeFor);
    }

    // ---- the download ----

    private async Task<(ArtResult Result, FakeHttpSource Http)> InstallAsync(byte[]? served, string sha, long bytes, int status = 200,
        bool offline = false)
    {
        var http = offline ? FakeHttpSource.Offline() : new FakeHttpSource().Respond(Own("mario", ArtType.COV), status, served);
        var titles = new Titles(Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", sha, bytes)))));
        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mario no PS2", titles, default);
        var installer = new ArtInstaller(http, Cache);
        var result = await installer.InstallAsync(Mod, Stick, ArtInstaller.AutoPick(found.Lookup.Options, ArtPickMode.First,
            new HashSet<ArtType> { ArtType.COV }, new Random(1)), default);
        return (result, http);
    }

    private string GameCache => ArtCatalog.GameCacheDir(Cache, Mod);

    [Fact]
    public async Task Good_art_of_its_own_goes_to_the_stick_byte_for_byte_with_the_game_code()
    {
        var (result, _) = await InstallAsync(Cover, Sha(Cover), Cover.Length);

        Assert.Equal([ArtType.COV], result.Installed);
        Assert.Equal(Cover, System.IO.File.ReadAllBytes(Path.Combine(StickArt, "SLUS_999.99_COV.png")));
        var cached = Assert.Single(Directory.GetFiles(GameCache, "*.png"));
        Assert.Contains(Sha(Cover)[..16], Path.GetFileName(cached));
    }

    public static TheoryData<string, byte[], string, long> BadDownloads
    {
        get
        {
            var gray = TestImages.Png(140, 200, 8, PngColor.Gray);
            var huge = TestImages.Png(1025, 200);
            var jpeg = TestImages.Jpeg(140, 200);
            var other = TestImages.Png(141, 200);
            return new()
            {
                { "sha errado", Cover, Sha(other), Cover.Length },
                { "maior que o tamanho", Cover, Sha(Cover), Cover.Length - 1 },
                { "menor que o tamanho", Cover, Sha(Cover), Cover.Length + 1 },
                { "não é PNG", jpeg, Sha(jpeg), jpeg.Length },
                { "PNG cinza", gray, Sha(gray), gray.Length },
                { "maior que 1024", huge, Sha(huge), huge.Length },
            };
        }
    }

    [Theory, MemberData(nameof(BadDownloads))]
    public async Task Art_that_is_not_the_one_listed_goes_nowhere(string why, byte[] served, string sha, long bytes)
    {
        var (result, _) = await InstallAsync(served, sha, bytes);

        Assert.True(result.Failed.SequenceEqual([ArtType.COV]), why);
        Assert.Empty(result.NotFound);
        Assert.False(Directory.Exists(StickArt) && Directory.EnumerateFileSystemEntries(StickArt).Any(), why);
        Assert.False(Directory.Exists(GameCache) && Directory.EnumerateFiles(GameCache, "*.png*").Any(), why);
    }

    [Theory]
    [InlineData(404, false)]
    [InlineData(500, false)]
    [InlineData(0, true)]
    public async Task A_server_that_does_not_give_it_counts_as_could_not_download(int status, bool offline)
    {
        var (result, _) = await InstallAsync(null, Sha(Cover), Cover.Length, status, offline);

        Assert.Equal([ArtType.COV], result.Failed);
        Assert.Empty(result.NotFound);
        Assert.False(Directory.Exists(StickArt) && Directory.EnumerateFileSystemEntries(StickArt).Any());
    }

    [Fact]
    public async Task A_spoiled_file_in_the_cache_is_downloaded_again()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover)))));
        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mario no PS2", titles, default);
        var option = found.Lookup.Options[ArtType.COV][0];
        Directory.CreateDirectory(Path.GetDirectoryName(option.CachePath)!);
        var spoiled = TestImages.Png(140, 200, 8, PngColor.Rgb);   // a good PNG, but not the one listed
        System.IO.File.WriteAllBytes(option.CachePath, spoiled);
        var http = new FakeHttpSource().Respond(Own("mario", ArtType.COV), 200, Cover);

        Assert.True(await new ArtInstaller(http, Cache).DownloadToCacheAsync(option, default));

        Assert.Equal(1, http.GetCalls);
        Assert.Equal(Cover, System.IO.File.ReadAllBytes(option.CachePath));
        Assert.True(await new ArtInstaller(http, Cache).DownloadToCacheAsync(option, default));
        Assert.Equal(1, http.GetCalls);   // the good one is used as it is
    }

    [Fact]
    public async Task Art_changed_in_the_list_does_not_use_the_old_file()
    {
        var first = Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover))));
        var second = Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Icon))));
        var a = (await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mario no PS2", new Titles(first), default)).Lookup.Options[ArtType.COV][0];
        var b = (await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mario no PS2", new Titles(second), default)).Lookup.Options[ArtType.COV][0];
        Assert.NotEqual(a.CachePath, b.CachePath);
        Assert.Equal(GameCache, Path.GetDirectoryName(a.CachePath));
    }

    [Fact]
    public async Task Cancelling_stops()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover)))));
        var found = await ArtByTitle.LookupAsync(Catalog(new FakeHttpSource()), Mod, "Mario no PS2", titles, default);
        var http = new FakeHttpSource().Respond(Own("mario", ArtType.COV), 200, Cover);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ArtInstaller(http, Cache).InstallAsync(Mod, Stick,
            new Dictionary<ArtType, ArtOption> { [ArtType.COV] = found.Lookup.Options[ArtType.COV][0] }, cancel.Token));
        Assert.Equal(0, http.GetCalls);
        Assert.False(Directory.Exists(StickArt));
    }

    [Fact]
    public void SCR_and_SCR2_of_its_own_are_two_different_files_and_both_are_picked()
    {
        var scr = new ArtOption(ArtType.SCR, new Uri(Own("m", ArtType.SCR)), "a");
        var scr2 = new ArtOption(ArtType.SCR2, new Uri(Own("m", ArtType.SCR2)), "b");
        var picked = ArtInstaller.AutoPick(new Dictionary<ArtType, IReadOnlyList<ArtOption>> { [ArtType.SCR] = [scr], [ArtType.SCR2] = [scr2] },
            ArtPickMode.Random, new HashSet<ArtType> { ArtType.SCR, ArtType.SCR2 }, new Random(3));
        Assert.Equal(scr, picked[ArtType.SCR]);
        Assert.Equal(scr2, picked[ArtType.SCR2]);
    }

    // ---- the text of the origin, in the paths that fill art by themselves ----

    [Fact]
    public async Task Download_covers_that_are_missing_says_the_art_was_made_for_the_mod()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover)))));
        var http = new FakeHttpSource().Respond(Own("mario", ArtType.COV), 200, Cover);
        var filler = new PS2Kit.Core.Client.StickArtFiller(Catalog(http), new ArtCatalog(http, Path.Combine(Cache, "ps1")),
            new ArtInstaller(http, Cache), _ => Task.FromResult<ITitleSearch?>(titles));
        var game = new PS2Kit.Core.Drive.InstalledGame(Mod, "Mario no PS2", PS2Kit.Core.Drive.GameStorage.IsoDvd, "x", 1, []);

        var report = await filler.FillAsync(Stick, [game], null, default);

        Assert.Equal(1, report.CoversPut);
        Assert.Empty(report.Borrowed);
        Assert.Equal([("Mario no PS2", "capas feitas para Mario no PS2, por Fulano")], report.MadeFor);
        Assert.Equal(Cover, System.IO.File.ReadAllBytes(Path.Combine(StickArt, "SLUS_999.99_COV.png")));
    }

    [Fact]
    public async Task Update_the_stick_gets_the_art_made_for_the_mod_mixed_with_the_original()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Batalha", Arts("batalha", FileRow("COV", Cover)), "SLPS_256.75", "Battle Stadium D.O.N.")));
        var http = new FakeHttpSource().Respond(Own("batalha", ArtType.COV), 200, Cover)
            .Respond(Url(Original, ArtType.ICO), 200, Icon);
        var filler = new PS2Kit.Core.Client.CatalogArtFiller(Catalog(http), new ArtInstaller(http, Cache), _ => Task.FromResult<ITitleSearch?>(titles));

        var result = await filler.FillMissingAsync(Mod, "Batalha", Stick, new HashSet<ArtType> { ArtType.COV, ArtType.ICO }, default);

        Assert.Equal([ArtType.COV, ArtType.ICO], result.Installed.Order());
        Assert.Null(result.BorrowedFrom);
        Assert.Equal("capas feitas para Batalha, por Fulano, e as que faltavam de Battle Stadium D.O.N. (SLPS_256.75)", result.MadeFor);
        Assert.Equal(Cover, System.IO.File.ReadAllBytes(Path.Combine(StickArt, "SLUS_999.99_COV.png")));
        Assert.Equal(Icon, System.IO.File.ReadAllBytes(Path.Combine(StickArt, "SLUS_999.99_ICO.png")));
    }

    [Fact]
    public async Task Art_made_for_the_mod_that_could_not_be_downloaded_says_nothing_of_where_it_came_from()
    {
        var titles = new Titles(Parse(Row("SLUS_999.99", "Mario no PS2", Arts("mario", FileRow("COV", Cover)))));
        var http = new FakeHttpSource().Respond(Own("mario", ArtType.COV), 200, Icon);
        var filler = new PS2Kit.Core.Client.CatalogArtFiller(Catalog(http), new ArtInstaller(http, Cache), _ => Task.FromResult<ITitleSearch?>(titles));

        var result = await filler.FillMissingAsync(Mod, "Mario no PS2", Stick, new HashSet<ArtType> { ArtType.COV }, default);

        Assert.Equal([ArtType.COV], result.Failed);
        Assert.Null(result.MadeFor);
    }

    // ---- the text of the origin ----

    [Fact]
    public void The_origin_is_said_in_english_too()
    {
        var en = CultureInfo.GetCultureInfo("en");
        Assert.Equal("covers made for Mario on PS2, by Fulano",
            TextFormat.With(Texts.ResourceManager.GetString("ArtByTitle_MadeForText", en)!, "Mario on PS2", "Fulano"));
        Assert.Equal("covers made for Batalha, by Fulano, and the missing ones from Battle Stadium D.O.N. (SLPS_256.75)",
            TextFormat.With(Texts.ResourceManager.GetString("ArtByTitle_MadeForAndOriginalText", en)!, "Batalha", "Fulano",
                "Battle Stadium D.O.N.", "SLPS_256.75"));
    }
}
