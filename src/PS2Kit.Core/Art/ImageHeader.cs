using System.Buffers.Binary;

namespace PS2Kit.Core.Art;

public enum ImageKind { Png, Jpeg }

public enum PngColor { Gray = 0, Rgb = 2, Palette = 3, GrayAlpha = 4, Rgba = 6 }

/// <summary>What the first bytes of a PNG or JPG say. The kind comes from the content, never from the extension.</summary>
/// <param name="BitDepth">Bits per channel.</param>
/// <param name="Color">PNG only; null for a JPG.</param>
public sealed record ImageHeader(ImageKind Kind, int Width, int Height, int BitDepth, PngColor? Color)
{
    /// <summary>A JPG keeps its size after the metadata; more than this before it is not a sane picture.</summary>
    private const int MaxJpegWalk = 1024 * 1024;

    /// <summary>Null when the file is neither a PNG nor a JPG, or is cut. A disk error (IOException, UnauthorizedAccessException) is thrown.</summary>
    public static ImageHeader? TryRead(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return TryRead(s);
    }

    /// <summary>Reads only the beginning of <paramref name="s"/>. Bad content gives null, never an exception.</summary>
    public static ImageHeader? TryRead(Stream s)
    {
        Span<byte> b = stackalloc byte[26];
        int got = s.ReadAtLeast(b, b.Length, throwOnEndOfStream: false);
        if (got >= 2 && b[0] == 0xFF && b[1] == 0xD8)
        {
            s.Position = 2;
            return ReadJpeg(s);
        }
        if (got < b.Length || !b[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
            || !b.Slice(12, 4).SequenceEqual("IHDR"u8)) return null;
        int w = BinaryPrimitives.ReadInt32BigEndian(b[16..]), h = BinaryPrimitives.ReadInt32BigEndian(b[20..]);
        var color = (PngColor)b[25];
        return w > 0 && h > 0 && Enum.IsDefined(color) ? new ImageHeader(ImageKind.Png, w, h, b[24], color) : null;
    }

    /// <summary>Walks the segments up to the one with the size (SOF).</summary>
    private static ImageHeader? ReadJpeg(Stream s)
    {
        Span<byte> size = stackalloc byte[7];
        while (s.Position < MaxJpegWalk)
        {
            if (s.ReadByte() != 0xFF) return null;
            int marker;
            do { marker = s.ReadByte(); } while (marker == 0xFF);
            if (marker is -1 or 0xD9 or 0xDA) return null;        // ended, or the picture began, without a size
            if (marker is 0x01 or (>= 0xD0 and <= 0xD8)) continue; // these have no length
            if (s.ReadAtLeast(size[..2], 2, throwOnEndOfStream: false) < 2) return null;
            int length = BinaryPrimitives.ReadUInt16BigEndian(size);
            if (length < 2) return null;
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (s.ReadAtLeast(size[..5], 5, throwOnEndOfStream: false) < 5) return null;
                int h = BinaryPrimitives.ReadUInt16BigEndian(size[1..]), w = BinaryPrimitives.ReadUInt16BigEndian(size[3..]);
                return w > 0 && h > 0 ? new ImageHeader(ImageKind.Jpeg, w, h, size[0], null) : null;
            }
            s.Position += length - 2;
        }
        return null;
    }
}
