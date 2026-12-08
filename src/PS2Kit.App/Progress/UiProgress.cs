namespace PS2Kit.App.Progress;

/// <summary>
/// <see cref="IProgress{T}"/> that hands every report to the thread that made it (the screen thread), one at a time and in the
/// order they were made. Without a synchronization context it runs the callback at once. Unlike <c>Progress&lt;T&gt;</c> it
/// never falls back to the thread pool. Reports queue up and a single posted drain delivers them, so a context that runs its
/// posts on several threads (the one xUnit gives async tests does) can neither reorder nor overlap them.
/// </summary>
public sealed class UiProgress<T>(Action<T> show) : IProgress<T>
{
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly Queue<T> _pending = new();
    private bool _draining;

    public void Report(T value)
    {
        if (_ui is null)
        {
            show(value);
            return;
        }
        lock (_pending)
        {
            _pending.Enqueue(value);
            if (_draining) return;
            _draining = true;
        }
        _ui.Post(_ => Drain(), null);
    }

    private void Drain()
    {
        while (true)
        {
            T next;
            lock (_pending)
            {
                if (_pending.Count == 0)
                {
                    _draining = false;
                    return;
                }
                next = _pending.Dequeue();
            }
            try
            {
                show(next);
            }
            catch
            {
                // A failing callback must not stop later reports from being delivered: post a new drain for them
                // (or release the handshake when none is left), then let the error reach the caller.
                bool more;
                lock (_pending)
                {
                    more = _pending.Count > 0;
                    if (!more) _draining = false;
                }
                if (more) _ui!.Post(_ => Drain(), null);
                throw;
            }
        }
    }
}
