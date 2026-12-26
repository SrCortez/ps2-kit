using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS2Kit.App.Services;
using PS2Kit.Core.Apps;

namespace PS2Kit.App.Tests;

/// <summary>The cover of an app, drawn for real in a temporary folder, on an ordinary thread, as the program does.</summary>
public sealed class WpfAppCoverMakerTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-capa-app-" + Guid.NewGuid().ToString("N"));
    private string Out => Path.Combine(_tmp, "capa.png");

    public WpfAppCoverMakerTests() => Directory.CreateDirectory(_tmp);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (IOException) { } }

    private (int W, int H, uint[] Px) Read()
    {
        using var file = File.OpenRead(Out);
        BitmapSource image = new FormatConvertedBitmap(
            BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var px = new uint[image.PixelWidth * image.PixelHeight];
        image.CopyPixels(px, image.PixelWidth * 4, 0);
        return (image.PixelWidth, image.PixelHeight, px);
    }

    private string Picture(string name, int w, int h, Func<int, int, uint> bgra)
    {
        var px = new uint[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = bgra(x, y);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        var path = Path.Combine(_tmp, name);
        using var file = File.Create(path);
        encoder.Save(file);
        return path;
    }

    [Fact]
    public void An_app_without_a_logo_gets_a_card_of_the_size_of_a_cover_with_no_transparency()
    {
        new WpfAppCoverMaker().Make(new AppCoverRequest("wLaunchELF"), Out);

        var (w, h, px) = Read();
        Assert.Equal((140, 200), (w, h));
        Assert.All(px, p => Assert.Equal(255u, p >> 24));
        Assert.Equal(0xFFFFFFFF, px[72 * w + 30]);                     // the white circle of the letters
        Assert.True(px.Distinct().Count() > 20);                        // a gradient and letters, not one flat colour
    }

    [Fact]
    public void The_same_name_always_gives_the_same_cover()
    {
        var maker = new WpfAppCoverMaker();
        maker.Make(new AppCoverRequest("Cheat Device"), Out);
        var first = Read().Px;
        maker.Make(new AppCoverRequest("Cheat Device"), Out);
        Assert.Equal(first, Read().Px);
    }

    [Fact]
    public void The_logo_of_the_app_goes_in_the_middle_of_a_dark_card()
    {
        // A red bar with clear margins all around: only the bar counts, and it is widened to the card.
        var logo = Picture("logo.png", 200, 100, (x, y) => x is >= 50 and < 150 && y is >= 40 and < 60 ? 0xFFFF0000 : 0x00000000);

        new WpfAppCoverMaker().Make(new AppCoverRequest("Open PS2 Loader", logo), Out);

        var (w, h, px) = Read();
        Assert.Equal((140, 200), (w, h));
        uint centre = px[h / 2 * w + w / 2];
        Assert.True(((centre >> 16) & 0xFF) > 200 && (centre & 0xFF) < 60);        // red in the middle
        uint corner = px[20 * w + 20];
        Assert.True(((corner >> 16) & 0xFF) < 60);                                  // dark card away from it
        uint nearEdge = px[h / 2 * w + 14];
        Assert.True(((nearEdge >> 16) & 0xFF) > 200);                               // the bar reaches almost the whole width
    }

    [Fact]
    public void A_piece_of_a_picture_without_transparency_loses_its_dark_background()
    {
        // White letters on black, inside a bigger picture: only the piece is used, and its black gives way to the card.
        var big = Picture("fundo.png", 300, 200, (x, y) => x is >= 100 and < 200 && y is >= 50 and < 70 && x % 20 < 10 ? 0xFFFFFFFF : 0xFF000000);

        new WpfAppCoverMaker().Make(new AppCoverRequest("Cheat Device", big, [100, 50, 100, 20]), Out);

        var (w, h, px) = Read();
        Assert.Contains(px, p => p == 0xFFFFFFFF);
        Assert.DoesNotContain(px, p => p == 0xFF000000);
    }

    [Theory]
    [InlineData("não é imagem")]
    [InlineData(null)]
    public void A_logo_that_cannot_be_read_or_a_piece_outside_the_picture_falls_back_to_the_name(string? content)
    {
        string logo;
        IReadOnlyList<int>? crop = null;
        if (content is null)
        {
            logo = Picture("pequena.png", 10, 10, (_, _) => 0xFFFFFFFF);
            crop = [5, 5, 50, 50];
        }
        else
        {
            logo = Path.Combine(_tmp, "ruim.png");
            File.WriteAllText(logo, content);
        }

        new WpfAppCoverMaker().Make(new AppCoverRequest("wLaunchELF", logo, crop), Out);

        Assert.Equal(0xFFFFFFFF, Read().Px[72 * 140 + 30]);            // the circle of the card with the name
    }

    [Theory]
    [InlineData("wLaunchELF", "wL")]
    [InlineData("Cheat Device", "CD")]
    [InlineData("wLaunchELF ISR", "WI")]
    [InlineData("Open PS2 Loader", "OP")]
    [InlineData("  ", "?")]
    public void The_letters_of_the_card_come_from_the_name(string title, string letters) =>
        Assert.Equal(letters, WpfAppCoverMaker.Letters(title));
}
