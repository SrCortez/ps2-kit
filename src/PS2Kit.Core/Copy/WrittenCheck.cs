using System.Diagnostics;
using System.Security.Cryptography;
using PS2Kit.Core.Capacity;

namespace PS2Kit.Core.Copy;

/// <summary>
/// The drive did not keep what was written: read back from the device, the file is not the one that was sent. Seen on a
/// real stick (26/12/2026): a game copied without any error had 2 MB of blank bytes and froze on the console.
/// </summary>
public sealed class WriteNotKeptException() : IOException(Text)
{
    public static string Text => Texts.WriteNotKeptException_Text;
}

/// <summary>
/// Reads a file just written straight from the device (never from the Windows cache, which would answer with the bytes
/// that were sent) and compares its SHA-256 with the one of what was written.
/// </summary>
internal static class WrittenCheck
{
    private const int BufferSize = 4 * 1024 * 1024;
    private const long ReportEveryMs = 100;

    /// <summary>Test seam: opens the written file in place of the uncached read (flows with the async call).</summary>
    internal static readonly AsyncLocal<Func<string, Stream>?> OpenForTest = new();

    public static Task VerifyAsync(string path, string sha256, IProgress<CopyProgress>? progress, CancellationToken ct) =>
        VerifyAsync([(path, sha256)], progress, ct);

    /// <summary>
    /// Checks every file, in order, as one job for the progress (stage "Conferindo o que foi gravado"). Throws
    /// <see cref="WriteNotKeptException"/> at the first file that differs; the caller deletes what it created.
    /// </summary>
    public static Task VerifyAsync(IReadOnlyList<(string Path, string Sha256)> files, IProgress<CopyProgress>? progress,
        CancellationToken ct)
    {
        var open = OpenForTest.Value ?? OpenUncached;
        return Task.Run(() =>
        {
            long total = 0;
            foreach (var (path, _) in files) total += new FileInfo(path).Length;
            var clock = Stopwatch.StartNew();
            long lastMs = -ReportEveryMs, done = 0;
            var buffer = new byte[BufferSize];
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var (path, expected) in files)
            {
                using (var file = open(path))
                {
                    int got;
                    while ((got = file.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        hash.AppendData(buffer, 0, got);
                        done += got;
                        var ms = clock.ElapsedMilliseconds;
                        if (ms - lastMs >= ReportEveryMs || done == total)
                        {
                            lastMs = ms;
                            var s = clock.Elapsed.TotalSeconds;
                            progress?.Report(new CopyProgress(done, total, s > 0 ? done / s : 0, Texts.WrittenCheck_Stage));
                        }
                    }
                }
                if (!string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), expected, StringComparison.OrdinalIgnoreCase))
                    throw new WriteNotKeptException();
            }
        }, ct);
    }

    /// <summary>Straight from the device; where the file system refuses that kind of read, an ordinary one.</summary>
    private static Stream OpenUncached(string path)
    {
        try { return new UncachedReadStream(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
        }
    }
}
