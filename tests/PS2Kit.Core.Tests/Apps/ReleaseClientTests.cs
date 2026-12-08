using PS2Kit.Core.Apps;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Apps;

public class ReleaseClientTests : IDisposable
{
    private const string Api = "https://api.github.com/repos/ps2homebrew/Open-PS2-Loader/releases/tags/latest";
    private const string Json = """
    {"assets":[
     {"name":"OPNPS2LD.ELF","size":1364708,"digest":"sha256:e600aabb","browser_download_url":"https://github.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/OPNPS2LD.ELF","updated_at":"2026-12-03T10:00:00Z"},
     {"name":"OPNPS2LD-v1.2.0-Beta-2271-b3a2199.7z","size":10,"browser_download_url":"https://github.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/x.7z","updated_at":"2026-12-03T10:00:00Z"}
    ]}
    """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private string CacheFile => Path.Combine(_dir, "releases.json");
    private static AppRecipe Opl => AppRecipeSet.LoadDefault().Get("opl");
    private ReleaseClient Client(FakeHttpSource http) => new(http, CacheFile, () => _now);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task Parses_assets_and_digest()
    {
        var r = await Client(new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"")).GetAsync(Opl, false, default);
        Assert.Null(r.Notice);
        Assert.Equal("1.2.0 Beta 2271", r.Release!.Version);
        var elf = r.Release.Assets.Single(a => a.Name == "OPNPS2LD.ELF");
        Assert.Equal(1364708, elf.Size);
        Assert.Equal("E600AABB", elf.Sha256);
        Assert.Null(r.Release.Assets[1].Sha256);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero), r.Release.Date);
    }

    [Fact]
    public void Version_from_asset_name_or_date()
    {
        var d = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal("1.2.0 Beta 2271", ReleaseClient.VersionText(["OPNPS2LD.ELF", "OPNPS2LD-v1.2.0-Beta-2271-b3a2199.7z"], d));
        Assert.Equal("03/12/2026", ReleaseClient.VersionText(["BOOT.ELF"], d));
    }

    [Fact]
    public async Task Second_call_same_day_does_not_ask()
    {
        var http = new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"");
        var c = Client(http);
        await c.GetAsync(Opl, false, default);
        var r = await c.GetAsync(Opl, false, default);
        Assert.Equal(1, http.GetCalls);
        Assert.NotNull(r.Release);
    }

    [Fact]
    public async Task Next_day_sends_etag_and_304_keeps_cache()
    {
        var http = new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"");
        var c = Client(http);
        var first = await c.GetAsync(Opl, false, default);
        _now = _now.AddDays(1);
        var second = await c.GetAsync(Opl, false, default);
        Assert.Equal("\"e1\"", http.LastHeaders["If-None-Match"]);
        Assert.Equal("application/vnd.github+json", http.LastHeaders["Accept"]);
        Assert.Equal(2, http.GetCalls);
        Assert.Equal(first.Release!.Version, second.Release!.Version);
        Assert.Equal(first.Release.Assets.Count, second.Release.Assets.Count);
        Assert.Null(second.Notice);
        await c.GetAsync(Opl, false, default); // CheckedAt was renewed
        Assert.Equal(2, http.GetCalls);
    }

    [Fact]
    public async Task A_weak_etag_is_stored_and_sent_back_verbatim()
    {
        var http = new FakeHttpSource().RespondWithETag(Api, Json, "W/\"e1\"");
        var c = Client(http);
        await c.GetAsync(Opl, false, default);
        _now = _now.AddDays(1);
        var second = await c.GetAsync(Opl, false, default);
        Assert.Equal("W/\"e1\"", http.LastHeaders["If-None-Match"]);
        Assert.NotNull(second.Release);   // 304 answered, so the header was understood
        Assert.Null(second.Notice);
    }

    [Fact]
    public async Task Force_asks_even_on_the_same_day()
    {
        var http = new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"");
        var c = Client(http);
        await c.GetAsync(Opl, false, default);
        await c.GetAsync(Opl, true, default);
        Assert.Equal(2, http.GetCalls);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    public async Task Rate_limit_keeps_cache_and_says_so(int status)
    {
        await Client(new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"")).GetAsync(Opl, false, default);
        _now = _now.AddDays(2);
        var r = await Client(new FakeHttpSource().Respond(Api, status)).GetAsync(Opl, false, default);
        Assert.Equal(ReleaseClient.LimitedText, r.Notice);
        Assert.Equal("1.2.0 Beta 2271", r.Release!.Version);
    }

    [Fact]
    public async Task Offline_without_cache_gives_null_and_notice()
    {
        var r = await Client(FakeHttpSource.Offline()).GetAsync(Opl, false, default);
        Assert.Null(r.Release);
        Assert.Equal(ReleaseClient.OfflineText, r.Notice);
    }

    [Fact]
    public async Task Corrupt_cache_file_is_ignored()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(CacheFile, "{ isso não é json");
        var r = await Client(new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"")).GetAsync(Opl, false, default);
        Assert.NotNull(r.Release);
        Assert.Null(r.Notice);
    }

    private static string JsonWithUrl(string url) =>
        "{\"assets\":[{\"name\":\"OPNPS2LD.ELF\",\"size\":3,\"digest\":\"sha256:e600aabb\",\"browser_download_url\":\"" + url
        + "\",\"updated_at\":\"2026-12-03T10:00:00Z\"}]}";

    [Theory]
    [InlineData("http://github.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/OPNPS2LD.ELF")]   // no TLS
    [InlineData("file:///C:/Windows/OPNPS2LD.ELF")]
    [InlineData("ftp://github.com/OPNPS2LD.ELF")]
    [InlineData("https://example.test/OPNPS2LD.ELF")]
    [InlineData("https://github.com.exemplo.test/OPNPS2LD.ELF")]
    [InlineData("https://naogithub.com/OPNPS2LD.ELF")]
    [InlineData("https://githubusercontent.com.exemplo.test/OPNPS2LD.ELF")]
    [InlineData("/ps2homebrew/OPNPS2LD.ELF")]
    public async Task A_download_address_that_is_not_https_on_github_makes_the_file_unavailable(string url)
    {
        var r = await Client(new FakeHttpSource().Respond(Api, 200, JsonWithUrl(url))).GetAsync(Opl, false, default);
        Assert.NotNull(r.Release);
        Assert.Empty(r.Release.Assets);
    }

    [Theory]
    [InlineData("https://github.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/OPNPS2LD.ELF")]
    [InlineData("https://GitHub.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/OPNPS2LD.ELF")]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1/OPNPS2LD.ELF")]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1/OPNPS2LD.ELF")]
    public async Task A_download_address_on_github_over_https_is_accepted(string url)
    {
        var r = await Client(new FakeHttpSource().Respond(Api, 200, JsonWithUrl(url))).GetAsync(Opl, false, default);
        Assert.Equal(new Uri(url), Assert.Single(r.Release!.Assets).Url);
    }

    [Fact]
    public async Task A_cache_file_changed_to_another_address_is_not_used()
    {
        await Client(new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"")).GetAsync(Opl, false, default);
        var text = File.ReadAllText(CacheFile);
        Assert.Contains("https://github.com/", text);
        File.WriteAllText(CacheFile, text.Replace("https://github.com/", "http://github.com/"));

        Assert.Null(Client(new FakeHttpSource()).Cached(Opl));
        var http = new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"");
        var r = await Client(http).GetAsync(Opl, false, default);   // "fresh" in the file, but not trusted: asked again
        Assert.Equal(1, http.GetCalls);
        Assert.All(r.Release!.Assets, a => Assert.Equal("https", a.Url.Scheme));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"CheckedAt":"2026-12-05T11:00:00+00:00","Info":{"Version":"1","Date":null,"Assets":null}}""")]
    [InlineData("""{"CheckedAt":"2026-12-05T11:00:00+00:00","Info":{"Version":null,"Date":null,"Assets":[]}}""")]
    [InlineData("""{"CheckedAt":"2026-12-05T11:00:00+00:00","Info":{"Version":"1","Date":null,"Assets":[null]}}""")]
    [InlineData("""{"CheckedAt":"2026-12-05T11:00:00+00:00","Info":{"Version":"1","Assets":[{"Name":null,"Size":1,"Url":"https://github.com/a/b"}]}}""")]
    [InlineData("""{"CheckedAt":"2026-12-05T11:00:00+00:00","Info":{"Version":"1","Assets":[{"Name":"OPNPS2LD.ELF","Size":1,"Url":null}]}}""")]
    [InlineData("""{"CheckedAt":"2026-12-05T11:00:00+00:00","Info":{"Version":"1"}}""")]
    public async Task A_well_formed_cache_file_with_nulls_inside_counts_as_no_cache(string entry)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(CacheFile, "{\"" + Api + "\":" + entry + "}");

        Assert.Null(Client(new FakeHttpSource()).Cached(Opl));
        var offline = await Client(FakeHttpSource.Offline()).GetAsync(Opl, false, default);
        Assert.Null(offline.Release);
        Assert.Equal(ReleaseClient.OfflineText, offline.Notice);
        var online = await Client(new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"")).GetAsync(Opl, false, default);
        Assert.Equal("1.2.0 Beta 2271", online.Release!.Version);
    }

    [Fact]
    public async Task An_answer_over_the_ceiling_is_a_github_error_and_keeps_the_cache()
    {
        await Client(new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"")).GetAsync(Opl, false, default);
        _now = _now.AddDays(2);
        var huge = new FakeHttpSource().Respond(Api, 200, new byte[ReleaseClient.MaxAnswerBytes + 1]);
        var r = await Client(huge).GetAsync(Opl, false, default);
        Assert.Equal(FallbackKind.GitHubError, r.Failure);
        Assert.Equal(ReleaseClient.GitHubErrorText(null), r.Notice);
        Assert.Equal("1.2.0 Beta 2271", r.Release!.Version);
    }

    [Fact]
    public async Task Fixed_recipe_never_calls_http()
    {
        var http = new FakeHttpSource();
        var r = await Client(http).GetAsync(AppRecipeSet.LoadDefault().Get("cheatdevice"), false, default);
        Assert.Equal(0, http.GetCalls);
        Assert.Equal("1.7.5", r.Release!.Version);
        Assert.Single(r.Release.Assets);
        Assert.Equal(1699985, r.Release.Assets[0].Size);
    }

    [Fact]
    public async Task Cached_entry_from_the_future_counts_as_stale()
    {
        var http = new FakeHttpSource().RespondWithETag(Api, Json, "\"e1\"");
        var c = Client(http);
        await c.GetAsync(Opl, false, default);
        _now = _now.AddHours(-3); // relógio voltou: a consulta guardada está "no futuro"
        await c.GetAsync(Opl, false, default);
        Assert.Equal(2, http.GetCalls);
    }

    [Fact]
    public async Task Fixed_recipe_without_url_throws_with_what_to_do()
    {
        var broken = AppRecipeSet.LoadDefault().Get("cheatdevice") with { Url = null };
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Client(new FakeHttpSource()).GetAsync(broken, false, default));
        Assert.EndsWith("reinstale o PS2 Kit.", e.Message);
    }
}
