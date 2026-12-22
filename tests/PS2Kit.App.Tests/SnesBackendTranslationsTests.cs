using PS2Kit.App.Services;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;
using PS2Kit.Core.Net;
using PS2Kit.Core.Settings;
using PS2Kit.Core.Snes;

namespace PS2Kit.App.Tests;

/// <summary>The real Super Nintendo backend with the catalogue of translations over a fake internet and a temporary cache.</summary>
public sealed class SnesBackendTranslationsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-snesbk-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class Counting(int status) : IHttpSource
    {
        public int Calls;

        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResult(status, null));
        }

        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new NotSupportedException();
    }

    private SnesBackend Make(IHttpSource http, Translations? translations, Action<string>? open = null) =>
        new(new AppCenter(http, Path.Combine(_dir, "cache"), () => DateTimeOffset.UtcNow, superNintendo: true),
            new ArtInstaller(http, Path.Combine(_dir, "arte"), new PS2Kit.App.Services.WpfArtConverter()), null,
            () => new AppSettings(null, null, true, false, true), _ => { }, Path.Combine(_dir, "dados"), translations, open);

    [Fact]
    public async Task A_catalogue_that_is_not_published_yet_is_asked_once_per_run_and_is_silent()
    {
        var http = new Counting(404);
        var backend = Make(http, new Translations(http, Path.Combine(_dir, "cache")));

        var first = await backend.TranslationsAsync(default);
        var second = await backend.TranslationsAsync(default);

        Assert.Equal(TranslationListState.Unavailable, first.State);
        Assert.Null(first.Notice);
        Assert.Same(first, second);
        Assert.Equal(1, http.Calls);
    }

    [Fact]
    public async Task A_catalogue_that_failed_is_asked_again_only_after_five_minutes()
    {
        var http = new Counting(404);
        var now = DateTimeOffset.UtcNow;
        var backend = new SnesBackend(null!, null!, null, () => new AppSettings(null, null, true, false, true), _ => { },
            Path.Combine(_dir, "dados"), new Translations(http, Path.Combine(_dir, "cache"))) { Now = () => now };

        await backend.TranslationsAsync(default);
        now += TimeSpan.FromMinutes(4);
        await backend.TranslationsAsync(default);
        Assert.Equal(1, http.Calls);

        now += TimeSpan.FromMinutes(2);
        Assert.Equal(TranslationListState.Unavailable, (await backend.TranslationsAsync(default)).State);
        Assert.Equal(2, http.Calls);
    }

    [Fact]
    public async Task Without_a_catalogue_nothing_is_asked()
    {
        var http = new Counting(200);
        var list = await Make(http, null).TranslationsAsync(default);
        Assert.Empty(list.Entries);
        Assert.Equal(0, http.Calls);
    }

    [Fact]
    public void Only_https_pages_are_opened()
    {
        var opened = new List<string>();
        var backend = Make(new Counting(404), null, opened.Add);
        backend.OpenPage(new Uri("https://github.com/grupo"));
        backend.OpenPage(new Uri("http://github.com/grupo"));
        backend.OpenPage(new Uri("file:///C:/Windows/notepad.exe"));
        backend.OpenPage(new Uri("https://quem:senha@site.com/"));
        Assert.Equal(["https://github.com/grupo"], opened);
    }
}
