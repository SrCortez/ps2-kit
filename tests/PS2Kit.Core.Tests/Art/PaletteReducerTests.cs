using PS2Kit.Core.Art;

namespace PS2Kit.Core.Tests.Art;

public class PaletteReducerTests
{
    /// <summary>The BGRA of each point after the reduction: palette entry of its index.</summary>
    private static byte[] Rebuild(IndexedImage image)
    {
        var bgra = new byte[image.Indices.Length * 4];
        for (int i = 0; i < image.Indices.Length; i++)
            image.Palette.AsSpan(image.Indices[i] * 4, 4).CopyTo(bgra.AsSpan(i * 4));
        return bgra;
    }

    private static byte[] RandomPicture(int points, int seed)
    {
        var bgra = new byte[points * 4];
        new Random(seed).NextBytes(bgra);
        for (int i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
        return bgra;
    }

    [Fact]
    public void Few_colours_are_kept_exactly()
    {
        var bgra = new byte[200 * 3 * 4];
        for (int i = 0; i < 600; i++)
        {
            int colour = i % 200;
            bgra[i * 4] = (byte)colour;
            bgra[i * 4 + 1] = (byte)(255 - colour);
            bgra[i * 4 + 2] = (byte)(colour * 7);
            bgra[i * 4 + 3] = (byte)(colour < 100 ? 255 : 128);
        }
        var image = PaletteReducer.Reduce(bgra);
        Assert.Equal(200, image.ColorCount);
        Assert.Equal(bgra, Rebuild(image));
    }

    [Fact]
    public void Many_colours_become_at_most_256()
    {
        var bgra = RandomPicture(64 * 64, seed: 7);
        var image = PaletteReducer.Reduce(bgra);
        Assert.InRange(image.ColorCount, 2, 256);
        Assert.Equal(64 * 64, image.Indices.Length);
        Assert.All(image.Indices, i => Assert.True(i < image.ColorCount));
    }

    [Fact]
    public void Fewer_colours_can_be_asked()
    {
        var image = PaletteReducer.Reduce(RandomPicture(32 * 32, seed: 3), maxColors: 16);
        Assert.Equal(16, image.ColorCount);
        Assert.All(image.Indices, i => Assert.True(i < 16));
    }

    [Fact]
    public void Fully_transparent_pixels_share_one_colour()
    {
        byte[] bgra = [10, 20, 30, 0, 200, 100, 50, 0, 1, 2, 3, 0, 9, 9, 9, 255];
        var image = PaletteReducer.Reduce(bgra);
        Assert.Equal(2, image.ColorCount);
        Assert.Equal(image.Indices[0], image.Indices[1]);
        Assert.Equal(image.Indices[0], image.Indices[2]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, image.Palette.AsSpan(image.Indices[0] * 4, 4).ToArray());
    }

    [Fact]
    public void Soft_edges_keep_several_alpha_levels()
    {
        // A logo of four colours whose edges fade out from 255 to 0: about a thousand colours in all.
        byte[][] logo = [[255, 255, 255], [0, 0, 200], [0, 180, 255], [40, 40, 40]];
        var bgra = new byte[logo.Length * 256 * 4];
        for (int c = 0; c < logo.Length; c++)
            for (int a = 0; a < 256; a++)
            {
                int at = (c * 256 + a) * 4;
                logo[c].CopyTo(bgra, at);
                bgra[at + 3] = (byte)a;
            }
        var image = PaletteReducer.Reduce(bgra);
        var alphas = Enumerable.Range(0, image.ColorCount).Select(i => image.Palette[i * 4 + 3]).Distinct().Count();
        Assert.True(alphas > 16, $"só {alphas} níveis de transparência");
    }

    [Fact]
    public void Average_error_is_small_on_a_gradient()
    {
        const int w = 256, h = 64;
        var bgra = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int at = (y * w + x) * 4;
                bgra[at] = (byte)x;
                bgra[at + 1] = (byte)(y * 4);
                bgra[at + 2] = (byte)(255 - x);
                bgra[at + 3] = 255;
            }
        var rebuilt = Rebuild(PaletteReducer.Reduce(bgra));
        for (int channel = 0; channel < 4; channel++)
        {
            double sum = 0;
            for (int i = channel; i < bgra.Length; i += 4) sum += Math.Abs(bgra[i] - rebuilt[i]);
            Assert.True(sum / (w * h) < 8, $"canal {channel}: erro médio {sum / (w * h):0.00}");
        }
    }

    [Fact]
    public void Same_input_gives_same_output()
    {
        var bgra = RandomPicture(48 * 48, seed: 5);
        var first = PaletteReducer.Reduce(bgra);
        var second = PaletteReducer.Reduce(bgra);
        Assert.Equal(first.Palette, second.Palette);
        Assert.Equal(first.Indices, second.Indices);
    }

    [Fact]
    public void Input_is_not_changed()
    {
        byte[] bgra = [10, 20, 30, 0, 9, 9, 9, 255];
        PaletteReducer.Reduce(bgra);
        Assert.Equal(new byte[] { 10, 20, 30, 0, 9, 9, 9, 255 }, bgra);
    }

    [Fact]
    public void Wrong_length_or_colour_count_throws()
    {
        Assert.Throws<ArgumentException>(() => PaletteReducer.Reduce(new byte[6]));
        Assert.Throws<ArgumentException>(() => PaletteReducer.Reduce(new byte[8], maxColors: 0));
        Assert.Throws<ArgumentException>(() => PaletteReducer.Reduce(new byte[8], maxColors: 257));
    }

    [Fact]
    public void Empty_picture_gives_empty_result()
    {
        var image = PaletteReducer.Reduce([]);
        Assert.Equal(0, image.ColorCount);
        Assert.Empty(image.Indices);
    }
}
