using PS2Kit.Core.Packages;

namespace PS2Kit.Core.Tests.Packages;

public sealed class PackageIsoStreamTests
{
    /// <summary>A package entry as compressed readers give it: forward only, at most 1000 bytes a read, no async.</summary>
    private sealed class ForwardSource(byte[] data, Action<long>? afterRead = null) : Stream
    {
        private long _pos;
        public long Delivered => _pos;
        public bool Disposed { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(Math.Min(count, 1000), data.Length - _pos);
            Array.Copy(data, _pos, buffer, offset, n);
            _pos += n;
            afterRead?.Invoke(_pos);
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            throw new InvalidOperationException("leitura assíncrona da fonte");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            throw new InvalidOperationException("leitura assíncrona da fonte");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }

    private sealed class Owner : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private static byte[] Data(int size, int seed = 9)
    {
        var d = new byte[size];
        new Random(seed).NextBytes(d);
        return d;
    }

    private static uint CrcOf(byte[] d)
    {
        var c = new Crc32();
        c.Append(d);
        return c.Value;
    }

    private readonly List<ForwardSource> _opened = [];

    private PackageIsoStream Over(byte[] content, long? length = null, uint? crc = null, IDisposable? owner = null,
        int headBytes = 8192, CancellationToken ct = default, Action<long>? afterRead = null) =>
        new(() =>
        {
            var s = new ForwardSource(content, afterRead);
            _opened.Add(s);
            return s;
        }, length ?? content.Length, crc, owner, ct, headBytes);

    private static byte[] ReadAll(Stream s)
    {
        var all = new byte[s.Length];
        s.ReadExactly(all);
        return all;
    }

    [Fact]
    public void Reads_everything_in_one_opening()
    {
        var d = Data(50_000);
        using var s = Over(d, crc: CrcOf(d));
        Assert.Equal(d, ReadAll(s));
        Assert.Equal(0, s.Read(new byte[5], 0, 5));
        Assert.Equal(1, s.Openings);
    }

    [Fact]
    public void Seeks_inside_the_head_do_not_open_again()
    {
        var d = Data(50_000);
        using var s = Over(d);
        var buf = new byte[3000];
        s.Position = 6000;
        s.ReadExactly(buf);   // past the head of 8192: the head is filled on the way
        s.Position = 100;
        s.ReadExactly(buf);
        Assert.Equal(d.AsSpan(100, 3000).ToArray(), buf);
        s.Position = 9000;
        s.ReadExactly(buf);   // forward again: same opening
        Assert.Equal(d.AsSpan(9000, 3000).ToArray(), buf);
        Assert.Equal(1, s.Openings);
    }

    [Fact]
    public void Going_back_past_the_head_opens_again_and_gives_the_same_bytes()
    {
        var d = Data(50_000);
        using var s = Over(d);
        var buf = new byte[2000];
        s.Position = 40_000;
        s.ReadExactly(buf);
        s.Position = 20_000;
        s.ReadExactly(buf);
        Assert.Equal(d.AsSpan(20_000, 2000).ToArray(), buf);
        Assert.Equal(2, s.Openings);
        Assert.True(_opened[0].Disposed);   // the old opening was closed
    }

    [Fact]
    public void A_new_opening_that_gives_other_bytes_is_damaged()
    {
        var first = Data(50_000, seed: 1);
        var second = Data(50_000, seed: 2);
        int opened = 0;
        using var s = new PackageIsoStream(() => new ForwardSource(opened++ == 0 ? first : second), 50_000, null, null, default, 8192);
        s.Position = 40_000;
        s.ReadExactly(new byte[100]);
        s.Position = 20_000;
        var e = Assert.Throws<PackageException>(() => s.ReadExactly(new byte[100]));
        Assert.Equal(PackageProblem.Damaged, e.Problem);
    }

    [Fact]
    public void Random_seeks_give_the_same_bytes()
    {
        var d = Data(100_000);
        using var s = Over(d, crc: CrcOf(d));
        var rnd = new Random(77);
        for (int i = 0; i < 150; i++)
        {
            int pos = rnd.Next(d.Length);
            int len = rnd.Next(1, 7000);
            s.Position = pos;
            var buf = new byte[len];
            int got = s.ReadAtLeast(buf, len, throwOnEndOfStream: false);
            Assert.Equal(Math.Min(len, d.Length - pos), got);
            Assert.True(d.AsSpan(pos, got).SequenceEqual(buf.AsSpan(0, got)), $"posição {pos}");
        }
    }

