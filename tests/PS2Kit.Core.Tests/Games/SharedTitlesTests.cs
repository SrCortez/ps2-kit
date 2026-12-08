using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Games;

public sealed class SharedTitlesTests : IDisposable
{
    private const string Csv = "ID,ID2,Title\nSLUS-20312,SLUS_203.12,\"Final Fantasy X\"\n";
    private static readonly GameCode Code = new("SLUS_203.12");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private int _loads;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>The source may be swapped between calls: the internet going away and coming back.</summary>
    private SharedTitles Shared(Func<FakeHttpSource> http) => new(ct =>
    {
        _loads++;
        return TitleDatabase.LoadAsync(http(), _dir, ct);
    }, () => _now);

    [Fact]
    public async Task A_loaded_list_is_kept_and_never_asked_for_again()
    {
        var shared = Shared(() => new FakeHttpSource(Csv));
        var first = await shared.GetAsync(default);
        _now += TimeSpan.FromHours(5);
        var second = await shared.GetAsync(default);
        Assert.Same(first, second);
        Assert.Equal("Final Fantasy X", second.Find(Code));
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task An_empty_list_from_a_network_failure_is_not_kept_for_the_whole_run()
    {
        var http = FakeHttpSource.Offline();
        var shared = Shared(() => http);

        var offline = await shared.GetAsync(default);
        Assert.Equal(0, offline.Count);

        http = new FakeHttpSource(Csv);   // the internet is back
        _now += SharedTitles.RetryAfter;
        var online = await shared.GetAsync(default);
        Assert.Equal("Final Fantasy X", online.Find(Code));
        Assert.Equal(2, _loads);

        Assert.Same(online, await shared.GetAsync(default));   // and now it is kept
        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task While_the_failure_is_fresh_the_download_is_not_tried_once_per_call()
    {
        // Adding a hundred games asks for the list a hundred times: without internet that must not be a hundred downloads.
        var shared = Shared(FakeHttpSource.Offline);
        await shared.GetAsync(default);
        _now += TimeSpan.FromSeconds(20);
        await shared.GetAsync(default);
        await shared.GetAsync(default);
        Assert.Equal(1, _loads);
        _now += SharedTitles.RetryAfter;
        await shared.GetAsync(default);
        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task A_cancelled_load_is_not_remembered_as_a_failure()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var shared = new SharedTitles(ct =>
        {
            _loads++;
            ct.ThrowIfCancellationRequested();
            return TitleDatabase.LoadAsync(new FakeHttpSource(Csv), _dir, ct);
        }, () => _now);
        // The gate itself refuses a cancelled token, so the loader is not even reached.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shared.GetAsync(cts.Token));
        Assert.Equal("Final Fantasy X", (await shared.GetAsync(default)).Find(Code));
        Assert.Equal(1, _loads);
    }
}
