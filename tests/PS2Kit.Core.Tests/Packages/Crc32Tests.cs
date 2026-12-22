using System.Text;
using PS2Kit.Core.Packages;

namespace PS2Kit.Core.Tests.Packages;

public sealed class Crc32Tests
{
    private static uint Of(ReadOnlySpan<byte> data)
    {
        var c = new Crc32();
        c.Append(data);
        return c.Value;
    }

    [Fact]
    public void Known_value() => Assert.Equal(0xCBF43926u, Of("123456789"u8));

    [Fact]
    public void Empty_is_zero() => Assert.Equal(0u, new Crc32().Value);

    [Fact]
    public void Appending_in_pieces_gives_the_same()
    {
        var data = new byte[100_003];
        new Random(5).NextBytes(data);
        var c = new Crc32();
        int pos = 0;
        foreach (var len in new[] { 1, 7, 8, 9, 4096, 3, 50_000 })
        {
            c.Append(data.AsSpan(pos, len));
            pos += len;
        }
        c.Append(data.AsSpan(pos));
        Assert.Equal(Of(data), c.Value);
    }

    [Fact]
    public void Matches_the_crc_the_zip_writer_stores()
    {
        var data = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("PS2 Kit ", 3000)));
        var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        using (var s = zip.CreateEntry("a.bin").Open()) s.Write(data);
        ms.Position = 0;
        using var read = new System.IO.Compression.ZipArchive(ms);
        Assert.Equal(read.Entries[0].Crc32, Of(data));
    }
}
