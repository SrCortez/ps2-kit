using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Client;

/// <summary><see cref="StickArtFiller"/> with a fake HTTP source: never touches the network.</summary>
public sealed class StickArtFillerTests : IDisposable
{
    private static readonly GameCode Ps2Code = new("SLUS_203.12");
    private static readonly GameCode Ps1Code = new("SLUS_000.67");
    private const string Ps2Cov = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2/SLUS_203.12/SLUS_203.12_COV.png";
    private const string Ps1Cov = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS1/SLUS_000.67/SLUS_000.67_COV.png";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-stickart-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_root, "stick");
    private string Art => Path.Combine(Stick, "ART");

    private static byte[] Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 7, 7, 7];
    private static byte[] OldJpg => [0xFF, 0xD8, 0xFF, 0xE0, 1, 1, 1];

    public StickArtFillerTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "cache", "ps1"));
        Directory.CreateDirectory(Art);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private StickArtFiller Filler(FakeHttpSource http, ITitleSearch? titles = null)
    {
        var cache = Path.Combine(_root, "cache");
        var config = ArtSourceConfig.LoadDefault();
        return new StickArtFiller(new ArtCatalog(http, cache, config),
            new ArtCatalog(http, Path.Combine(cache, "ps1"), config.ForPs1()), new ArtInstaller(http, cache),
            titles is null ? null : _ => Task.FromResult<ITitleSearch?>(titles));
    }

    private const string Base = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2/";
    private static readonly GameCode Hack = new("MALL_026.04");
    private static readonly PS2Kit.Core.Tests.Art.ArtByTitleTests.FakeTitles DonTitles =
        new(("SLPS_256.75", "Battle Stadium D.O.N."), ("SLUS_203.12", "Final Fantasy X"));

    [Fact]
    public async Task Translation_with_a_changed_code_gets_the_original_art_under_its_own_code()
    {
        var http = new FakeHttpSource().Respond(Base + "SLPS_256.75/SLPS_256.75_COV.png", 200, Png)
            .Respond(Base + "SLPS_256.75/SLPS_256.75_ICO.png", 200, Png);
        var game = new InstalledGame(Hack, "Battle Stadium D.O.N (BR)", GameStorage.IsoDvd, "x", 1, []);

        var report = await Filler(http, DonTitles).FillAsync(Stick, [game], null, default);

        Assert.Equal(1, report.CoversPut);
        Assert.Empty(report.WithoutCover);
        Assert.Equal([("Battle Stadium D.O.N (BR)", "capas de Battle Stadium D.O.N. (SLPS_256.75)")], report.Borrowed);
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(Art, "MALL_026.04_COV.png")));
        Assert.True(File.Exists(Path.Combine(Art, "MALL_026.04_ICO.png")));
        Assert.DoesNotContain(Directory.GetFiles(Art), f => f.Contains("SLPS_256.75"));
    }

    [Fact]
    public async Task A_game_whose_title_has_no_pair_is_still_reported_as_not_in_the_database()
    {
        var http = new FakeHttpSource().Respond(Base + "SLPS_256.75/SLPS_256.75_COV.png", 200, Png);
        var game = new InstalledGame(Hack, "Battle Stadium D.O.N 2 (BR)", GameStorage.IsoDvd, "x", 1, []);

        var report = await Filler(http, DonTitles).FillAsync(Stick, [game], null, default);

        Assert.Equal(0, report.CoversPut);
        Assert.Empty(report.Borrowed);
        Assert.Equal([("Battle Stadium D.O.N 2 (BR)", "a base de capas não tem este jogo")], report.WithoutCover);
        Assert.Empty(Directory.GetFiles(Art));
    }

    [Fact]
    public async Task A_code_with_art_of_its_own_never_borrows()
    {
        var http = new FakeHttpSource().Respond(Base + "MALL_026.04/MALL_026.04_LAB.png", 200, Png)
            .Respond(Base + "SLPS_256.75/SLPS_256.75_COV.png", 200, Png);
        var game = new InstalledGame(Hack, "Battle Stadium D.O.N (BR)", GameStorage.IsoDvd, "x", 1, []);

        var report = await Filler(http, DonTitles).FillAsync(Stick, [game], null, default);

        Assert.Empty(report.Borrowed);
        Assert.Equal(["MALL_026.04_LAB.png"], Directory.GetFiles(Art).Select(Path.GetFileName));
        Assert.Equal([("Battle Stadium D.O.N (BR)", "a base de capas não tem este jogo")], report.WithoutCover);
    }

    private static InstalledGame Ps2(string title, GameStorage storage, params string[] present) =>
        new(Ps2Code, title, storage, "x", 1, present);

    private static InstalledGame Ps1(string title, params string[] present) =>
        new(Ps1Code, title, GameStorage.Ps1, Path.Combine("POPS", "Crash.VCD"), 1, present);

    [Fact]
    public async Task Fill_downloads_only_missing_types_for_ps2_and_ps1()
    {
        var http = new FakeHttpSource().Respond(Ps2Cov, 200, Png).Respond(Ps2Cov.Replace("COV", "LAB"), 200, Png).Respond(Ps1Cov, 200, Png);
        File.WriteAllBytes(Path.Combine(Art, "SLUS_203.12_LAB.jpg"), OldJpg);
        var games = new[] { Ps2("Jogo A", GameStorage.IsoDvd, "LAB"), Ps1("Crash") };

        var report = await Filler(http).FillAsync(Stick, games, null, default);

        Assert.Equal(2, report.CoversPut);
        Assert.Empty(report.WithoutCover);
        Assert.Equal(OldJpg, File.ReadAllBytes(Path.Combine(Art, "SLUS_203.12_LAB.jpg")));
        Assert.False(File.Exists(Path.Combine(Art, "SLUS_203.12_LAB.png")));
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(Art, "SLUS_203.12_COV.png")));
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(Art, "XX.Crash.ELF_COV.png")));
    }

    [Fact]
    public async Task Two_copies_of_a_code_are_filled_once()
    {
        // The count for one copy is the baseline: a second copy must add no request.
        var single = new FakeHttpSource().Respond(Ps2Cov, 200, Png);
        await Filler(single).FillAsync(Stick, [Ps2("Jogo A", GameStorage.IsoDvd)], null, default);
        var baseline = single.Requested.Count(u => u.ToString() == Ps2Cov);
        Directory.Delete(Art, true);
        Directory.CreateDirectory(Art);
        Directory.Delete(Path.Combine(_root, "cache"), true);
        Directory.CreateDirectory(Path.Combine(_root, "cache", "ps1"));
        var http = new FakeHttpSource().Respond(Ps2Cov, 200, Png);

        var report = await Filler(http).FillAsync(Stick,
            [Ps2("Jogo A", GameStorage.IsoDvd), Ps2("Jogo A", GameStorage.Ul)], null, default);

        Assert.True(baseline > 0);
        Assert.Equal(baseline, http.Requested.Count(u => u.ToString() == Ps2Cov));
        Assert.Empty(report.WithoutCover);
        Assert.True(File.Exists(Path.Combine(Art, "SLUS_203.12_COV.png")));
    }

    [Fact]
    public async Task Game_without_code_is_reported()
    {
        var game = new InstalledGame(null, "Jogo X", GameStorage.IsoDvd, "x", 1, []);

        var report = await Filler(new FakeHttpSource()).FillAsync(Stick, [game], null, default);

        Assert.Equal(0, report.CoversPut);
        Assert.Equal([("Jogo X", "não achei o código do jogo")], report.WithoutCover);
    }

    [Fact]
    public async Task Game_the_source_does_not_have_is_reported_as_not_in_the_database()
    {
        var report = await Filler(new FakeHttpSource()).FillAsync(Stick, [Ps2("Jogo A", GameStorage.IsoDvd)], null, default);

        Assert.Equal([("Jogo A", "a base de capas não tem este jogo")], report.WithoutCover);
    }

    [Fact]
    public async Task Fill_never_overwrites_and_reports_offline_games()
    {
        File.WriteAllBytes(Path.Combine(Art, "SLUS_203.12_LAB.jpg"), OldJpg);
        var http = FakeHttpSource.Offline(); // the fake answers 404 for a 500; a thrown request is what "no internet" looks like

        var report = await Filler(http).FillAsync(Stick, [Ps2("Jogo A", GameStorage.IsoDvd, "LAB")], null, default);

        Assert.Equal([("Jogo A", "não consegui baixar; confira a internet")], report.WithoutCover);
        Assert.Equal(OldJpg, File.ReadAllBytes(Path.Combine(Art, "SLUS_203.12_LAB.jpg")));
        Assert.Equal(["SLUS_203.12_LAB.jpg"], Directory.GetFiles(Art).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Game_that_already_has_a_cover_is_not_reported()
    {
        var game = Ps2("Jogo A", GameStorage.IsoDvd, "COV");

        var report = await Filler(FakeHttpSource.Offline()).FillAsync(Stick, [game], null, default);

        Assert.Equal(0, report.CoversPut);
        Assert.Empty(report.WithoutCover);
    }

    [Fact]
    public async Task Progress_reports_each_game()
    {
        var http = new FakeHttpSource().Respond(Ps2Cov, 200, Png);
        var seen = new List<ArtFillProgress>();
        var progress = new SyncProgress<ArtFillProgress>(seen.Add);
        var games = new[] { Ps2("Jogo A", GameStorage.IsoDvd), Ps2("Jogo A2", GameStorage.Ul), Ps1("Crash") };

        await Filler(http).FillAsync(Stick, games, progress, default);

        Assert.Equal([1, 2, 3], seen.Select(p => p.Done));
        Assert.All(seen, p => Assert.Equal(3, p.Total));
        Assert.Equal(["Jogo A", "Jogo A2", "Crash"], seen.Select(p => p.Title));
    }

    [Fact]
    public async Task Cancellation_throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Filler(new FakeHttpSource()).FillAsync(Stick, [Ps2("Jogo A", GameStorage.IsoDvd)], null, cts.Token));
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
