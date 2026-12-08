using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS2Kit.App.Converters;

namespace PS2Kit.App.Tests;

/// <summary>
/// Art on the stick comes from anywhere (another program, a copy cut short): a file that is not a readable image gives no
/// image, and never an exception — WPF does not catch what a converter throws, so it would open the error window at every click.
/// </summary>
public sealed class PathToImageConverterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-img-" + Guid.NewGuid().ToString("N"));

    public PathToImageConverterTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static object? Convert(string path) =>
        new PathToImageConverter().Convert(path, typeof(ImageSource), null, CultureInfo.InvariantCulture);

    private static byte[] RealPng()
    {
        var pixels = new byte[64 * 64 * 4];
        new Random(7).NextBytes(pixels);
        var bitmap = BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, pixels, 64 * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    [Fact]
    public void A_real_image_is_read()
    {
        var path = Path.Combine(_dir, "ok.png");
        File.WriteAllBytes(path, RealPng());
        Assert.IsAssignableFrom<ImageSource>(Convert(path));
    }

    [Fact]
    public void Random_bytes_with_an_image_name_give_no_image_and_no_exception()
    {
        var bytes = new byte[4096];
        new Random(11).NextBytes(bytes);
        foreach (var name in new[] { "SLUS_123.45_COV.png", "SLUS_123.45_COV.jpg" })
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllBytes(path, bytes);
            Assert.Null(Convert(path));
        }
    }

    [Fact]
    public void A_truncated_image_never_throws()
    {
        var png = RealPng();
        foreach (var keep in new[] { 8, 40, png.Length / 2, png.Length - 20 })
        {
            var path = Path.Combine(_dir, $"cut{keep}.png");
            File.WriteAllBytes(path, png[..keep]);
            Assert.Null(Record.Exception(() => Convert(path)));
        }
        // Only the signature left: nothing to draw at all.
        Assert.Null(Convert(Path.Combine(_dir, "cut8.png")));
    }

    [Fact]
    public void An_empty_file_gives_no_image()
    {
        var path = Path.Combine(_dir, "empty.png");
        File.WriteAllBytes(path, []);
        Assert.Null(Convert(path));
    }
}
