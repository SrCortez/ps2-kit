using System.Text;
using PS2Kit.Core.Net;
using PS2Kit.Core.Redump;

namespace PS2Kit.Core.Tests.Redump;

/// <summary>libretro's text lists (clrmamepro). Every list here is made up: names and sums are invented.</summary>
public sealed class LibretroListTests : IDisposable
{
    private const string Md5A = "0123456789abcdef0123456789abcdef";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-libretro-" + Guid.NewGuid().ToString("N"));
    public LibretroListTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static string Text(string system, string roms) => $$"""
        clrmamepro (
        	name "{{system}}"
        	description "{{system}}"
        	version "2026.11.14"
        	extensions "bin|iso"
        )

        {{roms}}
        """;

    private static readonly string Ps2Roms = $$"""
        game (
        	name "Jogo Inventado (Brasil)"
        	region "Brazil"
        	serial "SLUS-99999"
        	rom ( name "Jogo Inventado (Brasil).iso" size 4700000000 crc 01ABCDEF md5 {{Md5A.ToUpperInvariant()}} sha1 X serial "SLUS-99999" )
        )
        game (
        	name "Com (Parenteses) no Nome"
        	rom ( name "a.iso" size 10 crc 00000001 md5 FEDCBA9876543210FEDCBA9876543210 )
        )
        """;

    private static RedumpList Read(string text, RomListKind kind) => RedumpList.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)), kind);

    [Fact]
    public void Reads_the_text_list_by_md5()
    {
        var list = Read(Text("Sony - PlayStation 2", Ps2Roms), RomListKind.Ps2);
        Assert.Equal(2, list.Games);
        Assert.Equal("2026.11.14", list.Version);
        Assert.Equal(["Jogo Inventado (Brasil)"], list.Find(Md5A, 4_700_000_000).Names);
        Assert.Equal(RedumpVerdict.Known, list.FindExact("fedcba9876543210fedcba9876543210").Verdict);
        Assert.Equal(RedumpVerdict.Different, list.FindExact("11111111111111111111111111111111").Verdict);
    }

    [Fact]
    public void A_cartridge_is_found_by_crc_and_size()
    {
        var list = Read(Text("Nintendo - Super Nintendo Entertainment System", """
            game (
            	name "Cartucho Inventado (USA)"
            	rom ( name "Cartucho Inventado (USA).sfc" size 1048576 crc 05FBB855 md5 3369347F7663B133CE445C15200A5AFA )
            )
            """), RomListKind.Snes);
        Assert.Equal(RedumpVerdict.Known, list.FindCrc(0x05FBB855, 1048576).Verdict);
        Assert.Equal(RedumpVerdict.Different, list.FindCrc(0x05FBB855, 2097152).Verdict);
    }

    [Theory]
    [InlineData("Sony - PlayStation", "ps2", false)]
    [InlineData("Sony - PlayStation 2", "ps1", false)]
    [InlineData("Sony - PlayStation Portable", "ps1", false)]
    [InlineData("Sony - PlayStation", "ps1", true)]
    [InlineData("Sony - PlayStation 2", "ps2", true)]
    [InlineData("Nintendo - Super Nintendo Entertainment System", "snes", true)]
    [InlineData("Sony - PlayStation", "snes", false)]
    public void Each_list_is_only_of_its_console(string system, string key, bool accepted)
    {
        var kind = key switch { "ps1" => RomListKind.Ps1, "ps2" => RomListKind.Ps2, _ => RomListKind.Snes };
        Assert.Equal(accepted, kind.Accepts(system));
        var text = Text(system, Ps2Roms);
        if (accepted) Read(text, kind);
        else Assert.Throws<RedumpListException>(() => Read(text, kind));
    }

    [Theory]
    [InlineData("clrmamepro ( name \"Sony - PlayStation 2\" ) game ( name \"x\" rom ( name \"a\" size 1 md5 0123456789abcdef0123456789abcdef ")]
    [InlineData("isto não é uma lista")]
    [InlineData("")]
    public void A_cut_or_strange_text_is_not_a_list(string text)
    {
        var e = Assert.Throws<RedumpListException>(() => Read(text, RomListKind.Ps2));
        Assert.Equal(RedumpListException.NotAListText, e.Message);
    }

    [Fact]
    public void The_url_is_the_raw_file_on_github()
    {
        Assert.Equal("https://raw.githubusercontent.com/libretro/libretro-database/master/metadat/redump/Sony%20-%20PlayStation%202.dat",
            RomListKind.Ps2.LibretroUrl);
    }

    private sealed class FakeHttp(int status, string? body) : IHttpSource
    {
        public List<Uri> Asked { get; } = new();
        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct)
        {
            Asked.Add(uri);
            return Task.FromResult(new HttpResult(status, body is null ? null : Encoding.UTF8.GetBytes(body)));
        }
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => Task.FromResult(true);
    }

    [Fact]
    public async Task Download_keeps_the_list_only_when_it_reads()
    {
        var store = new RedumpStore(_dir, RomListKind.Ps1);
        var bad = new FakeHttp(200, Text("Sony - PlayStation 2", Ps2Roms));
        await Assert.ThrowsAsync<RedumpListException>(() => store.DownloadAsync(bad, CancellationToken.None));
        Assert.Null(store.Load());

        var good = new FakeHttp(200, Text("Sony - PlayStation", Ps2Roms));
        var list = await store.DownloadAsync(good, CancellationToken.None);
        Assert.Equal(2, list.Games);
        Assert.Equal(RomListKind.Ps1.LibretroUrl, good.Asked.Single().AbsoluteUri);
        Assert.True(File.Exists(Path.Combine(_dir, "ps1.dat")));
        Assert.NotNull(store.Load());
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
    }

    [Fact]
    public async Task A_failed_download_says_to_try_again()
    {
        var store = new RedumpStore(_dir, RomListKind.Snes);
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => store.DownloadAsync(new FakeHttp(404, null), CancellationToken.None));
        Assert.Contains("404", e.Message);
    }
}
