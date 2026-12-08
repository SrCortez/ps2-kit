using System.Diagnostics;

namespace PS2Kit.Core.Capacity;

public enum CapacityStage { Writing, Reading, Cleaning }

/// <summary>Why the write phase ended.</summary>
public enum WriteStop
{
    /// <summary>Everything planned was written.</summary>
    Completed,

    /// <summary>The space ran out near the end, which is normal.</summary>
    DiskFull,

    /// <summary>The drive failed to write. Say "falha ao gravar, tente outra porta", not "capacidade real".</summary>
    WriteError,

    /// <summary>The test was cancelled before the write phase ended.</summary>
    Cancelled,
}

public sealed record CapacityProgress(CapacityStage Stage, long BytesDone, long BytesTotal, double BytesPerSecond);

/// <summary>
/// Result of the test. <b>The screen must look at <paramref name="Cancelled"/> first</b>: a cancelled test has
/// <paramref name="Genuine"/> false, but that says nothing about the drive.
/// </summary>
/// <param name="Genuine">Every tested block came back right, the write phase was complete and it covered the minimum
/// part of the volume (see <see cref="CapacityTester"/>). False means counterfeit
/// <i>or</i> defective: the test cannot tell one from the other.</param>
/// <param name="GoodBytes">Bytes confirmed right. In a counterfeit this is an <b>approximate</b> estimate of the real
/// capacity: it is counted in 1 MiB blocks, does not include the space taken by the file system, and is too low when
/// reading stopped early because of errors in a row.</param>
/// <param name="TestedBytes">Bytes the test tried to write, including the block whose write failed and what was not
/// read because reading stopped early (both count as bad). When cancelled, only what was read back so far.</param>
public sealed record CapacityResult(bool Genuine, long GoodBytes, long TestedBytes, bool Cancelled)
{
    /// <summary>Why the test files could not be deleted; null when nothing was left behind.</summary>
    public string? CleanupError { get; init; }

    /// <summary>Why writing stopped. With <see cref="WriteStop.WriteError"/>, <see cref="GoodBytes"/> is only what was
    /// written before the failure, not an estimate of the real capacity.</summary>
    public WriteStop WriteStop { get; init; }
}

/// <summary>
/// Finds drives that announce more space than they have. Fills the free space with data that depends on the position,
/// and only then reads everything back without the Windows cache. Only for empty drives: in a counterfeit, writing past
/// the real capacity destroys what is already there.
/// <para>Limit: the files are flushed to the device (FlushFileBuffers), closed and read with
/// <c>FILE_FLAG_NO_BUFFERING</c>, which is as far as a program without administrator rights can go. The cache in the
/// drive's own controller cannot be bypassed; writing everything before reading makes it irrelevant in practice, as it
/// is far smaller than the drive.</para>
/// <para>Minimum coverage: a counterfeit passes if only its real part is tested, so before writing the free space must
/// be at least 95% of the volume. Drives under 320 MiB get an allowance instead: 16 MiB may be taken by the file system.
/// What is tested must be that same minimum less the margin left free (16 MiB) and the rounding to 1 MiB, and never less
/// than half of the volume. "Volume" is the partition: space outside it is not tested.</para>
/// </summary>
public sealed class CapacityTester
{
    private const int BlockBytes = TestPattern.BlockBytes;
    private const long DefaultFileBytes = 1024L * 1024 * 1024;

    /// <summary>Left free because the file system still has to grow its own structures.</summary>
    private const long DefaultMarginBytes = 16L * 1024 * 1024;

    /// <summary>What the file system may take from a small drive, where 5% is too little for it.</summary>
    private const long FileSystemAllowanceBytes = 16L * 1024 * 1024;

    /// <summary>Flushing often keeps the progress honest and a cancel quick on slow drives.</summary>
    private const int BlocksPerFlush = 16;

