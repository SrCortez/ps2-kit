namespace PS2Kit.Core.Art;

/// <summary>What OPL can show, read in its source (src/textures.c, 1.2.0 Beta 2271). Not checked on a console.</summary>
public static class ArtStandard
{
    private const int MaxSide = 1024;
    private const long MaxTextureBytes = 720L * 512 * 4;

    /// <summary>The usual size of each art type (the one of the art base and of OPL Manager).</summary>
    public static (int Width, int Height) SizeOf(ArtType type) => type switch
    {
        ArtType.COV => (140, 200),
        ArtType.COV2 => (242, 344),
        ArtType.LAB => (18, 240),
        ArtType.ICO => (128, 128),
        ArtType.LGO => (300, 125),
        ArtType.SCR or ArtType.SCR2 => (250, 188),
        ArtType.BG => (640, 480),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>
    /// False for a JPG (OPL dropped it in October 2024, commit c5a12a0), a gray PNG, a side over 1024 or more video memory
    /// than OPL gives to one picture: it then shows the default cover, as if there were no art.
    /// </summary>
    public static bool OplShows(ImageHeader h) =>
        h is { Kind: ImageKind.Png, Color: PngColor.Rgb or PngColor.Rgba or PngColor.Palette, Width: <= MaxSide, Height: <= MaxSide }
        && TextureBytes(h) <= MaxTextureBytes;

    /// <summary>gsKit_texture_size: memory goes in blocks of 256 bytes, 8x8 points in full colour and 16x16 in 256 colours.</summary>
    private static long TextureBytes(ImageHeader h)
    {
        // A palette under 4 bits is expanded to full colour by OPL; one of 4 bits takes even less than counted here.
        var side = h is { Color: PngColor.Palette, BitDepth: >= 4 } ? 16 : 8;
        long across = (h.Width + side - 1) / side, down = (h.Height + side - 1) / side;
        return (across + 7) / 8 * 8 * ((down + 3) / 4 * 4) * 256;
    }
}
