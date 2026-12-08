using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Client;

/// <summary><see cref="CatalogArtFiller"/> with a fake HTTP source: never touches the network.</summary>
public sealed class ArtFillerTests : IDisposable
{
    private static readonly GameCode Code = new("SLUS_203.12");
    private const string Base = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2/SLUS_203.12/SLUS_203.12_";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-artfill-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_root, "cache");
    private string Stick => Path.Combine(_root, "stick");
    private string Art => Path.Combine(Stick, "ART");

    private static byte[] Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 7, 7, 7];
    private static byte[] OldJpg => [0xFF, 0xD8, 0xFF, 0xE0, 1, 1, 1];

    public ArtFillerTests()
    {
        Directory.CreateDirectory(Cache);
        Directory.CreateDirectory(Art);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private CatalogArtFiller Filler(FakeHttpSource http) => new(new ArtCatalog(http, Cache), new ArtInstaller(http, Cache));

    [Fact]
    public async Task Art_filler_downloads_only_the_missing_types()
    {
        // The source has a cover and a label; the stick already has its own label and icon.
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png).Respond(Base + "LAB.png", 200, Png);
        File.WriteAllBytes(Path.Combine(Art, "SLUS_203.12_LAB.jpg"), OldJpg);
        File.WriteAllBytes(Path.Combine(Art, "SLUS_203.12_ICO.png"), OldJpg);

        var result = await Filler(http).FillMissingAsync(Code, Stick, new HashSet<ArtType> { ArtType.COV }, default);

        Assert.Equal([ArtType.COV], result.Installed);
        Assert.Empty(result.Missing);
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(Art, "SLUS_203.12_COV.png")));
        Assert.Equal(OldJpg, File.ReadAllBytes(Path.Combine(Art, "SLUS_203.12_LAB.jpg")));
        Assert.False(File.Exists(Path.Combine(Art, "SLUS_203.12_LAB.png")));
        Assert.Equal(OldJpg, File.ReadAllBytes(Path.Combine(Art, "SLUS_203.12_ICO.png")));
        Assert.Equal(["SLUS_203.12_COV.png", "SLUS_203.12_ICO.png", "SLUS_203.12_LAB.jpg"],
            Directory.GetFiles(Art).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(1, http.GetCalls); // only the cover was downloaded
    }

    [Fact]
    public async Task Art_filler_reports_a_type_the_source_does_not_have_as_not_found()
    {
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png);

        var result = await Filler(http).FillMissingAsync(Code, Stick, new HashSet<ArtType> { ArtType.COV, ArtType.BG }, default);

        Assert.Equal([ArtType.COV], result.Installed);
        Assert.Equal([ArtType.BG], result.NotFound);
        Assert.Empty(result.Failed);
        Assert.False(File.Exists(Path.Combine(Art, "SLUS_203.12_BG.png")));
    }

    [Fact]
    public async Task Art_filler_offline_reports_failed_and_writes_nothing()
    {
        var result = await Filler(FakeHttpSource.Offline()).FillMissingAsync(Code, Stick, new HashSet<ArtType> { ArtType.COV }, default);

        Assert.Empty(result.Installed);
        Assert.Equal([ArtType.COV], result.Failed);
        Assert.Empty(Directory.GetFiles(Art));
    }

    [Fact]
    public async Task Apply_writes_chosen_and_local_images_and_returns_what_failed()
    {
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png);
        var cover = new ArtOption(ArtType.COV, new Uri(Base + "COV.png"), Path.Combine(Cache, "cov.png"));
        var localJpg = Path.Combine(_root, "fundo.jpeg");
        File.WriteAllBytes(localJpg, OldJpg);
        var localGif = Path.Combine(_root, "icone.gif");
        File.WriteAllBytes(localGif, [1, 2, 3]);
        var art = new ManualArt(
            new Dictionary<ArtType, ArtOption> { [ArtType.COV] = cover },
            new Dictionary<ArtType, string> { [ArtType.BG] = localJpg, [ArtType.ICO] = localGif });

        var missing = await Filler(http).ApplyAsync(Code, Stick, art, default);

        Assert.Equal([ArtType.ICO], missing);
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(Art, "SLUS_203.12_COV.png")));
        Assert.Equal(OldJpg, File.ReadAllBytes(Path.Combine(Art, "SLUS_203.12_BG.jpg")));
        Assert.False(File.Exists(Path.Combine(Art, "SLUS_203.12_ICO.gif")));
    }

    [Fact]
    public async Task Apply_reports_a_chosen_image_that_could_not_be_downloaded()
    {
        var cover = new ArtOption(ArtType.COV, new Uri(Base + "COV.png"), Path.Combine(Cache, "cov.png"));
        var art = new ManualArt(new Dictionary<ArtType, ArtOption> { [ArtType.COV] = cover }, new Dictionary<ArtType, string>());

        var missing = await Filler(FakeHttpSource.Offline()).ApplyAsync(Code, Stick, art, default);

        Assert.Equal([ArtType.COV], missing);
        Assert.Empty(Directory.GetFiles(Art));
    }

    [Fact]
    public async Task Apply_passes_cancellation_on()
    {
        var local = Path.Combine(_root, "fundo.jpg");
        File.WriteAllBytes(local, OldJpg);
        var art = new ManualArt(new Dictionary<ArtType, ArtOption>(), new Dictionary<ArtType, string> { [ArtType.BG] = local });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Filler(new FakeHttpSource()).ApplyAsync(Code, Stick, art, cts.Token));
        Assert.Empty(Directory.GetFiles(Art));
    }
}