    /// <summary>Each failed read can take many seconds, so a long run of them ends the reading.</summary>
    internal const int MaxConsecutiveReadErrors = 16;

    private const string CleanupErrorKey = "PS2Kit.CleanupError";

    private readonly ITestStore _store;
    private readonly int _blocksPerFile;
    private readonly long _marginBytes;
    private readonly Func<IDisposable> _keepAwake;

    public CapacityTester(ITestStore store) : this(store, DefaultFileBytes, DefaultMarginBytes) { }

    /// <param name="keepAwake">Started and disposed by the thread that runs the test; replaced only by tests.</param>
    internal CapacityTester(ITestStore store, long fileBytes, long marginBytes, Func<IDisposable>? keepAwake = null)
    {
        _keepAwake = keepAwake ?? KeepAwake.Start;
        _store = store;
        _blocksPerFile = (int)(fileBytes / BlockBytes);
        _marginBytes = marginBytes;
    }

    /// <summary>Why the cleanup after a failed test also failed; null when it worked.</summary>
    public static string? GetCleanupError(Exception error) => error.Data[CleanupErrorKey] as string;

    /// <summary>
    /// Runs the test on a background thread. Cancelling returns a result with <see cref="CapacityResult.Cancelled"/>,
    /// it does not throw.
    /// </summary>
    /// <exception cref="InvalidOperationException">The drive has files or too little free space; nothing was written.</exception>
    /// <exception cref="IOException">The test ended without a verdict (drive pulled out, for example). Whether the test
    /// files were deleted is in <see cref="GetCleanupError"/>.</exception>
    public Task<CapacityResult> RunAsync(IProgress<CapacityProgress>? p, CancellationToken ct) =>
        Task.Run(() => Run(p, ct), CancellationToken.None);

    private sealed class Counts
    {
        public long Planned, Attempted, Written, Read, Good;
        public long MinimumBytes;
        public uint? Serial;
        public WriteStop Stop = WriteStop.Cancelled;   // until the write phase ends some other way
    }

    private CapacityResult Run(IProgress<CapacityProgress>? p, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return new CapacityResult(false, 0, 0, true) { WriteStop = WriteStop.Cancelled };
        using var awake = _keepAwake(); // everything below runs on this one thread, the cleanup included
        RefuseUserFiles();

        var counts = new Counts();
        CapacityResult result;
        try
        {
            result = Test(counts, p, ct);
        }
        catch (Exception e)
        {
            // Asked before the cleanup, which can change the state of the drive.
            var error = e is IOException or UnauthorizedAccessException ? NoVerdict(e) : e;
            if (Clean(counts, p) is { } failure) error.Data[CleanupErrorKey] = failure;
            if (ReferenceEquals(error, e)) throw;
            throw error;
        }
        return result with { CleanupError = Clean(counts, p) };
    }

    private void RefuseUserFiles()
    {
        if (_store.HasUserFiles)
            throw new InvalidOperationException(
                "O teste de capacidade só pode ser feito em pendrive vazio, e este tem arquivos (ou pastas que não consegui ler). " +
                "Nada foi gravado, e nenhum arquivo seu foi apagado. " +
                "O que fazer: copie o que for importante para o computador, formate o pendrive e faça o teste de novo.");
    }

