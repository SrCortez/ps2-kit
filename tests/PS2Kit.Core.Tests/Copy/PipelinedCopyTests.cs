using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Tests.Copy;

public sealed class PipelinedCopyTests
{
    private static byte[] Data(int size)
    {
        var data = new byte[size];
        new Random(size).NextBytes(data);
        return data;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(56)]
    public async Task Copies_every_byte_in_order_and_shows_each_chunk_once(int size)
    {
        var data = Data(size);
        var dst = new MemoryStream();
        var seen = new MemoryStream();
        long written = 0;

        var total = await PipelinedCopy.CopyAsync(new MemoryStream(data), dst, 16,
            (buf, n) => seen.Write(buf, 0, n), n => written += n, CancellationToken.None);

        Assert.Equal(size, total);
        Assert.Equal(size, written);
        Assert.Equal(data, dst.ToArray());
        Assert.Equal(data, seen.ToArray());
    }

    [Fact]
    public async Task Short_reads_still_copy_everything()
    {
        var data = Data(100);
        var dst = new MemoryStream();

        await PipelinedCopy.CopyAsync(new ShortReadStream(data, 7), dst, 16, null, null, CancellationToken.None);

        Assert.Equal(data, dst.ToArray());
    }

    [Fact]
    public async Task Reads_the_next_chunk_while_the_previous_one_is_being_written()
    {
        // The first write only finishes after the second read has started: a copy that waits for each write before
        // reading again never gets there.
        var secondRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var src = new SignallingReadStream(Data(48), secondRead);
        var dst = new WaitingWriteStream(secondRead.Task);

        var copy = PipelinedCopy.CopyAsync(src, dst, 16, null, null, CancellationToken.None);
        var finished = await Task.WhenAny(copy, Task.Delay(TimeSpan.FromSeconds(5)));

        Assert.Same(copy, finished);
        Assert.Equal(48, await copy);
    }

    [Fact]
    public async Task A_write_error_reaches_the_caller()
    {
        var dst = new FailingWriteStream();

        await Assert.ThrowsAsync<IOException>(() =>
            PipelinedCopy.CopyAsync(new MemoryStream(Data(64)), dst, 16, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task Cancelling_stops_the_copy()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PipelinedCopy.CopyAsync(new MemoryStream(Data(64)), new MemoryStream(), 16, null, null, cts.Token));
    }

    private sealed class ShortReadStream(byte[] data, int most) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            base.ReadAsync(buffer[..Math.Min(most, buffer.Length)], ct);
    }

    private sealed class SignallingReadStream(byte[] data, TaskCompletionSource secondRead) : MemoryStream(data)
    {
        private int _reads;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (++_reads == 2) secondRead.TrySetResult();
            return base.ReadAsync(buffer, ct);
        }
    }

    private sealed class WaitingWriteStream(Task gate) : MemoryStream
    {
        private bool _first = true;

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            if (_first)
            {
                _first = false;
                await gate.WaitAsync(ct);
            }
            await base.WriteAsync(buffer, ct);
        }
    }

    private sealed class FailingWriteStream : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
            ValueTask.FromException(new IOException("disco cheio"));
    }
}
