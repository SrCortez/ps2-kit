using PS2Kit.Core.About;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;
using PS2Kit.Core.Tests.Games;

namespace PS2Kit.Core.Tests.GameConfig;

public sealed class WideCheatClientTests : IDisposable
{
    private static readonly GameCode Code = new("SLES_000.01");
    private static readonly string Url = CheatSourceConfig.LoadDefault().UriFor(Code).ToString();
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-wide-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private int _elfReads;

    private const string Text = "//ELF CRC=00000003\nMastercode\n90100000 0c040000\n20100010 00000001\n";

    private string Dir => Path.Combine(_tmp, "cheats");
    private string Cached => Path.Combine(Dir, "SLES_000.01.cht");

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { /* best effort */ }
    }

    private Task<WideCheatAnswer> Find(FakeHttpSource http, byte[]? elf = null, CancellationToken ct = default) =>
        new WideCheatClient(http, Dir, () => _now).FindAsync(Code, () => { _elfReads++; return elf is null ? null : new BootElf(elf); }, ct);

    private static FakeHttpSource With(int status, string body) => new FakeHttpSource().Respond(Url, status, body);

    [Fact]
    public void Default_source_loads_and_builds_the_address()
    {
        var c = CheatSourceConfig.LoadDefault();
        var uri = c.UriFor(new GameCode("SLUS_205.52"));
        Assert.Equal("https", uri.Scheme);
        Assert.EndsWith("/CHT/SLUS_205.52.cht", uri.ToString());
        Assert.InRange(c.MaxBytes, 12_556, 1024 * 1024); // the largest file of the collection has 12,556 bytes
        Assert.Null(Credits.CheatCredit(c with { Enabled = false }));
    }

    [Fact]
    public async Task Found_downloads_only_that_file_and_keeps_it()
    {
        var http = With(200, Text);
        var a = await Find(http);
        Assert.Equal(WideCheatStatus.Found, a.Status);
        Assert.Null(a.OldCopyFrom);
        Assert.Equal([new Uri(Url)], http.Requested);
        Assert.Equal([Cached], Directory.GetFiles(Dir));
    }

    [Fact]
    public async Task Fresh_copy_asks_nothing_and_an_older_one_asks_again()
    {
        var http = With(200, Text);
        await Find(http);
        _now += TimeSpan.FromHours(23);
        await Find(http);
        Assert.Equal(1, http.GetCalls);
        _now += TimeSpan.FromHours(2);
        await Find(http);
        Assert.Equal(2, http.GetCalls);
    }

    [Fact]
    public async Task Missing_is_not_in_base_and_drops_the_old_copy()
    {
        await Find(With(200, Text));
        _now += TimeSpan.FromDays(2);
        Assert.Equal(WideCheatStatus.NotInBase, (await Find(new FakeHttpSource())).Status);
        Assert.False(File.Exists(Cached));
    }

    [Fact]
    public async Task Offline_without_copy() => Assert.Equal(WideCheatStatus.Offline, (await Find(FakeHttpSource.Offline())).Status);

    [Fact]
    public async Task Offline_with_old_copy_uses_it_and_says_the_day()
    {
        var day = _now;
        await Find(With(200, Text));
        _now += TimeSpan.FromDays(12);
        var a = await Find(FakeHttpSource.Offline());
        Assert.Equal(WideCheatStatus.Found, a.Status);
        Assert.Equal(day, a.OldCopyFrom);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task Refused_statuses(int status)
    {
        Assert.Equal(WideCheatStatus.SiteRefused, (await Find(With(status, ""))).Status);
        await Find(With(200, Text));
        _now += TimeSpan.FromDays(2);
        Assert.NotNull((await Find(With(status, ""))).OldCopyFrom);
    }

    [Theory]
    [InlineData("<!DOCTYPE html><html><body>Entre na rede</body></html>", WideCheatStatus.NotACheatFile)]
    [InlineData("", WideCheatStatus.NotACheatFile)]
    [InlineData("\"Jogo\"\nMastercode\n90100000 0c040000\n", WideCheatStatus.NotInBase)]
    public async Task What_has_no_widescreen_code_is_not_kept(string body, WideCheatStatus expected)
    {
        Assert.Equal(expected, (await Find(With(200, body))).Status);
        Assert.False(Directory.Exists(Dir));
    }

    [Fact]
    public async Task Too_big_is_not_a_cheat_file() =>
        Assert.Equal(WideCheatStatus.NotACheatFile, (await Find(With(200, Text + new string('/', 70_000)))).Status);

    [Fact]
    public async Task The_disc_edition_is_compared()
    {
        Assert.Equal(DiscMatch.Same, (await Find(With(200, Text), [3, 0, 0, 0, 0, 0, 0, 0])).Match);
        Assert.Equal(DiscMatch.Different, (await Find(With(200, Text), [4, 0, 0, 0])).Match);
        Assert.Equal(DiscMatch.Unknown, (await Find(With(200, Text))).Match);
    }

    [Fact]
    public async Task Nothing_to_compare_does_not_read_the_game()
    {
        var a = await Find(With(200, "Widescreen\n20100010 00000001\n"), [3, 0, 0, 0]);
        Assert.Equal(DiscMatch.Unknown, a.Match);
        Assert.Equal(0, _elfReads);
    }

    [Fact]
    public async Task A_mastercode_the_game_does_not_have_is_reported()
    {
        var http = With(200, Text);
        Assert.True((await Find(http, BootElfTests.Elf(0x100000, 0x11111111))).HookMissing);
        Assert.False((await Find(http, BootElfTests.Elf(0x100000, 0x0C040000))).HookMissing);
        Assert.False((await Find(http, BootElfTests.Elf(0x500000, 0x11111111))).HookMissing); // not loaded yet: says nothing
        Assert.False((await Find(http)).HookMissing);
    }

    [Fact]
    public async Task Cache_folder_that_cannot_be_written_still_answers()
    {
        Directory.CreateDirectory(_tmp);
        await File.WriteAllTextAsync(Dir, "um arquivo no lugar da pasta");
        Assert.Equal(WideCheatStatus.Found, (await Find(With(200, Text))).Status);
    }

    [Fact]
    public async Task Cancelled_throws()
    {
        var http = With(200, Text);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Find(http, ct: new CancellationToken(true)));
        Assert.Equal(0, http.GetCalls);
    }

    [Fact]
    public async Task Disabled_never_asks()
    {
        var http = With(200, Text);
        var client = new WideCheatClient(http, Dir, () => _now, CheatSourceConfig.LoadDefault() with { Enabled = false });
        Assert.False(client.Enabled);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.FindAsync(Code, () => null, default));
        Assert.Equal(0, http.GetCalls);
    }
}
