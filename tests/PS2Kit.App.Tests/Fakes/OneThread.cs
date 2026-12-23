using System.Collections.Concurrent;

namespace PS2Kit.App.Tests.Fakes;

/// <summary>
/// Runs a test body the way the program runs a view model: every continuation on one thread, one at a time. Without it,
/// two readings the screen starts side by side (the ROMs of the PC and the stick) finish on different pool threads and
/// touch the same list at once, which the window never allows. Lighter than <see cref="Ui"/>: no dispatcher, no controls,
/// and the tests still run beside each other.
/// </summary>
internal static class OneThread
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    public static void Run(Func<Task> body)
    {
        var previous = SynchronizationContext.Current;
        using var pump = new Pump();
        SynchronizationContext.SetSynchronizationContext(pump);
        try
        {
            var task = body();
            task.ContinueWith(_ => pump.Complete(), TaskScheduler.Default);
            pump.Drain(Limit);
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class Pump : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly int _thread = Environment.CurrentManagedThreadId;

        public override void Post(SendOrPostCallback d, object? state)
        {
            try { _queue.Add((d, state)); }
            catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException)
            {
                ThreadPool.QueueUserWorkItem(_ => d(state));   // the body is over: nothing left to keep in order
            }
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (Environment.CurrentManagedThreadId == _thread) { d(state); return; }
            using var done = new ManualResetEventSlim();
            Post(_ => { try { d(state); } finally { done.Set(); } }, null);
            done.Wait();
        }

        public override SynchronizationContext CreateCopy() => this;

        public void Complete() => _queue.CompleteAdding();

        public void Drain(TimeSpan limit)
        {
            var until = DateTime.UtcNow + limit;
            while (!_queue.IsCompleted)
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) throw new TimeoutException("The test body did not finish in time.");
                if (_queue.TryTake(out var item, left)) item.Callback(item.State);
            }
        }

        public void Dispose() => _queue.Dispose();
    }
}
