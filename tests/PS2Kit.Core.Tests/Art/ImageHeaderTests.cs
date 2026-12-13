using PS2Kit.Core.Art;

namespace PS2Kit.Core.Tests.Art;

public class ImageHeaderTests
{
    private static ImageHeader? Read(byte[] b) => ImageHeader.TryRead(new MemoryStream(b));

    [Fact]
    public void Png_header_gives_size_depth_and_colour() =>
        Assert.Equal(new ImageHeader(ImageKind.Png, 490, 700, 8, PngColor.Rgb), Read(TestImages.Png(490, 700, 8, PngColor.Rgb)));

    [Fact]
    public void Jpeg_size_is_found_after_other_segments()
    {
        var h = Read(TestImages.Jpeg(512, 736, extraSegmentBytes: 40_000));
        Assert.Equal((ImageKind.Jpeg, 512, 736), (h!.Kind, h.Width, h.Height));
    }

    [Fact]
    public void Cut_files_and_other_content_give_null()
    {
        foreach (var whole in new[] { TestImages.Png(140, 200), TestImages.Jpeg(140, 200) })
            for (int n = 0; n < 26; n++) Assert.Null(Read(whole[..Math.Min(n, whole.Length - 9)]));
        Assert.Null(Read("BM isto nao e uma imagem que o OPL conheca, so texto"u8.ToArray()));
        Assert.Null(Read(TestImages.Png(0, 200)));
    }

    [Theory]
    [InlineData(140, 200, 8, PngColor.Palette, true)]
    [InlineData(490, 700, 8, PngColor.Rgb, true)]
    [InlineData(1024, 1024, 8, PngColor.Palette, true)]
    [InlineData(512, 720, 8, PngColor.Rgb, false)]     // more video memory than OPL gives one picture
    [InlineData(1025, 10, 8, PngColor.Palette, false)]
    [InlineData(10, 1025, 8, PngColor.Palette, false)]
    [InlineData(140, 200, 8, PngColor.Gray, false)]
    [InlineData(140, 200, 8, PngColor.GrayAlpha, false)]
    public void Opl_shows_only_some_png(int w, int h, int bits, PngColor color, bool shown) =>
        Assert.Equal(shown, ArtStandard.OplShows(Read(TestImages.Png(w, h, bits, color))!));

    [Fact]
    public void Opl_never_shows_a_jpeg() => Assert.False(ArtStandard.OplShows(Read(TestImages.Jpeg(140, 200))!));
}
