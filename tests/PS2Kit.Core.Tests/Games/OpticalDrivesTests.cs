using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Games;

/// <summary>No test here opens a real drive: the aligned stream is exercised over a fake that only accepts whole sectors.</summary>
public sealed class OpticalDrivesTests
{
    /// <summary>Fails the way a CD/DVD volume does when a read is not whole 2048-byte sectors at a sector offset.</summary>
    private sealed class StrictSectorStream(byte[] data) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            Check(count);
            return base.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            Check(buffer.Length);
            return base.Read(buffer);
        }

        private void Check(int count)
        {
            if (Position % 2048 != 0 || count % 2048 != 0)
                throw new IOException($"unaligned read at {Position} for {count}");
        }
    }

    private static byte[] Pattern(int sectors)
    {
        var b = new byte[sectors * 2048];
        for (var i = 0; i < b.Length; i++) b[i] = (byte)(i * 31 + i / 2048);
        return b;
    }

    [Theory]
    [InlineData(@"\\.\E:", true)]
    [InlineData(@"\\.\e:", true)]
    [InlineData(@"E:\jogo.iso", false)]
    [InlineData(@"\\.\PhysicalDrive0", false)]
    [InlineData(@"E:", false)]
    public void Device_path_detection(string path, bool expected) =>
        Assert.Equal(expected, OpticalDrives.IsDevicePath(path));

    [Fact]
    public void Device_path_from_letter()
    {
        Assert.Equal(@"\\.\E:", OpticalDrives.DevicePath("E:"));
        Assert.Equal(@"\\.\E:", OpticalDrives.DevicePath("e"));
    }

    [Fact]
    public void Aligned_stream_reads_unaligned_ranges()
    {
        var data = Pattern(40);
        using var s = new SectorAlignedStream(new StrictSectorStream(data), data.Length);
        Assert.Equal(data.Length, s.Length);

        foreach (var (offset, count) in new[] { (0L, 10), (2040L, 20), (5000L, 7000), (2048L, 2048), (data.Length - 100L, 100) })
        {
            s.Seek(offset, SeekOrigin.Begin);
            var got = new byte[count];
            var n = s.ReadAtLeast(got, count);
            Assert.Equal(count, n);
            Assert.Equal(data.AsSpan((int)offset, count).ToArray(), got);
            Assert.Equal(offset + count, s.Position);
        }
    }

    [Fact]
    public void Aligned_stream_reads_big_range_and_stops_at_end()
    {
        var data = Pattern(700); // more than one internal chunk
        using var s = new SectorAlignedStream(new StrictSectorStream(data), data.Length);
        s.Seek(100, SeekOrigin.Begin);
        var got = new byte[data.Length];
        var total = 0;
        int n;
        while ((n = s.Read(got, total, got.Length - total)) > 0) total += n;
        Assert.Equal(data.Length - 100, total);
        Assert.Equal(data.AsSpan(100).ToArray(), got.AsSpan(0, total).ToArray());
        Assert.Equal(0, s.Read(got, 0, 10));
    }

    [Fact]
    public void Aligned_stream_is_read_only_and_seekable()
    {
        var data = Pattern(4);
        using var s = new SectorAlignedStream(new StrictSectorStream(data), data.Length);
        Assert.True(s.CanRead);
        Assert.True(s.CanSeek);
        Assert.False(s.CanWrite);
        Assert.Throws<NotSupportedException>(() => s.Write(new byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => s.SetLength(1));
        s.Seek(-10, SeekOrigin.End);
        Assert.Equal(data.Length - 10, s.Position);
    }

    private sealed class FailingStream(byte[] data, long failAt) : MemoryStream(data)
    {
        public override int Read(Span<byte> buffer)
        {
            if (Position + buffer.Length > failAt) throw new IOException("sector error");
            return base.Read(buffer);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Position + count > failAt) throw new IOException("sector error");
            return base.Read(buffer, offset, count);
        }
    }

    private const string DiscMessage = "Não consegui ler o disco do leitor E:. Limpe o disco e tente de novo, ou use uma ISO.";

    [Fact]
    public void Inner_read_error_becomes_a_disc_message()
    {
        var data = Pattern(10);
        using var s = new SectorAlignedStream(new FailingStream(data, 4 * 2048), data.Length, drive: "E:");
        var buf = new byte[data.Length];
        var e = Assert.Throws<DiscReadException>(() => s.ReadExactly(buf));
        Assert.Equal(DiscMessage, e.Message);
        Assert.IsAssignableFrom<IOException>(e);
    }

    [Fact]
    public void Short_read_before_the_end_is_a_read_error()
    {
        var data = Pattern(10);
        // The disc ends at 4 sectors although it was said to have 10: not the end of the disc, a read error.
        using var s = new SectorAlignedStream(new StrictSectorStream(data[..(4 * 2048)]), data.Length, drive: "E:");
        var e = Assert.Throws<DiscReadException>(() => s.ReadExactly(new byte[data.Length]));
        Assert.Equal(DiscMessage, e.Message);
    }

    [Fact]
    public async Task Copy_from_failing_disc_throws_the_disc_message()
    {
        var data = Pattern(10);
        var tmp = Path.Combine(Path.GetTempPath(), "ps2kit-disc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            await using var s = new SectorAlignedStream(new FailingStream(data, 4 * 2048), data.Length, drive: "E:");
            var e = await Assert.ThrowsAsync<DiscReadException>(() =>
                PS2Kit.Core.Copy.GameCopier.CopyBytesAsync(s, Path.Combine(tmp, "a.iso.part"), data.Length, null, "x", default));
            Assert.Equal(DiscMessage, e.Message);
        }
        finally { Directory.Delete(tmp, true); }
    }

    [Fact]
    public void KindOf_device_is_optical() =>
        Assert.Equal(SourceKind.OpticalDrive, GameSource.KindOf(@"\\.\E:"));

    [Fact]
    public void KindOf_files_unchanged()
    {
        Assert.Equal(SourceKind.Iso, GameSource.KindOf(@"E:\a.iso"));
        Assert.Equal(SourceKind.Zso, GameSource.KindOf(@"E:\a.zso"));
    }
}
