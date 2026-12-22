using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Games;

public sealed class TitleDatabaseTests : IDisposable
{
    private const string Csv =
        "\"sep=,\"\nID,ID2,Title\nSLUS-20312,SLUS_203.12,\"Final Fantasy X\"\n" +
        "SLES-50386,SLES_503.86,\"Title, With Comma\"\nSLUS-20001,SLUS_200.01,\"Say \"\"Hi\"\"\"\n";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public async Task Parses_csv_skipping_sep_line()
    {
        var db = await TitleDatabase.LoadAsync(new FakeHttpSource(Csv), _dir, default);
        Assert.Equal("Final Fantasy X", db.Find(new GameCode("SLUS_203.12")));
        Assert.Equal("Title, With Comma", db.Find(new GameCode("SLES_503.86")));
        Assert.Equal("Say \"Hi\"", db.Find(new GameCode("SLUS_200.01")));
        Assert.Null(db.Find(new GameCode("SLUS_999.99")));
    }

    [Fact]
    public async Task Offline_without_cache_gives_empty_db()
    {
        var db = await TitleDatabase.LoadAsync(FakeHttpSource.Offline(), _dir, default);
        Assert.Null(db.Find(new GameCode("SLUS_203.12")));
    }

    [Fact]
    public async Task Http_error_status_without_cache_gives_empty_db()
    {
        var db = await TitleDatabase.LoadAsync(new FakeHttpSource().Respond(TitleDatabase.DefaultUrl, 500), _dir, default);
        Assert.Null(db.Find(new GameCode("SLUS_203.12")));
    }

    [Fact]
    public async Task Html_200_does_not_overwrite_good_cache()
    {
        await TitleDatabase.LoadAsync(new FakeHttpSource(Csv), _dir, default);
        var file = Path.Combine(_dir, "titles", "PS2_LIST.csv");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-40));
        TitleDatabase.ResetNetworkFailureMemory();

        var db = await TitleDatabase.LoadAsync(new FakeHttpSource("<html><body>Login to Wi-Fi</body></html>"), _dir, default);
        Assert.Equal("Final Fantasy X", db.Find(new GameCode("SLUS_203.12")));
        Assert.Contains("Final Fantasy X", File.ReadAllText(file));
    }

    [Fact]
    public async Task Html_200_without_cache_gives_empty_db_and_writes_nothing()
    {
        var db = await TitleDatabase.LoadAsync(new FakeHttpSource("<html></html>"), _dir, default);
        Assert.Equal(0, db.Count);
        Assert.False(File.Exists(Path.Combine(_dir, "titles", "PS2_LIST.csv")));
    }

    [Fact]
    public async Task Offline_with_stale_cache_is_remembered_for_the_process()
    {
        await TitleDatabase.LoadAsync(new FakeHttpSource(Csv), _dir, default);
        File.SetLastWriteTimeUtc(Path.Combine(_dir, "titles", "PS2_LIST.csv"), DateTime.UtcNow.AddDays(-40));
        TitleDatabase.ResetNetworkFailureMemory();

        var offline = FakeHttpSource.Offline();
        await TitleDatabase.LoadAsync(offline, _dir, default);
        await TitleDatabase.LoadAsync(offline, _dir, default);
        Assert.Equal(1, offline.GetCalls);
    }

    [Fact]
    public async Task Parses_csv_with_crlf_and_bom()
    {
        var csv = (char)0xFEFF + "\"sep=,\"\r\nID,ID2,Title\r\nSLUS-20312,SLUS_203.12,\"Final Fantasy X\"\r\nSLES-50386,SLES_503.86,Other\r\n";
        var db = await TitleDatabase.LoadAsync(new FakeHttpSource(csv), _dir, default);
        Assert.Equal("Final Fantasy X", db.Find(new GameCode("SLUS_203.12")));
        Assert.Equal("Other", db.Find(new GameCode("SLES_503.86")));
    }

    [Fact]
    public async Task Falls_back_to_ID_when_ID2_is_empty_or_invalid()
    {
        var csv = "ID,ID2,Title\nSLUS-20312,,Empty Id2\nSLES-50386,garbage,Bad Id2\n";
        var db = await TitleDatabase.LoadAsync(new FakeHttpSource(csv), _dir, default);
        Assert.Equal("Empty Id2", db.Find(new GameCode("SLUS_203.12")));
        Assert.Equal("Bad Id2", db.Find(new GameCode("SLES_503.86")));
    }

    [Fact]
    public async Task Fresh_cache_is_used_without_download()
    {
        await TitleDatabase.LoadAsync(new FakeHttpSource(Csv), _dir, default);
        var second = new FakeHttpSource(Csv);
        var db = await TitleDatabase.LoadAsync(second, _dir, default);
        Assert.Equal(0, second.GetCalls);
        Assert.Equal("Final Fantasy X", db.Find(new GameCode("SLUS_203.12")));
    }

    [Fact]
    public async Task Stale_cache_is_refreshed_and_kept_if_offline()
    {
        await TitleDatabase.LoadAsync(new FakeHttpSource(Csv), _dir, default);
        var file = Path.Combine(_dir, "titles", "PS2_LIST.csv");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-40));

        TitleDatabase.ResetNetworkFailureMemory();
        var offline = FakeHttpSource.Offline();
        var db =await TitleDatabase.LoadAsync(offline, _dir, default);
        Assert.Equal("Final Fantasy X", db.Find(new GameCode("SLUS_203.12")));

        TitleDatabase.ResetNetworkFailureMemory();
        var updated = new FakeHttpSource("ID,ID2,Title\nSLUS-20312,SLUS_203.12,\"New Title\"\n");
        db = await TitleDatabase.LoadAsync(updated, _dir, default);
        Assert.Equal(1, updated.GetCalls);
        Assert.Equal("New Title", db.Find(new GameCode("SLUS_203.12")));
    }

    [Fact]
    public async Task Cache_dated_in_the_future_is_downloaded_again()
    {
        await TitleDatabase.LoadAsync(new FakeHttpSource(Csv), _dir, default);
        File.SetLastWriteTimeUtc(Path.Combine(_dir, "titles", "PS2_LIST.csv"), DateTime.UtcNow.AddDays(400));
        var again = new FakeHttpSource(Csv);
        await TitleDatabase.LoadAsync(again, _dir, default);
        Assert.Equal(1, again.GetCalls);
    }
}
