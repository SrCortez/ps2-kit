using PS2Kit.Core.Art;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Art;

public sealed class Ps1ArtTests : IDisposable
{
    private static readonly GameCode Code = new("SLUS_009.02");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-ps1art-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_root, "cache");
    private string Drive => Path.Combine(_root, "drive");

    public Ps1ArtTests() { Directory.CreateDirectory(Cache); Directory.CreateDirectory(Drive); }
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private static byte[] Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private ArtCatalog Ps1Catalog(FakeHttpSource http) =>
        new(http, Path.Combine(Cache, "ps1"), ArtSourceConfig.LoadDefault().ForPs1());

    [Fact]
    public async Task Ps1CatalogUsesPs1Folder()
    {
        var http = new FakeHttpSource();
        await Ps1Catalog(http).GetOptionsAsync(Code, default);
        Assert.NotEmpty(http.Requested);
        Assert.All(http.Requested, u => Assert.Contains("/PS1/SLUS_009.02/", u.ToString()));
    }

    [Fact]
    public async Task Ps1HasNoFallbackRequest()
    {
        var http = new FakeHttpSource();
        var o = await Ps1Catalog(http).GetOptionsAsync(Code, default);
        Assert.DoesNotContain(http.Requested, u => u.ToString().Contains("xlenore"));
        Assert.False(o.ContainsKey(ArtType.COV));
    }

    [Fact]
    public async Task InstallWithArtKey()
    {
        var option = new ArtOption(ArtType.COV, new Uri("https://example.test/PS1/SLUS_009.02/SLUS_009.02_COV.png"),
            Path.Combine(Cache, "ps1", "COV.png"));
        var http = new FakeHttpSource().Respond(option.Source.ToString(), 200, Png);
        var r = await new ArtInstaller(http, Cache).InstallAsync("XX.Game.ELF", Drive,
            new Dictionary<ArtType, ArtOption> { [ArtType.COV] = option }, default);
        Assert.Equal([ArtType.COV], r.Installed);
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "XX.Game.ELF_COV.png")));
    }
}
