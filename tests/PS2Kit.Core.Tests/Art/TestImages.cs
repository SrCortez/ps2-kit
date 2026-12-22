using System.Buffers.Binary;
using PS2Kit.Core.Art;

namespace PS2Kit.Core.Tests.Art;

/// <summary>PNG and JPG files with a true header and no picture inside: enough for everything the Core reads.</summary>
internal static class TestImages
{
    public static byte[] Png(int width, int height, int bitDepth = 8, PngColor color = PngColor.Palette)
    {
        var b = new byte[33 + 12];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13 }.CopyTo(b, 0);
        "IHDR"u8.CopyTo(b.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(20), height);
        b[24] = (byte)bitDepth;
        b[25] = (byte)color;
        "IEND"u8.CopyTo(b.AsSpan(37));
        return b;
    }

    public static byte[] Jpeg(int width, int height, int extraSegmentBytes = 0)
    {
        var m = new MemoryStream();
        m.Write([0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2]);
        if (extraSegmentBytes > 0)
        {
            m.Write([0xFF, 0xE1, (byte)((extraSegmentBytes + 2) >> 8), (byte)(extraSegmentBytes + 2)]);
            m.Write(new byte[extraSegmentBytes]);
        }
        m.Write([0xFF, 0xC4, 0, 4, 9, 9]);   // a Huffman table: in the C0-CF range, but it has no size
        m.Write([0xFF, 0xC0, 0, 8, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, 0xFF, 0xD9]);
        return m.ToArray();
    }
}

/// <summary>Writes a small PNG of its own and remembers what it was asked; fails for the sources in <see cref="Bad"/>.</summary>
internal sealed class FakeArtConverter : IArtConverter
{
    public static readonly byte[] Output = TestImages.Png(140, 200);
    public List<(string Source, ArtType Type)> Calls { get; } = [];
    public HashSet<string> Bad { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ArtConversion Convert(string sourcePath, ArtType type, string targetPath)
    {
        Calls.Add((sourcePath, type));
        if (Bad.Contains(Path.GetFileName(sourcePath))) throw new ArtConvertException("ruim");
        File.WriteAllBytes(targetPath, Output);
        return new ArtConversion(140, 200, ArtFit.Resized);
    }
}
