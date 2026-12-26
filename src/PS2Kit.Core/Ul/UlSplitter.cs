using System.Diagnostics;
using System.Security.Cryptography;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary>Splits an ISO into 1 GiB "ul" parts (and joins them back).</summary>
public sealed class UlSplitter
{
    public const long DefaultPartSize = 1_073_741_824;
    private const int BufferSize = 4 * 1024 * 1024;

    private readonly long _partSize;

    /// <summary>Opens the disc image of the source; <see cref="GameCopier"/> hands over its own (a test seam there).</summary>
    internal Func<string, Stream> OpenSource { get; init; } = path => GameSource.OpenIso(path);

    public UlSplitter() : this(DefaultPartSize) { }

    internal UlSplitter(long partSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(partSize, 1);
        _partSize = partSize;
    }

    /// <summary>
    /// Writes every part as <c>.part</c>; only after the last one is complete are they all renamed, and only then is
    /// the ul.cfg entry added. So a hard abort (process killed, drive pulled) leaves only <c>.part</c> files, which
    /// <see cref="GameCopier.CleanupPartials"/> removes. On cancel or error every file created by this run is deleted
    /// and ul.cfg is left untouched.
    /// </summary>
    public async Task<UlEntry> SplitAsync(DiscInfo disc, string title, string driveRoot,
        IProgress<CopyProgress> progress, CancellationToken ct)
    {
        progress ??= NullProgress.Instance;
        var name = GameFileName.ForUl(title, disc.Code);
        long total = disc.SizeBytes;
        if (total <= 0)
            throw new InvalidOperationException(Texts.UlSplitter_SplitAsync);
        long partCount = (total + _partSize - 1) / _partSize;
        if (partCount is < 1 or > 255)
            throw new InvalidOperationException(Texts.UlSplitter_SplitAsync2);
        var entry = new UlEntry(name, disc.Code, (byte)partCount, disc.Media);

        if (UlCfgFile.Contains(driveRoot, disc.Code))
            throw new InvalidOperationException(Texts.UlSplitter_SplitAsync3);
        for (int i = 0; i < partCount; i++)
            if (File.Exists(Path.Combine(driveRoot, entry.PartFileName(i))))
                throw new InvalidOperationException(Texts.UlSplitter_SplitAsync3);

        var created = new List<string>();   // every path this run may have created (.part or final)
        var buffer = new byte[BufferSize];
        var clock = Stopwatch.StartNew();
        long done = 0;
        var written = new List<(string Path, string Sha256)>();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using var src = OpenSource(disc.IsoPath);
            // Only disc.SizeBytes is read: a bigger image put in its place would be cut and registered as complete.
            if (src.Length != total) throw new SourceChangedException();
            for (int i = 0; i < partCount; i++)
            {
                var tmpPath = Path.Combine(driveRoot, entry.PartFileName(i)) + ".part";
                created.Add(tmpPath);
                long partLength = Math.Min(_partSize, total - (long)i * _partSize);
                await using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None,
                    BufferSize, FileOptions.Asynchronous))
                {
                    dst.SetLength(partLength);   // reserve the space up front: lets the file system pick a contiguous run
                    long left = partLength;
                    while (left > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        int want = (int)Math.Min(buffer.Length, left);
                        int got = await ReadFullyAsync(src, buffer, want, ct);
                        if (got < want)
                            throw new EndOfStreamException(Texts.UlSplitter_SplitAsync4);
                        hash.AppendData(buffer, 0, want);
                        await dst.WriteAsync(buffer.AsMemory(0, want), ct);
                        left -= want;
                        done += want;
                        progress.Report(new CopyProgress(done, total, Rate(done, clock), Texts.UlSplitter_SplitAsync5));
                    }
                    dst.Flush(true);
                }
                written.Add((tmpPath, Convert.ToHexStringLower(hash.GetHashAndReset())));
            }

            // Read every part back from the device: a drive that did not keep the bytes must not get the game registered.
            await WrittenCheck.VerifyAsync(written, progress, ct);

            // All parts are complete: rename them (fast), then register the game.
            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < partCount; i++)
            {
                var finalPath = Path.Combine(driveRoot, entry.PartFileName(i));
                var tmpPath = finalPath + ".part";
                File.Move(tmpPath, finalPath);
                created.Remove(tmpPath);
                created.Add(finalPath);
            }
            UlCfgFile.Add(driveRoot, entry);
            return entry;
        }
        catch
        {
            foreach (var path in created)
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
            }
            throw;
        }
    }

    /// <summary>Concatenates the parts of <paramref name="entry"/> into <paramref name="outputIso"/>.</summary>
    public async Task JoinAsync(string driveRoot, UlEntry entry, string outputIso,
        IProgress<CopyProgress> progress, CancellationToken ct)
    {
        progress ??= NullProgress.Instance;
        if (File.Exists(outputIso))
            throw new IOException(Texts.UlSplitter_JoinAsync);
        long total = 0;
        for (int i = 0; i < entry.Parts; i++)
        {
            var p = Path.Combine(driveRoot, entry.PartFileName(i));
            if (!File.Exists(p))
                throw new FileNotFoundException(TextFormat.With(Texts.UlSplitter_JoinAsync2, i + 1, entry.Parts, entry.PartFileName(i)), p);
            long len = new FileInfo(p).Length;
            if (i < entry.Parts - 1 && len != _partSize)
                throw new InvalidDataException(TextFormat.With(Texts.UlSplitter_JoinAsync3, i + 1, entry.PartFileName(i), len, _partSize));
            total += len;
        }

        var tmp = outputIso + ".part";
        var clock = Stopwatch.StartNew();
        long done = 0;
        try
        {
            await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None,
                BufferSize, FileOptions.Asynchronous))
            {
                for (int i = 0; i < entry.Parts; i++)
                {
                    await using var src = new FileStream(Path.Combine(driveRoot, entry.PartFileName(i)),
                        FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
                        FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await PipelinedCopy.CopyAsync(src, dst, BufferSize, null, n =>
                    {
                        done += n;
                        progress.Report(new CopyProgress(done, total, Rate(done, clock), Texts.UlSplitter_JoinAsync4));
                    }, ct);
                }
                dst.Flush(true);
            }
            File.Move(tmp, outputIso, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ }
            throw;
        }
    }

    private sealed class NullProgress : IProgress<CopyProgress>
    {
        public static readonly NullProgress Instance = new();
        public void Report(CopyProgress value) { }
    }

    private static double Rate(long done, Stopwatch clock)
    {
        var s = clock.Elapsed.TotalSeconds;
        return s > 0 ? done / s : 0;
    }

    private static async Task<int> ReadFullyAsync(Stream s, byte[] buf, int count, CancellationToken ct)
    {
        int read = 0;
        while (read < count)
        {
            int n = await s.ReadAsync(buf.AsMemory(read, count - read), ct);
            if (n == 0) break;
            read += n;
        }
        return read;
    }
}
