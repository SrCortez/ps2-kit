using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace PS2Kit.Core.Disks;

/// <summary>
/// The same disks, with a limit of time. A Windows reading that hangs cannot be stopped, so there is never more than one:
/// the next calls wait for it, up to the same limit. Each call that gets its turn reads again; nothing is remembered.
/// </summary>
/// <param name="patience">For the whole call, the wait for the previous one included.</param>
public sealed class OneReadingCatalog(IDiskCatalog inner, TimeSpan patience) : IDiskCatalog
{
    private readonly SemaphoreSlim _reading = new(1);

    /// <exception cref="IOException">Also when Windows did not answer in time.</exception>
    public IReadOnlyList<DiskInfo> List()
    {
        var clock = Stopwatch.StartNew();
        if (!_reading.Wait(patience)) throw TooLate();
        // The error is a value: a reading nobody waits for any more must not become an unobserved exception.
        var reading = Task.Factory.StartNew<(IReadOnlyList<DiskInfo>? Disks, Exception? Error)>(() =>
        {
            try
            {
                return (inner.List(), null);
            }
            catch (Exception e)
            {
                return (null, e);
            }
            finally
            {
                _reading.Release();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var left = patience - clock.Elapsed;
        if (!reading.Wait(left > TimeSpan.Zero ? left : TimeSpan.Zero)) throw TooLate();
        var (disks, error) = reading.Result;
        if (error is not null) ExceptionDispatchInfo.Throw(error);
        return disks!;
    }

    private static IOException TooLate() =>
        new("O Windows demorou demais para listar os discos. Espere um pouco e tente de novo. Se repetir, reinicie o computador.");
}
