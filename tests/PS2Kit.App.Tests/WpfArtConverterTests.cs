using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS2Kit.App.Services;
using PS2Kit.Core.Art;

namespace PS2Kit.App.Tests;

/// <summary>Pictures drawn by the test itself, in a temporary folder. It runs on an ordinary thread, as the program does.</summary>
public sealed class WpfArtConverterTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-conv-" + Guid.NewGuid().ToString("N"));
    private string Out => Path.Combine(_tmp, "saida.png.part");

    public WpfArtConverterTests() => Directory.CreateDirectory(_tmp);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (IOException) { } }

    /// <param name="bgra">The colour of each point, as 0xAARRGGBB.</param>
    private string Draw(string name, int w, int h, Func<int, int, uint> bgra, BitmapEncoder? encoder = null, ushort? orientation = null)
    {
        var px = new uint[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = bgra(x, y);
        BitmapSource image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        encoder ??= name.EndsWith(".jpg") ? new JpegBitmapEncoder { QualityLevel = 95 } : new PngBitmapEncoder();
        if (encoder is JpegBitmapEncoder) image = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        BitmapMetadata? meta = null;
        if (orientation is { } o)
        {
            meta = new BitmapMetadata("jpg");
            meta.SetQuery("/app1/ifd/{ushort=274}", o);
        }
        encoder.Frames.Add(BitmapFrame.Create(image, null, meta, null));
        var path = Path.Combine(_tmp, name);
        using var f = File.Create(path);
        encoder.Save(f);
        return path;
    }

    private (int W, int H, uint[] Px) Convert(string source, ArtType type)
    {
        new WpfArtConverter().Convert(source, type, Out);
        var header = ImageHeader.TryRead(Out);
        Assert.NotNull(header);
        Assert.True(ArtStandard.OplShows(header));
        Assert.Equal(ArtStandard.SizeOf(type), (header.Width, header.Height));
        using var s = File.OpenRead(Out);
        var b = new FormatConvertedBitmap(BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var px = new uint[b.PixelWidth * b.PixelHeight];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return (b.PixelWidth, b.PixelHeight, px);
    }

    private static int R(uint p) => (int)(p >> 16 & 255);
    private static int G(uint p) => (int)(p >> 8 & 255);
    private static int A(uint p) => (int)(p >> 24);

    private static uint Circle(int x, int y, int cx, int cy, int r) =>
        (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r ? 0xFFFFFFFF : 0xFF000000;

    [Fact]
    public void A_phone_photo_becomes_a_cover_and_a_circle_stays_a_circle()
    {
        var (w, h, px) = Convert(Draw("foto.jpg", 750, 1000, (x, y) => Circle(x, y, 375, 500, 250)), ArtType.COV);
        int across = Enumerable.Range(0, w).Count(x => R(px[h / 2 * w + x]) > 128);
        int down = Enumerable.Range(0, h).Count(y => R(px[y * w + w / 2]) > 128);
        Assert.InRange(across - down, -1, 1);
        Assert.InRange(across, 98, 102);   // 500 of 1000 points of height, in 200
    }

    [Fact]
    public void A_very_wide_picture_gets_clear_bars_in_a_cover_and_in_a_logo_and_black_ones_in_a_background()
    {
        var wide = Draw("larga.png", 1600, 400, (_, _) => 0xFFFF0000);
        var (w, h, px) = Convert(wide, ArtType.COV);
        Assert.Equal(0, A(px[0]));
        Assert.Equal(0xFFFF0000, px[h / 2 * w + w / 2]);
        (w, h, px) = Convert(wide, ArtType.BG);
        Assert.Equal(0xFF000000, px[0]);
        Assert.Equal(0xFFFF0000, px[h / 2 * w + w / 2]);
        (w, h, px) = Convert(wide, ArtType.LGO);
        Assert.Equal(0, A(px[0]));
        Assert.Equal(0xFFFF0000, px[h / 2 * w + w / 2]);
    }

    [Fact]
    public void A_small_picture_is_enlarged_whole()
    {
        var (_, _, px) = Convert(Draw("pequena.jpg", 70, 100, (_, _) => 0xFF00FF00), ArtType.COV);
        Assert.All(px, p => Assert.True(G(p) > 240 && R(p) < 15 && A(p) == 255));
    }

    [Fact]
    public void A_photo_marked_as_turned_is_put_upright()
    {
        // Orientation 6: the camera saved the top of the picture on the left side.
        var (w, h, px) = Convert(Draw("deitada.jpg", 400, 280, (x, _) => x < 200 ? 0xFFFF0000 : 0xFF00FF00, orientation: 6), ArtType.COV);
        Assert.True(R(px[10 * w + w / 2]) > 200);
        Assert.True(G(px[(h - 10) * w + w / 2]) > 200);
    }

    [Fact]
    public void A_soft_edge_keeps_its_colour()
    {
        var (_, _, px) = Convert(Draw("logo.png", 1200, 500, (x, y) => Circle(x, y, 600, 250, 200) == 0xFFFFFFFF ? 0xFFFFFFFF : 0), ArtType.LGO);
        Assert.Contains(px, p => A(p) is > 0 and < 255);
        Assert.All(px.Where(p => A(p) > 8), p => Assert.True(R(p) >= 235, $"{p:X8}"));
    }

    [Fact]
    public void A_gray_png_becomes_one_that_opl_shows()
    {
        var gray = BitmapSource.Create(140, 200, 96, 96, PixelFormats.Gray8, null, new byte[140 * 200], 140);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(gray));
        var path = Path.Combine(_tmp, "cinza.png");
        using (var f = File.Create(path)) e.Save(f);
        Assert.False(ArtStandard.OplShows(ImageHeader.TryRead(path)!));
        Convert(path, ArtType.COV);
    }

    [Fact]
    public void It_says_the_size_and_what_it_did()
    {
        var converter = new WpfArtConverter();
        Assert.Equal(new ArtConversion(140, 200, ArtFit.Cropped),
            converter.Convert(Draw("foto.jpg", 750, 1000, (_, _) => 0xFF808080), ArtType.COV, Out));
        Assert.Equal(new ArtConversion(140, 200, ArtFit.Padded),
            converter.Convert(Draw("larga.png", 1600, 400, (_, _) => 0xFF808080), ArtType.COV, Out));
        Assert.Equal(new ArtConversion(140, 200, ArtFit.Resized),
            converter.Convert(Draw("pequena.jpg", 70, 100, (_, _) => 0xFF808080), ArtType.COV, Out));
        Assert.Equal(new ArtConversion(300, 125, ArtFit.Resized),
            converter.Convert(Draw("logo.jpg", 300, 125, (_, _) => 0xFF808080), ArtType.LGO, Out));
    }

    [Theory]
    [InlineData(ArtType.COV)] [InlineData(ArtType.COV2)] [InlineData(ArtType.LAB)] [InlineData(ArtType.ICO)]
    [InlineData(ArtType.LGO)] [InlineData(ArtType.SCR)] [InlineData(ArtType.SCR2)] [InlineData(ArtType.BG)]
    public void Every_type_gets_its_own_size(ArtType type) => Convert(Draw("a.jpg", 512, 736, (_, _) => 0xFF808080), type);

    [Fact]
    public void Bad_files_are_refused_with_our_own_text_and_write_nothing()
    {
        var text = Path.Combine(_tmp, "texto.jpg");
        File.WriteAllText(text, "isto é só um texto com nome de imagem, sem nada dentro");
        var whole = File.ReadAllBytes(Draw("inteira.png", 300, 300, (x, y) => 0xFF000000 | (uint)(x * 7919 + y * 104729)));
        var cut = Path.Combine(_tmp, "cortada.png");
        File.WriteAllBytes(cut, whole[..60]);
        var huge = Path.Combine(_tmp, "enorme.png");
        File.WriteAllBytes(huge, [.. whole[..16], 0, 0, 0x4E, 0x20, 0, 0, 0x4E, 0x20, .. whole[24..]]);

        foreach (var (file, say) in new[] { (text, Strings.Art_LocalNotImage), (cut, Strings.Art_LocalDamaged), (huge, Strings.Art_LocalTooBig) })
        {
            var e = Assert.Throws<ArtConvertException>(() => new WpfArtConverter().Convert(file, ArtType.COV, Out));
            Assert.Equal(say, e.Message);
            Assert.Equal(say, Errors.ErrorText.For(e, "x").Do);
        }
        Assert.False(File.Exists(Out));
    }
}
