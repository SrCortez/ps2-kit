using PS2Kit.Core.Net;
using PS2Kit.Core.Tests.Fakes;
using PS2Kit.Core.Updates;

namespace PS2Kit.Core.Tests.Updates;

/// <summary>The look for a newer PS2 Kit: only fakes, nothing goes to the network.</summary>
public sealed class ProgramUpdatesTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-upd-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { /* best effort */ } }

    private string Cache => Path.Combine(_tmp, "versao-nova.json");
    private ProgramUpdates With(IHttpSource http) => new(http, Cache, () => _now);
    private static FakeHttpSource Answer(string body, int status = 200) => new FakeHttpSource().Respond(ProductInfo.ReleasesApiUrl, status, body);
    private static string Releases(params string[] tags) => "[" + string.Join(",", tags.Select(t => $"{{\"tag_name\":\"{t}\",\"prerelease\":true}}")) + "]";

    [Fact]
    public async Task Highest_published_version_above_mine_is_found_whatever_the_order()
    {
        var found = await With(Answer(Releases("v0.9.0", "v0.12.0", "v0.10.1"))).NewerThanAsync("0.11.0", default);
        Assert.Equal(new Version(0, 12, 0), found);
        Assert.Equal("https://github.com/SrCortez/ps2-kit/releases/tag/v0.12.0", ProductInfo.ReleasePageUrl(found!));
    }

    [Fact]
    public void The_notice_sends_to_the_update_page_of_the_site_and_not_to_github()
    {
        Assert.Equal("https://ps2kit.pages.dev/atualizar/", ProductInfo.UpdatePageUrl("pt"));
        Assert.Equal("https://ps2kit.pages.dev/en/update/", ProductInfo.UpdatePageUrl("en"));
        Assert.Equal("https://ps2kit.pages.dev/es/actualizar/", ProductInfo.UpdatePageUrl("es"));
        Assert.Equal("https://ps2kit.pages.dev/en/update/", ProductInfo.UpdatePageUrl("fr"));
    }

    [Theory]
    [InlineData("0.12.0")]
    [InlineData("0.13.0")]
    public async Task Same_or_older_published_version_says_nothing(string mine) =>
        Assert.Null(await With(Answer(Releases("v0.12.0"))).NewerThanAsync(mine, default));

    [Fact]
    public async Task Ten_is_above_nine() =>
        Assert.Equal(new Version(0, 10, 0), await With(Answer(Releases("v0.10.0"))).NewerThanAsync("0.9.0", default));

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"message\":\"x\"}")]
    [InlineData("[]")]
    [InlineData("[1,null,{\"tag_name\":7},{\"tag_name\":\"latest\"},{\"tag_name\":\"v9.9\"},{\"tag_name\":\"v9.9.9/../x\"},{\"tag_name\":\"v9.9.9\\n\"}]")]
    [InlineData("[{\"tag_name\":\"v9.9.9\",\"draft\":true}]")]
    public async Task Strange_answers_are_ignored(string body) =>
        Assert.Null(await With(Answer(body)).NewerThanAsync("0.11.0", default));

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task Refusals_of_github_are_silent(int status) =>
        Assert.Null(await With(Answer("[]", status)).NewerThanAsync("0.11.0", default));

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    public async Task Limit_of_github_waits_a_day_and_keeps_the_version_already_seen(int status)
    {
        await With(Answer(Releases("v0.12.0"))).NewerThanAsync("0.11.0", default);
        _now += TimeSpan.FromHours(25);
        var limited = Answer("{}", status);
        Assert.Equal(new Version(0, 12, 0), await With(limited).NewerThanAsync("0.11.0", default));
        _now += TimeSpan.FromHours(23);
        Assert.Equal(new Version(0, 12, 0), await With(limited).NewerThanAsync("0.11.0", default));
        Assert.Equal(1, limited.GetCalls);
        _now += TimeSpan.FromHours(2);
        await With(limited).NewerThanAsync("0.11.0", default);
        Assert.Equal(2, limited.GetCalls);
    }

    [Fact]
    public async Task No_internet_is_silent_and_is_tried_again_next_time()
    {
        var http = FakeHttpSource.Offline();
        Assert.Null(await With(http).NewerThanAsync("0.11.0", default));
        Assert.False(File.Exists(Cache));
        Assert.Equal(new Version(0, 12, 0), await With(Answer(Releases("v0.12.0"))).NewerThanAsync("0.11.0", default));
    }

    [Fact]
    public async Task Asks_once_a_day_and_compares_the_kept_answer_with_the_running_version()
    {
        var http = Answer(Releases("v0.12.0"));
        Assert.NotNull(await With(http).NewerThanAsync("0.11.0", default));
        _now += TimeSpan.FromHours(23);
        Assert.NotNull(await With(http).NewerThanAsync("0.11.0", default));
        Assert.Null(await With(http).NewerThanAsync("0.12.0", default)); // the program was updated meanwhile
        Assert.Equal(1, http.GetCalls);

        _now += TimeSpan.FromHours(2);
        await With(http).NewerThanAsync("0.11.0", default);
        Assert.Equal(2, http.GetCalls);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    public async Task Broken_kept_answer_is_asked_again(string kept)
    {
        Directory.CreateDirectory(_tmp);
        File.WriteAllText(Cache, kept);
        Assert.NotNull(await With(Answer(Releases("v0.12.0"))).NewerThanAsync("0.11.0", default));
    }
}