    /// <summary>Everything that must hold before the first write.</summary>
    private void Prepare(Counts c)
    {
        _store.DeleteAll();   // what an interrupted run left behind

        // Without the serial number there is no way to notice another drive on the same letter in the middle of the test.
        c.Serial = _store.VolumeSerial ?? throw new InvalidOperationException(
            "Não consegui identificar o pendrive (número de série do volume), então o teste não começou. Nada foi gravado. " +
            "O que fazer: desconecte e conecte o pendrive; se continuar, formate o pendrive e repita o teste.");

        long total = _store.TotalBytes;
        if (total <= 0)
            throw new InvalidOperationException(
                "Não consegui saber o tamanho total do pendrive, então o teste não começou. Nada foi gravado. " +
                "O que fazer: formate o pendrive e repita o teste.");

        long free = _store.FreeBytes;
        long minimumFree = Math.Min(total - total / 20, total - FileSystemAllowanceBytes);
        c.MinimumBytes = Math.Max(total / 2, minimumFree - _marginBytes - BlockBytes);
        c.Planned = (free - _marginBytes) / BlockBytes;
        if (free < minimumFree || c.Planned <= 0 || c.Planned * BlockBytes < c.MinimumBytes)
            throw new InvalidOperationException(
                "O pendrive tem pouco espaço livre para um teste confiável: é preciso que ele esteja praticamente todo livre, " +
                "senão um pendrive ruim poderia passar por bom. Nada foi gravado. " +
                "O que fazer: formate o pendrive e repita o teste. " +
                $"Detalhes técnicos: {free} bytes livres de {total}.");

        RefuseUserFiles();   // again, now with the drive identified and right before writing
    }

