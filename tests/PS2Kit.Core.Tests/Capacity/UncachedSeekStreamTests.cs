using PS2Kit.Core.Capacity;

namespace PS2Kit.Core.Tests.Capacity;

public class UncachedSeekStreamTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-uncached-" + Guid.NewGuid().ToString("N"));

    public UncachedSeekStreamTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string FileWith(int bytes, out byte[] data)
    {
        data = new byte[bytes];
        new Random(7).NextBytes(data);
        var path = Path.Combine(_dir, "f.bin");
        File.WriteAllBytes(path, data);
        return path;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4096)]
    [InlineData(3 * 1024 * 1024 + 123)]
    public void Reads_the_whole_file_in_order_whatever_its_size(int bytes)
    {
        var path = FileWith(bytes, out var data);
        using var stream = new UncachedSeekStream(path);
        using var all = new MemoryStream();
        stream.CopyTo(all, 70_001);
        Assert.Equal(bytes, stream.Length);
        Assert.Equal(data, all.ToArray());
    }

    [Fact]
    public void Reads_from_any_position_after_a_seek()
    {
        var path = FileWith(2 * 1024 * 1024 + 777, out var data);
        using var stream = new UncachedSeekStream(path);
        var random = new Random(11);
        var buffer = new byte[5000];
        for (int i = 0; i < 200; i++)
        {
            long at = random.NextInt64(0, data.Length);
            stream.Seek(at, SeekOrigin.Begin);
            int want = (int)Math.Min(buffer.Length, data.Length - at);
            stream.ReadExactly(buffer, 0, want);
            Assert.Equal(data.AsSpan((int)at, want).ToArray(), buffer.AsSpan(0, want).ToArray());
        }
        stream.Seek(0, SeekOrigin.End);
        Assert.Equal(0, stream.Read(buffer, 0, buffer.Length));
    }
}
