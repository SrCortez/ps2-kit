using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS2Kit.App.Services;
using PS2Kit.Core.Art;
using PS2Kit.Core.Net;

namespace PS2Kit.App.Tests;

/// <summary>The preview of an image of the computer is the same file the stick would get. Temporary folder only; no network.</summary>
public sealed class ArtServicePreviewTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-previa-" + Guid.NewGuid().ToString("N"));
    private string PreviewDir => Path.Combine(_tmp, "previa");

    public ArtServicePreviewTests() => Directory.CreateDirectory(_tmp);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (IOException) { } }

    private sealed class NoNetwork : IHttpSource
    {
        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct) => throw new InvalidOperationException("sem rede nos testes");
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new InvalidOperationException("sem rede nos testes");
    }

    private ArtService Service(IArtConverter? converter = null)
    {
        var http = new NoNetwork();
        return new ArtService(new ArtCatalog(http, Path.Combine(_tmp, "cache")),
            new ArtInstaller(http, Path.Combine(_tmp, "cache"), converter ?? new WpfArtConverter()), PreviewDir);
    }

    private string Draw(string name, int w, int h, BitmapEncoder encoder, PixelFormat format)
    {
        var px = new uint[w * h];
        Array.Fill(px, 0xFF336699);
        BitmapSource image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, format, null, 0)));
        var path = Path.Combine(_tmp, name);
        using var f = File.Create(path);
        encoder.Save(f);
        return path;
    }

    [Fact]
    public async Task Image_that_goes_as_it_is_is_shown_itself()
    {
        var png = Draw("boa.png", 140, 200, new PngBitmapEncoder(), PixelFormats.Bgr24);
        var before = File.ReadAllBytes(png);

        var preview = await Service().PrepareLocalAsync(ArtType.COV, png, CancellationToken.None);

        Assert.Equal(new LocalArtPreview(png, new ArtConversion(140, 200, ArtFit.Untouched)), preview);
        Assert.Equal(before, File.ReadAllBytes(png));
        Assert.False(Directory.Exists(PreviewDir));
    }

    [Fact]
    public async Task Photo_is_converted_into_the_preview_folder_and_the_original_is_not_changed()
    {
        var jpg = Draw("foto.jpg", 750, 1000, new JpegBitmapEncoder(), PixelFormats.Bgr24);
        var before = File.ReadAllBytes(jpg);
        var written = File.GetLastWriteTimeUtc(jpg);

        var preview = await Service().PrepareLocalAsync(ArtType.COV, jpg, CancellationToken.None);

        Assert.Equal(new ArtConversion(140, 200, ArtFit.Cropped), preview.Conversion);
        Assert.Equal(PreviewDir, Path.GetDirectoryName(preview.Path));
        Assert.EndsWith(".png", preview.Path);
        var header = ImageHeader.TryRead(preview.Path)!;
        Assert.Equal((ImageKind.Png, 140, 200), (header.Kind, header.Width, header.Height));
        Assert.Equal(before, File.ReadAllBytes(jpg));
        Assert.Equal(written, File.GetLastWriteTimeUtc(jpg));
        Assert.Empty(Directory.GetFiles(PreviewDir, "*.part"));
    }

    [Fact]
    public async Task Another_slot_or_a_changed_file_gets_another_preview_file()
    {
        var jpg = Draw("foto.jpg", 750, 1000, new JpegBitmapEncoder(), PixelFormats.Bgr24);
        var service = Service();

        var cover = await service.PrepareLocalAsync(ArtType.COV, jpg, CancellationToken.None);
        var back = await service.PrepareLocalAsync(ArtType.COV2, jpg, CancellationToken.None);
        File.SetLastWriteTimeUtc(jpg, File.GetLastWriteTimeUtc(jpg).AddMinutes(1));
        var changed = await service.PrepareLocalAsync(ArtType.COV, jpg, CancellationToken.None);

        Assert.Equal(3, new[] { cover.Path, back.Path, changed.Path }.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public async Task Refused_image_throws_our_text()
    {
        var text = Path.Combine(_tmp, "texto.jpg");
        File.WriteAllText(text, "só texto");
        var e = await Assert.ThrowsAsync<ArtConvertException>(() => Service().PrepareLocalAsync(ArtType.COV, text, CancellationToken.None));
        Assert.Equal(Strings.Art_LocalNotImage, e.Message);
    }

    [Fact]
    public async Task Missing_file_is_a_disk_error()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(
            () => Service().PrepareLocalAsync(ArtType.COV, Path.Combine(_tmp, "sumiu.jpg"), CancellationToken.None));
    }
}