    private CapacityResult Test(Counts c, IProgress<CapacityProgress>? p, CancellationToken ct)
    {
        Prepare(c);
        try
        {
            Span<byte> seedBytes = stackalloc byte[sizeof(ulong)];
            System.Security.Cryptography.RandomNumberGenerator.Fill(seedBytes);
            ulong seed = BitConverter.ToUInt64(seedBytes);
            var expected = new byte[BlockBytes];

            Write(c, seed, expected, new Meter(p, CapacityStage.Writing, c.Planned), ct);
            Read(c, seed, expected, new Meter(p, CapacityStage.Reading, c.Written), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new CapacityResult(false, c.Good * BlockBytes, c.Read * BlockBytes, true) { WriteStop = c.Stop };
        }
        bool genuine = c.Stop is WriteStop.Completed or WriteStop.DiskFull
            && c.Good == c.Attempted && c.Attempted * BlockBytes >= c.MinimumBytes;
        return new CapacityResult(genuine, c.Good * BlockBytes, c.Attempted * BlockBytes, false) { WriteStop = c.Stop };
    }

    private void Write(Counts c, ulong seed, byte[] block, Meter meter, CancellationToken ct)
    {
        try
        {
            for (int file = 0; c.Stop != WriteStop.DiskFull && c.Written < c.Planned; file++)
            {
                ct.ThrowIfCancellationRequested();
                RequireSameVolume(c);
                Stream stream;
                try
                {
                    stream = _store.Create(TestFileName.For(file));
                }
                catch (IOException e) when (IsEndOfSpace(e, c))
                {
                    c.Stop = WriteStop.DiskFull;   // the earlier files were already flushed
                    break;
                }
                using (stream)
                {
                    try
                    {
                        for (int i = 0; i < _blocksPerFile && c.Written < c.Planned; i++)
                        {
                            ct.ThrowIfCancellationRequested();
                            TestPattern.Fill(block, seed, c.Written);
                            c.Attempted = c.Written + 1;
                            stream.Write(block);
                            c.Written++;
                            if (c.Written % BlocksPerFlush == 0) FlushToDevice(stream);
                            meter.Report(c.Written);
                        }
                    }
                    catch (IOException e) when (IsEndOfSpace(e, c))
                    {
                        c.Attempted = c.Written;
                        c.Stop = WriteStop.DiskFull;
                    }
                    FlushToDevice(stream);
                }
            }
            if (c.Stop != WriteStop.DiskFull) c.Stop = WriteStop.Completed;
        }
        catch (IOException e) when (c.Stop == WriteStop.DiskFull ? IsBadBlock(e) : IsMediaError(e) && !IsGone(e))
        {
            // The drive refuses data it announced room for (or the last flush after the disk filled up failed).
            // What was written is still read back, to measure it.
            c.Stop = WriteStop.WriteError;
        }
        meter.Report(c.Written, force: true);
    }

    /// <summary>Disk full, close enough to the plan and with the minimum coverage already written.</summary>
    private static bool IsEndOfSpace(IOException e, Counts c) =>
        IsDiskFull(e) && c.Written * 100 >= c.Planned * 95 && c.Written * BlockBytes >= c.MinimumBytes;

    private sealed class VolumeChangedException(string message) : IOException(message);

    /// <summary>Another drive on the same letter would be filled, or would look like a bad one.</summary>
    private void RequireSameVolume(Counts c)
    {
        var now = _store.VolumeSerial;
        if (now != c.Serial)
            throw new VolumeChangedException($"Número de série do volume: {c.Serial:X8} no início, {now?.ToString("X8") ?? "ilegível"} agora.");
    }

    private static void FlushToDevice(Stream stream)
    {
        if (stream is FileStream file) file.Flush(flushToDisk: true);
        else stream.Flush();
    }

    private void Read(Counts c, ulong seed, byte[] expected, Meter meter, CancellationToken ct)
    {
        var actual = new byte[BlockBytes];
        int errorsInARow = 0;
        IOException? lastError = null;

        for (int file = 0; c.Read < c.Written && errorsInARow < MaxConsecutiveReadErrors; file++)
        {
            ct.ThrowIfCancellationRequested();
            long first = (long)file * _blocksPerFile;
            long end = Math.Min(first + _blocksPerFile, c.Written);
            Stream? stream = null;
            try
            {
                stream = _store.OpenUncached(TestFileName.For(file));
            }
            catch (IOException e) when (IsBadBlock(e))
            {
                lastError = e;
            }
            // After opening, so that it speaks of the same drive as the open file (or as the failure to open it).
            try
            {
                RequireSameVolume(c);
            }
            catch
            {
                stream?.Dispose();
                throw;
            }
            if (stream is null)
            {
                errorsInARow++;
                c.Read = end;
                meter.Report(c.Read);
                continue;
            }
            using (stream)
            {
                while (c.Read < end && errorsInARow < MaxConsecutiveReadErrors)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        stream.Position = (c.Read - first) * BlockBytes;
                        int got = stream.ReadAtLeast(actual, BlockBytes, throwOnEndOfStream: false);
                        errorsInARow = 0;
                        TestPattern.Fill(expected, seed, c.Read);
                        if (got == BlockBytes && actual.AsSpan().SequenceEqual(expected)) c.Good++;
                    }
                    catch (IOException e) when (IsBadBlock(e))
                    {
                        lastError = e;
                        errorsInARow++;
                    }
                    c.Read++;
                    meter.Report(c.Read);
                }
            }
        }
        // A drive pulled out during the last reads may take a moment to disappear.
        if (lastError is not null)
        {
            if (IsGone(lastError)) throw lastError;
            RequireSameVolume(c);
        }
        meter.Report(c.Read, force: true);
    }

    private string? Clean(Counts c, IProgress<CapacityProgress>? p)
    {
        try
        {
            try { p?.Report(new CapacityProgress(CapacityStage.Cleaning, 0, c.Written * BlockBytes, 0)); }
            finally
            {
                // A drive that took the place of the tested one is not touched: the test files are not there.
                // An unreadable serial does not stop the attempt, which throws by itself if the drive is gone.
                if (c.Serial is not null && _store.VolumeSerial is not null) RequireSameVolume(c);
                _store.DeleteAll();
            }
            p?.Report(new CapacityProgress(CapacityStage.Cleaning, c.Written * BlockBytes, c.Written * BlockBytes, 0));
            return null;
        }
        catch (Exception e)
        {
            return "Não consegui apagar os arquivos do teste (pasta _teste_ps2kit no pendrive). " +
                   "O que fazer: conecte o pendrive e repita o teste, que apaga essas sobras, ou apague a pasta pelo " +
                   $"Explorador de Arquivos. Detalhes técnicos: {e.Message}";
        }
    }

    // ---- What each error says about the drive ----

    private static int Win32Code(Exception e) => (e.HResult & 0xFFFF0000) == 0x80070000 ? e.HResult & 0xFFFF : 0;

    private static bool IsDiskFull(Exception e) => Win32Code(e) is 39 or 112;

    /// <summary>CRC, sector not found, write/read fault, general failure, timeout, hardware, I/O device, corrupt file/disk.</summary>
    private static bool IsMediaError(Exception e) =>
        Win32Code(e) is 23 or 27 or 29 or 30 or 31 or 121 or 483 or 1117 or 1392 or 1393;

    /// <summary>
    /// An error that is the drive's fault. Access denied, write protection and files held by another program are not,
    /// and neither is a drive that is no longer there.
    /// </summary>
    private bool IsBadBlock(IOException e) => Win32Code(e) is not (5 or 19 or 32 or 33 or 1224) && !IsGone(e);

    /// <summary>
    /// Drive pulled out or swapped. Windows often says so only with a generic error, so the free space is asked too.
    /// </summary>
    private bool IsGone(Exception e)
    {
        // Not ready, wrong disk, device does not exist, no such device, unrecognized volume, volume changed outside,
        // media changed, no media, not connected, removed.
        if (e is DriveNotFoundException ||
            Win32Code(e) is 21 or 34 or 55 or 433 or 1005 or 1006 or 1110 or 1112 or 1167 or 1617) return true;
        try
        {
            _ = _store.FreeBytes;
            return false;
        }
        catch (Exception probe) when (probe is IOException or UnauthorizedAccessException)
        {
            return !IsMediaError(probe);
        }
    }

    private IOException NoVerdict(Exception e)
    {
        var (what, action) = IsDiskFull(e)
            ? ("o espaço livre acabou antes da hora", "feche outros programas que usem o pendrive, formate-o e faça o teste de novo.")
            : e is VolumeChangedException
                ? ("o pendrive foi trocado ou deixou de ser identificado durante o teste", "conecte só o pendrive que quer testar e repita o teste.")
            : Win32Code(e) is 1005 or 1006
                ? ("o Windows deixou de reconhecer o pendrive", "desconecte e conecte o pendrive; se o Windows pedir, formate-o, e repita o teste.")
            : IsGone(e)
                ? ("o pendrive foi desconectado ou parou de responder", "conecte o pendrive de novo, de preferência em outra porta USB, e repita o teste.")
                : ("o Windows não deixou continuar", "feche outros programas que usem o pendrive, veja se ele não está protegido contra gravação e repita o teste.");
        return new IOException(
            $"O teste terminou sem veredito: {what}. " +
            "Isso não diz se o pendrive é bom ou ruim. O computador não foi afetado, e no pendrive o PS2 Kit só mexeu nos arquivos do próprio teste. " +
            $"O que fazer: {action} Detalhes técnicos: {e.Message} (0x{e.HResult:X8})", e);
    }

    /// <summary>Reports at most four times a second, with the speed since the last report.</summary>
    private sealed class Meter(IProgress<CapacityProgress>? progress, CapacityStage stage, long totalBlocks)
    {
        private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
        private long _lastTime = Stopwatch.GetTimestamp();
        private long _lastBlocks;
        private double _speed;

        public void Report(long blocks, bool force = false)
        {
            if (progress is null) return;
            var elapsed = Stopwatch.GetElapsedTime(_lastTime);
            if (elapsed < Interval && !force) return;
            if (elapsed >= Interval || _speed == 0)
                _speed = (blocks - _lastBlocks) * (double)BlockBytes / Math.Max(elapsed.TotalSeconds, 1e-6);
            _lastTime = Stopwatch.GetTimestamp();
            _lastBlocks = blocks;
            progress.Report(new CapacityProgress(stage, blocks * BlockBytes, totalBlocks * BlockBytes, _speed));
        }
    }
}
