namespace PS2Kit.Core.Copy;

/// <summary>
/// Copies a stream with two buffers: the next chunk is read while the previous one is written, so a slow source and a
/// slow destination wait for each other only once per chunk instead of adding up. The gain is largest when reading
/// and writing take similar times (a hard drive to a USB 3 drive); on a slow USB 2 stick the write is the limit.
/// </summary>
internal static class PipelinedCopy
{
    /// <summary>
    /// Copies <paramref name="src"/> to its end into <paramref name="dst"/> and returns the bytes copied.
    /// <paramref name="onRead"/> sees each chunk, in order, before it is written (for a running hash);
    /// <paramref name="onWritten"/> gets the size of each chunk once it is written (for progress).
    /// </summary>
    public static async Task<long> CopyAsync(Stream src, Stream dst, int bufferSize,
        Action<byte[], int>? onRead, Action<int>? onWritten, CancellationToken ct)
    {
        var current = new byte[bufferSize];
        var next = new byte[bufferSize];
        long total = 0;
        ct.ThrowIfCancellationRequested();
        int got = await src.ReadAsync(current.AsMemory(), ct).ConfigureAwait(false);
        while (got > 0)
        {
            ct.ThrowIfCancellationRequested();
            onRead?.Invoke(current, got);
            var write = dst.WriteAsync(current.AsMemory(0, got), ct).AsTask();
            var read = src.ReadAsync(next.AsMemory(), ct).AsTask();
            try { await write.ConfigureAwait(false); }
            catch
            {
                // The read must end before its buffer is dropped; its own error matters less than the write's.
                try { await read.ConfigureAwait(false); } catch { /* the write error is the one reported */ }
                throw;
            }
            total += got;
            onWritten?.Invoke(got);
            got = await read.ConfigureAwait(false);
            (current, next) = (next, current);
        }
        return total;
    }
}