    [Fact]
    public void A_full_read_with_a_wrong_crc_fails_before_the_end_is_reported()
    {
        var d = Data(30_000);
        using var s = Over(d, crc: CrcOf(d) ^ 1);
        var buf = new byte[4096];
        long done = 0;
        var e = Assert.Throws<PackageException>(() =>
        {
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0) done += n;
        });
        Assert.Equal(PackageProblem.Damaged, e.Problem);
        Assert.True(done < d.Length, "o último trecho não pode sair antes da conferência");
    }

    [Fact]
    public void A_partial_read_does_not_check_the_crc()
    {
        var d = Data(30_000);
        using var s = Over(d, crc: 12345);
        var buf = new byte[29_000];
        s.ReadExactly(buf);
        Assert.Equal(d.AsSpan(0, 29_000).ToArray(), buf);
    }

    [Fact]
    public void No_crc_means_no_check()
    {
        var d = Data(30_000);
        using var s = Over(d, crc: null);
        Assert.Equal(d, ReadAll(s));
    }

    [Fact]
    public void Data_shorter_than_declared_fails()
    {
        var d = Data(30_000);
        using var s = Over(d, length: 30_720);
        var e = Assert.Throws<PackageException>(() => ReadAll(s));
        Assert.Equal(PackageProblem.Damaged, e.Problem);
    }

    [Fact]
    public void Data_longer_than_declared_fails_without_reading_more_than_one_byte_beyond()
    {
        var d = Data(40_000);
        using var s = Over(d, length: 30_000);
        var e = Assert.Throws<PackageException>(() => ReadAll(s));
        Assert.Equal(PackageProblem.Damaged, e.Problem);
        Assert.True(_opened.Max(o => o.Delivered) <= 30_001, $"leu {_opened.Max(o => o.Delivered)}");
    }

    [Fact]
    public void Skipping_to_the_end_with_more_data_fails_too()
    {
        var d = Data(40_000);
        using var s = Over(d, length: 30_000);
        s.Position = 29_990;
        Assert.Throws<PackageException>(() => s.ReadExactly(new byte[10]));
    }

    [Fact]
    public void Cancelling_stops_a_long_skip()
    {
        var d = Data(5 * 1024 * 1024);
        using var cts = new CancellationTokenSource();
        using var s = Over(d, ct: cts.Token, afterRead: pos => { if (pos >= 1024 * 1024) cts.Cancel(); });
        s.Position = d.Length - 10;
        Assert.ThrowsAny<OperationCanceledException>(() => s.ReadExactly(new byte[10]));
        Assert.True(_opened[0].Delivered < 3 * 1024 * 1024, $"leu {_opened[0].Delivered}");
    }

    [Fact]
    public void Dispose_closes_the_entry_and_the_package()
    {
        var d = Data(20_000);
        var owner = new Owner();
        var s = Over(d, owner: owner);
        s.ReadExactly(new byte[100]);
        s.Dispose();
        Assert.True(owner.Disposed);
        Assert.All(_opened, o => Assert.True(o.Disposed));
    }

    [Fact]
    public async Task ReadAsync_uses_the_synchronous_read()
    {
        var d = Data(20_000);
        using var s = Over(d);
        var buf = new byte[20_000];
        int done = 0;
        while (done < buf.Length) done += await s.ReadAsync(buf.AsMemory(done));
        Assert.Equal(d, buf);
        var arr = new byte[10];
        s.Position = 0;
        Assert.Equal(10, await s.ReadAsync(arr, 0, 10));
    }

    [Fact]
    public async Task ReadAsync_sees_a_cancelled_token()
    {
        using var s = Over(Data(100));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await s.ReadExactlyAsync(new byte[10].AsMemory(), cts.Token));
    }

    [Fact]
    public void It_is_a_read_only_seekable_stream_of_the_declared_length()
    {
        using var s = Over(Data(4096));
        Assert.True(s.CanRead);
        Assert.True(s.CanSeek);
        Assert.False(s.CanWrite);
        Assert.Equal(4096, s.Length);
        Assert.Equal(4000, s.Seek(-96, SeekOrigin.End));
        Assert.Throws<NotSupportedException>(() => s.Write(new byte[1], 0, 1));
    }

    [Fact]
    public void Every_problem_has_its_text()
    {
        Assert.Equal("Este pacote tem 2 ISOs, e o PS2 Kit só lê pacote com uma. Extraia o pacote numa pasta e escolha a pasta.",
            PackageException.Of(PackageProblem.SeveralIsos, 2).Message);
        foreach (var p in Enum.GetValues<PackageProblem>())
        {
            var e = PackageException.Of(p, 3);
            Assert.Equal(p, e.Problem);
            Assert.False(string.IsNullOrWhiteSpace(e.Message));
            Assert.DoesNotContain("{0}", e.Message);
        }
    }
}
