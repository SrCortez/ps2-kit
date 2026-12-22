using PS2Kit.App.Services;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;
using PS2Kit.Core.Net;
using PS2Kit.Core.Settings;

namespace PS2Kit.App.Tests;

/// <summary>
/// The real Super Nintendo backend looking for covers in the base of other consoles, over a fake internet, a temporary cache and a
/// temporary folder as the stick. Never the network, never a picture of the base.
/// </summary>
public sealed class SnesBackendCoversTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Redrawn = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-snescovers-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "pendrive");
    private string Art => Path.Combine(Stick, "ART");

    public SnesBackendCoversTests() => Directory.CreateDirectory(Stick);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class Web : IHttpSource
    {
        public Dictionary<string, (int Status, byte[]? Body)> Answers { get; } = new();
        public List<Uri> Asked { get; } = new();

        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct)
        {
            Asked.Add(uri);
            var (status, body) = Answers.TryGetValue(uri.ToString(), out var a) ? a : (404, null);
            return Task.FromResult(new HttpResult(status, body));
        }

        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new NotSupportedException();
    }

    /// <summary>Writes a picture of its own: what reaches the stick was redrawn.</summary>
    private sealed class Redraw : IArtConverter
    {
        public int Calls;
        public Action? After;
        public bool FailFirst;

        public ArtConversion Convert(string sourcePath, ArtType type, string targetPath)
        {
            Calls++;
            if (FailFirst && Calls == 1) throw new ArtConvertException("imagem estragada");
            After?.Invoke();
            File.WriteAllBytes(targetPath, Redrawn);
            return new ArtConversion(140, 200, ArtFit.Padded);
        }
    }

    private static string Cover(string file) =>
        OtherConsoleCovers.CoverUri(ArtSourceConfig.LoadDefault(), OtherConsoleCovers.SuperNintendo, file)!.ToString();

    private SnesBackend Make(Web web, Redraw converter) =>
        new(new AppCenter(web, Path.Combine(_dir, "cache"), () => DateTimeOffset.UtcNow, superNintendo: true),
            new ArtInstaller(web, Path.Combine(_dir, "arte"), converter), null,
            () => new AppSettings(null, null, true, false, true), _ => { }, Path.Combine(_dir, "dados"),
            covers: new OtherConsoleCovers(web, Path.Combine(_dir, "cache")));

    [Fact]
    public async Task A_cover_found_is_written_redrawn_and_one_on_the_stick_is_never_replaced()
    {
        var web = new Web();
        web.Answers[Cover("Jogo Novo (USA)")] = (200, Png);
        web.Answers[Cover("Jogo Velho (USA)")] = (200, Png);
        var converter = new Redraw();
        Directory.CreateDirectory(Art);
        File.WriteAllBytes(Path.Combine(Art, "SN_VELHO.ELF_COV.jpg"), [1, 2, 3]);

        var report = await Make(web, converter).AutoCoversAsync(Stick,
        [
            new SnesCoverRequest("SN_NOVO.ELF", "Jogo Novo (USA).sfc", "Jogo Novo"),
            new SnesCoverRequest("SN_VELHO.ELF", "Jogo Velho (USA).sfc", "Jogo Velho"),
            new SnesCoverRequest("SN_NADA.ELF", "Nada (USA).sfc", "Nada"),
        ], default);

        Assert.Equal(new SnesCoverReport(1, 1, 0), report);
        Assert.Equal(1, converter.Calls);
        Assert.Equal(Redrawn, File.ReadAllBytes(Path.Combine(Art, "SN_NOVO.ELF_COV.png")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(Art, "SN_VELHO.ELF_COV.jpg")));
        Assert.False(File.Exists(Path.Combine(Art, "SN_VELHO.ELF_COV.png")));
        Assert.DoesNotContain(web.Asked, u => u.ToString() == Cover("Jogo Velho (USA)"));
        Assert.Equal(1, web.Asked.Count(u => u.Host == "api.github.com"));   // only for the one the name did not find
    }

    [Fact]
    public async Task Stopping_in_the_middle_tells_what_went_in_and_counts_the_rest_to_try_again()
    {
        var web = new Web();
        web.Answers[Cover("Um (USA)")] = (200, Png);
        web.Answers[Cover("Dois (USA)")] = (200, Png);
        web.Answers[Cover("Tres (USA)")] = (200, Png);
        using var stop = new CancellationTokenSource();
        var converter = new Redraw { After = stop.Cancel };

        var report = await Make(web, converter).AutoCoversAsync(Stick,
        [
            new SnesCoverRequest("SN_UM.ELF", "Um (USA).sfc", "Um"),
            new SnesCoverRequest("SN_DOIS.ELF", "Dois (USA).sfc", "Dois"),
            new SnesCoverRequest("SN_TRES.ELF", "Tres (USA).sfc", "Tres"),
        ], stop.Token);

        Assert.Equal(new SnesCoverReport(1, 0, 2), report);
        Assert.True(File.Exists(Path.Combine(Art, "SN_UM.ELF_COV.png")));
    }

    [Fact]
    public async Task A_cover_that_cannot_be_drawn_leaves_the_cache_and_the_next_game_goes_on()
    {
        var web = new Web();
        web.Answers[Cover("Ruim (USA)")] = (200, Png);
        web.Answers[Cover("Boa (USA)")] = (200, Png);
        var converter = new Redraw { FailFirst = true };

        var report = await Make(web, converter).AutoCoversAsync(Stick,
        [
            new SnesCoverRequest("SN_RUIM.ELF", "Ruim (USA).sfc", "Ruim"),
            new SnesCoverRequest("SN_BOA.ELF", "Boa (USA).sfc", "Boa"),
        ], default);

        Assert.Equal(new SnesCoverReport(1, 0, 1), report);
        Assert.False(File.Exists(OtherConsoleCovers.CachePathFor(Path.Combine(_dir, "cache"), OtherConsoleCovers.SuperNintendo, "Ruim (USA)")));
        Assert.True(File.Exists(OtherConsoleCovers.CachePathFor(Path.Combine(_dir, "cache"), OtherConsoleCovers.SuperNintendo, "Boa (USA)")));
    }

    [Fact]
    public async Task A_name_that_is_not_of_this_program_gets_nothing()
    {
        var web = new Web();
        web.Answers[Cover("Jogo (USA)")] = (200, Png);

        var report = await Make(web, new Redraw()).AutoCoversAsync(Stick, [new SnesCoverRequest("..\\OUTRO.ELF", "Jogo (USA).sfc", "Jogo")], default);

        Assert.Equal(SnesCoverReport.None, report);
        Assert.Empty(web.Asked);
        Assert.False(Directory.Exists(Art));
    }
}
