using System.Collections.Concurrent;
using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Copy;

/// <summary>
/// A copy started from the screen thread opens and reads its source elsewhere: a package reads synchronously (a solid .7z
/// may decompress for minutes before the first byte), and the window must not freeze. Checked by thread, not by time.
/// </summary>
public sealed class CopyThreadTests : IDisposable
{
    private const long Gib = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-copythread-" + Guid.NewGuid().ToString("N"));

    public CopyThreadTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>A thread with its own synchronization context, like the WPF one: continuations come back to it.</summary>
    private sealed class ScreenThread : IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _queue = new();
        private readonly Thread _thread;

        public ScreenThread()
        {
            _thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new Context(this));
                foreach (var (work, state) in _queue.GetConsumingEnumerable()) work(state);
            }) { IsBackground = true };
            _thread.Start();
        }

        public int Id => _thread.ManagedThreadId;

        public Task<T> Run<T>(Func<Task<T>> start)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Add((async _ =>
            {
                try { done.SetResult(await start()); }
                catch (Exception e) { done.SetException(e); }
            }, null));
            return done.Task;
        }

        public void Dispose() => _queue.CompleteAdding();

        private sealed class Context(ScreenThread owner) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object? state) => owner._queue.Add((d, state));
            public override SynchronizationContext CreateCopy() => this;
        }
    }

    /// <summary>A source that reads synchronously even when asked to read asynchronously, as a package does; records threads.</summary>
    private sealed class SyncSource(Stream inner, ConcurrentBag<int> threads) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            threads.Add(Environment.CurrentManagedThreadId);
            return inner.Read(buffer);
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => new(Read(buffer.Span));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(Read(buffer, offset, count));
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    private DiscInfo Game()
    {
        var data = new byte[9 * 1024 * 1024]; // more than two copy chunks of 4 MiB
        new Random(5).NextBytes(data);
        var cnf = Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\SLUS_203.12;1\r\nVER = 1.00\r\n");
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).AddRootFile("SLUS_203.12", new byte[16])
            .AddRootFile("DATA.BIN", data).Build(Path.Combine(_dir, "jogo.iso"));
        return DiscInspector.Inspect(iso);
    }

    [Theory]
    [InlineData(CopyMode.WholeIso, TargetFileSystem.ExFat)]
    [InlineData(CopyMode.Ul, TargetFileSystem.Fat32)]
    [InlineData(CopyMode.Zso, TargetFileSystem.ExFat)]
    public async Task The_source_is_opened_and_read_off_the_screen_thread(CopyMode mode, TargetFileSystem fs)
    {
        var disc = Game();
        var drive = Path.Combine(_dir, "drive-" + mode);
        Directory.CreateDirectory(drive);
        var opens = new ConcurrentBag<int>();
        var reads = new ConcurrentBag<int>();
        var copier = new GameCopier
        {
            OpenSource = path =>
            {
                opens.Add(Environment.CurrentManagedThreadId);
                return new SyncSource(GameSource.OpenIso(path), reads);
            },
        };

        using var screen = new ScreenThread();
        await screen.Run(() => copier.CopyAsync(disc, "Jogo", new DriveTarget(drive, fs, 10 * Gib), mode, null, CancellationToken.None));

        Assert.NotEmpty(opens);
        Assert.NotEmpty(reads);
        Assert.DoesNotContain(screen.Id, opens);
        Assert.DoesNotContain(screen.Id, reads);
    }

    [Fact]
    public async Task Progress_and_cancel_still_work_from_the_screen_thread()
    {
        var disc = Game();
        var drive = Path.Combine(_dir, "drive-cancel");
        Directory.CreateDirectory(drive);
        using var cts = new CancellationTokenSource();
        var seen = new List<long>();
        var progress = new SyncProgress(p =>
        {
            seen.Add(p.BytesDone);
            cts.Cancel(); // after the first chunk: in the middle of the copy
        });

        using var screen = new ScreenThread();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => screen.Run(() =>
            new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(drive, TargetFileSystem.ExFat, 10 * Gib),
                CopyMode.WholeIso, progress, cts.Token)));

        Assert.NotEmpty(seen);
        Assert.True(seen[0] < disc.SizeBytes);
        Assert.Empty(Directory.GetFiles(drive, "*", SearchOption.AllDirectories));
    }

    private sealed class SyncProgress(Action<CopyProgress> report) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) => report(value);
    }
}
