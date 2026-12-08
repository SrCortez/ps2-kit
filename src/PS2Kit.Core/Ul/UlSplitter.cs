using System.Diagnostics;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary>Splits an ISO into 1 GiB "ul" parts (and joins them back).</summary>
public sealed class UlSplitter
{
    public const long DefaultPartSize = 1_073_741_824;
    private const int BufferSize = 4 * 1024 * 1024;

    private readonly long _partSize;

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
            throw new InvalidOperationException("A ISO está vazia (0 bytes). Confira o arquivo do jogo e tente de novo.");
        long partCount = (total + _partSize - 1) / _partSize;
        if (partCount is < 1 or > 255)
            throw new InvalidOperationException("O jogo não cabe em partes do ul.cfg (máximo de 255 partes de 1 GiB). Use a cópia em .iso inteira, se o pendrive for exFAT/NTFS.");
        var entry = new UlEntry(name, disc.Code, (byte)partCount, disc.Media);

        if (UlCfgFile.Contains(driveRoot, disc.Code))
            throw new InvalidOperationException("Já existe um jogo com este código no pendrive. Remova-o antes de gravar de novo.");
        for (int i = 0; i < partCount; i++)
            if (File.Exists(Path.Combine(driveRoot, entry.PartFileName(i))))
                throw new InvalidOperationException("Já existe um jogo com este código no pendrive. Remova-o antes de gravar de novo.");

        var created = new List<string>();   // every path this run may have created (.part or final)
        var buffer = new byte[BufferSize];
        var clock = Stopwatch.StartNew();
        long done = 0;
        try
        {
            await using var src = GameSource.OpenIso(disc.IsoPath);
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
                            throw new EndOfStreamException("O arquivo ISO terminou antes do esperado. Confira se a ISO não está corrompida ou ainda sendo copiada.");
                        await dst.WriteAsync(buffer.AsMemory(0, want), ct);
                        left -= want;
                        done += want;
                        progress.Report(new CopyProgress(done, total, Rate(done, clock), "Partindo o jogo"));
                    }
                    dst.Flush(true);
                }
            }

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
            throw new IOException("Já existe um arquivo com o nome escolhido para a ISO. Escolha outro nome ou apague o arquivo antes.");
        long total = 0;
        for (int i = 0; i < entry.Parts; i++)
        {
            var p = Path.Combine(driveRoot, entry.PartFileName(i));
            if (!File.Exists(p))
                throw new FileNotFoundException($"Falta a parte {i + 1} de {entry.Parts} do jogo no pendrive: {entry.PartFileName(i)}. O jogo não pode ser juntado.", p);
            long len = new FileInfo(p).Length;
            if (i < entry.Parts - 1 && len != _partSize)
                throw new InvalidDataException($"A parte {i + 1} ({entry.PartFileName(i)}) tem {len} bytes, mas devia ter {_partSize}. Ela está incompleta ou corrompida; o jogo não pode ser juntado.");
            total += len;
        }

        var tmp = outputIso + ".part";
        var buffer = new byte[BufferSize];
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
                    int got;
                    while ((got = await src.ReadAsync(buffer.AsMemory(), ct)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        await dst.WriteAsync(buffer.AsMemory(0, got), ct);
                        done += got;
                        progress.Report(new CopyProgress(done, total, Rate(done, clock), "Juntando o jogo"));
                    }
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
