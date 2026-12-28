using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Packages;

namespace PS2Kit.Core.Ps1;

/// <summary>
/// What <see cref="Ps1Installer.InstallAsync"/> wrote: the launcher name (also the key of its art in <c>ART</c>), the
/// full path of its <c>APPS</c> folder, the game code (null when unknown: no cover) and whether a VCD came out in
/// more than one piece.
/// </summary>
public sealed record Ps1Written(string ElfName, string AppsFolder, GameCode? Code, bool Fragmented);

/// <summary>Writes PS1 games to a drive in the POPStarter layout (POPS, APPS and, in exFAT, POPSTARTER).</summary>
public static class Ps1Installer
{
    private static string Stage => Texts.Ps1Installer_Stage;
    private const int BufferSize = 4 * 1024 * 1024;
    private const int CodeProbeBytes = 32 * 1024 * 1024;
    private const long ReportEveryMs = 100;
    private const int MaxDiscLines = 4;

    private static string Changed => Texts.Ps1Installer_Changed;
    private static string BadZip => Texts.Ps1Installer_BadZip;

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>
    /// The files every PS1 game needs, once per drive: <c>POPS\POPSTARTER.ELF</c>, <c>POPS\POPS_IOX.PAK</c> and, in
    /// exFAT, <c>POPSTARTER\usbd.irx</c> and <c>POPSTARTER\usbhdfsd.irx</c>. A file is written only when it is
    /// missing or its content differs.
    /// </summary>
    public static async Task WriteSharedAsync(string root, Ps1AssetSet assets, bool exFat, CancellationToken ct)
    {
        var pops = Path.Combine(root, "POPS");
        await EnsureCopyAsync(assets.PopStarter, Path.Combine(pops, "POPSTARTER.ELF"), ct).ConfigureAwait(false);
        await EnsureCopyAsync(assets.PopsIox, Path.Combine(pops, "POPS_IOX.PAK"), ct).ConfigureAwait(false);
        if (!exFat) return;
        var modules = Path.Combine(root, "POPSTARTER");
        await EnsureCopyAsync(assets.UsbdIrx, Path.Combine(modules, "usbd.irx"), ct).ConfigureAwait(false);
        await EnsureCopyAsync(assets.UsbhdfsdIrx, Path.Combine(modules, "usbhdfsd.irx"), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes one game: its VCDs (resuming: a complete VCD is kept, a leftover <c>.part</c> is redone), the memory
    /// cards of disc 1, <c>DISCS.TXT</c>/<c>VMCDIR.TXT</c> for several discs and the launcher in <c>APPS</c>.
    /// <paramref name="countExtents"/> tells how many pieces a file is in (1 = contiguous); it is asked for every VCD.
    /// </summary>
    public static async Task<Ps1Written> InstallAsync(Ps1Game game, string root, Ps1AssetSet assets,
        Func<string, int> countExtents, IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        if (game.Problem is not null) throw new InvalidOperationException(game.Problem);
        if (game.Discs.Count == 0) throw new InvalidOperationException(Texts.Ps1Installer_InstallAsync);

        var discs = game.Discs.OrderBy(d => d.Number).ToList();
        var pops = Path.Combine(root, "POPS");
        Directory.CreateDirectory(pops);

        var code = game.Code ?? await Task.Run(() => ReadCode(discs[0]), ct).ConfigureAwait(false);

        var meter = new Meter(progress, discs.Sum(d => d.VcdBytes));
        var vcdPaths = new List<string>(discs.Count);
        foreach (var disc in discs)
        {
            var path = Path.Combine(pops, Ps1Names.VcdFileName(game, disc.Number));
            vcdPaths.Add(path);
            var existing = new FileInfo(path);
            if (existing.Exists && existing.Length == disc.VcdBytes)
            {
                meter.Add(disc.VcdBytes);
                continue;
            }
            await WriteVcdAsync(disc, path, meter, progress, ct).ConfigureAwait(false);
        }

        var disc1Folder = Path.Combine(pops, FolderName(game, discs[0].Number));
        Directory.CreateDirectory(disc1Folder);
        foreach (var slot in new[] { "SLOT0.VMC", "SLOT1.VMC" })
        {
            var vmc = Path.Combine(disc1Folder, slot);
            await EnsureVmcAsync(vmc, ct).ConfigureAwait(false);
        }

        if (game.MultiDisc)
        {
            var lines = new StringBuilder();
            for (var n = 1; n <= MaxDiscLines; n++)
                lines.Append(discs.Any(d => d.Number == n) ? Ps1Names.VcdFileName(game, n) : "").Append('\n');
            var vmcDir = FolderName(game, discs[0].Number) + "\n";
            foreach (var disc in discs)
            {
                var folder = Path.Combine(pops, FolderName(game, disc.Number));
                Directory.CreateDirectory(folder);
                await WriteTextAsync(Path.Combine(folder, "DISCS.TXT"), lines.ToString()).ConfigureAwait(false);
                await WriteTextAsync(Path.Combine(folder, "VMCDIR.TXT"), vmcDir).ConfigureAwait(false);
            }
        }

        var elf = Ps1Names.ElfName(game);
        var apps = PickAppsFolder(root, Ps1Names.FileBase(game.OplTitle), elf);
        Directory.CreateDirectory(apps);
        await EnsureCopyAsync(assets.PopStarter, Path.Combine(apps, elf), ct).ConfigureAwait(false);
        await WriteTextAsync(Path.Combine(apps, "title.cfg"), $"title={game.OplTitle}\nboot={elf}\n").ConfigureAwait(false);

        var fragmented = vcdPaths.Any(p => SafeCountExtents(countExtents, p) > 1);
        return new Ps1Written(elf, apps, code, fragmented);
    }

    /// <summary>
    /// A small text file of the game, whole or not at all: written beside and moved into place, and not stopped by the
    /// person's cancellation (the big copy is done by then; a "title.cfg" cut in half would hide the game from the OPL).
    /// </summary>
    private static async Task WriteTextAsync(string path, string text)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(tmp, text, Utf8NoBom, CancellationToken.None).ConfigureAwait(false);
            await WrittenCheck.VerifyBytesAsync(tmp, Utf8NoBom.GetBytes(text), CancellationToken.None).ConfigureAwait(false);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    /// <summary>
    /// A blank memory card, unless a full-size one is there: a card of 128 KiB or more may hold saves and is never
    /// touched; a shorter one (cut by a crash) is replaced. Written to a temporary file first, then moved into place.
    /// </summary>
    private static async Task EnsureVmcAsync(string vmc, CancellationToken ct)
    {
        var existing = new FileInfo(vmc);
        if (existing.Exists && existing.Length >= BlankVmc.Size) return;
        var tmp = vmc + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var blank = BlankVmc.Create();
            await File.WriteAllBytesAsync(tmp, blank, ct).ConfigureAwait(false);
            await WrittenCheck.VerifyBytesAsync(tmp, blank, ct).ConfigureAwait(false);
            File.Move(tmp, vmc, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    /// <summary>"Game (USA)" or "D1_Game": the VCD name without ".VCD", also the name of that disc's folder.</summary>
    private static string FolderName(Ps1Game game, int discNumber) => Ps1Names.VcdFileName(game, discNumber)[..^4];

    /// <summary>
    /// <c>APPS\&lt;name&gt;</c>, or <c>&lt;name&gt; (2)</c>, <c>(3)</c>… when the folder is used by something else.
    /// A folder that already holds this launcher is ours, from an earlier run.
    /// </summary>
    private static string PickAppsFolder(string root, string name, string elf)
    {
        var apps = Path.Combine(root, "APPS");
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(apps, n == 1 ? name : $"{name} ({n})");
            if (File.Exists(candidate)) continue;
            if (!Directory.Exists(candidate) || File.Exists(Path.Combine(candidate, elf))) return candidate;
        }
    }

    /// <summary>
    /// One VCD, written as <c>.part</c> and read back from the device before it takes its name: a drive that did not keep
    /// what was written (<see cref="WriteNotKeptException"/>) leaves no VCD behind.
    /// </summary>
    private static async Task WriteVcdAsync(Ps1Disc disc, string path, Meter meter, IProgress<CopyProgress>? progress,
        CancellationToken ct)
    {
        var part = path + ".part";
        if (File.Exists(part)) File.Delete(part);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            switch (disc.Kind)
            {
                case Ps1SourceKind.Cue:
                {
                    // The same rule as the list: a .cue with wrong .bin names is corrected here too, or refused.
                    var opened = await Task.Run(() => CueFiles.Open(disc.Path), ct).ConfigureAwait(false);
                    var cue = opened.Sheet;
                    var bins = opened.Paths;
                    var header = VcdHeader.Build(cue, bins.Select(b => new FileInfo(b).Length).ToList());
                    CheckSize(header.Length + bins.Sum(b => new FileInfo(b).Length), disc);
                    await using var dst = OpenPart(part, disc.VcdBytes);
                    await WriteAsync(dst, header, meter, sha, ct).ConfigureAwait(false);
                    foreach (var bin in bins)
                    {
                        await using var src = OpenRead(bin);
                        await CopyAsync(src, dst, meter, sha, ct).ConfigureAwait(false);
                    }
                    Finish(dst, disc);
                    break;
                }
                case Ps1SourceKind.Zip:
                {
                    using var zip = ZipFile.OpenRead(disc.Path);
                    var (cue, bins, _) = FindZipGame(zip);
                    var header = VcdHeader.Build(cue, bins.Select(b => b.Length).ToList());
                    CheckSize(header.Length + bins.Sum(b => b.Length), disc);
                    await using var dst = OpenPart(part, disc.VcdBytes);
                    await WriteAsync(dst, header, meter, sha, ct).ConfigureAwait(false);
                    foreach (var bin in bins)
                    {
                        // The zip may have been damaged since the list read it: the CRC of each BIN is checked before
                        // the VCD gets its final name (a stored entry is not checked by .NET itself).
                        var crc = new Crc32();
                        await using (var src = bin.Open())
                            await PipelinedCopy.CopyAsync(src, dst, BufferSize, (b, n) => { crc.Append(b.AsSpan(0, n)); sha.AppendData(b, 0, n); },
                                n => meter.Add(n), ct).ConfigureAwait(false);
                        if (crc.Value != bin.Crc32) throw new InvalidDataException("CRC");
                    }
                    Finish(dst, disc);
                    break;
                }
                default:
                {
                    CheckSize(new FileInfo(disc.Path).Length, disc);
                    await using var dst = OpenPart(part, disc.VcdBytes);
                    await using var src = OpenRead(disc.Path);
                    await CopyAsync(src, dst, meter, sha, ct).ConfigureAwait(false);
                    Finish(dst, disc);
                    break;
                }
            }
            await WrittenCheck.VerifyAsync(part, Convert.ToHexStringLower(sha.GetHashAndReset()), progress, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(part, path, overwrite: true);
        }
        catch (Exception e)
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { /* best effort */ }
            // A damaged zip shows up only while reading it: say so in words the user can act on.
            if (e is InvalidDataException or NotSupportedException && disc.Kind == Ps1SourceKind.Zip) throw new IOException(BadZip, e);
            throw;
        }
    }

    private static void CheckSize(long actual, Ps1Disc disc)
    {
        if (actual != disc.VcdBytes) throw new IOException(Changed);
    }

    private static FileStream OpenPart(string part, long length)
    {
        var dst = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous);
        dst.SetLength(length); // reserve the space up front: lets the file system pick a contiguous run
        return dst;
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static void Finish(FileStream dst, Ps1Disc disc)
    {
        if (dst.Position != disc.VcdBytes) throw new IOException(Changed);
        dst.Flush(true);
    }

    private static async Task WriteAsync(Stream dst, byte[] data, Meter meter, IncrementalHash sha, CancellationToken ct)
    {
        sha.AppendData(data);
        await dst.WriteAsync(data, ct).ConfigureAwait(false);
        meter.Add(data.Length);
    }

    private static async Task CopyAsync(Stream src, Stream dst, Meter meter, IncrementalHash sha, CancellationToken ct)
    {
        await PipelinedCopy.CopyAsync(src, dst, BufferSize, (b, n) => sha.AppendData(b, 0, n), n => meter.Add(n), ct).ConfigureAwait(false);
    }

    /// <summary>The game of a zip the list accepted; a zip without one now was swapped after the list was read.</summary>
    private static (CueSheet Cue, List<ZipArchiveEntry> Bins, string? Note) FindZipGame(ZipArchive zip) =>
        Ps1Zip.FindGame(zip) ?? throw new IOException(Changed);

    /// <summary>The code of a disc, or null when it cannot be read (the game is still written, without a cover).</summary>
    private static GameCode? ReadCode(Ps1Disc disc)
    {
        try
        {
            switch (disc.Kind)
            {
                case Ps1SourceKind.Vcd:
                    return Ps1Code.FromVcd(disc.Path);
                case Ps1SourceKind.Cue:
                {
                    var opened = CueFiles.Open(disc.Path);
                    return Ps1Code.FromBin(opened.Paths[opened.Sheet.Tracks[0].FileIndex]);
                }
                default:
                {
                    // Only the start of the first BIN, in memory: SYSTEM.CNF sits near the beginning of the disc.
                    using var zip = ZipFile.OpenRead(disc.Path);
                    var (cue, bins, _) = FindZipGame(zip);
                    using var src = bins[cue.Tracks[0].FileIndex].Open();
                    using var head = new MemoryStream();
                    var buffer = new byte[81920];
                    int got;
                    while (head.Length < CodeProbeBytes &&
                           (got = src.Read(buffer, 0, (int)Math.Min(buffer.Length, CodeProbeBytes - head.Length))) > 0)
                        head.Write(buffer, 0, got);
                    head.Position = 0;
                    return Ps1Code.FromStream(head);
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Copies <paramref name="source"/> to <paramref name="destination"/> unless it already has the same content.</summary>
    private static async Task EnsureCopyAsync(string source, string destination, CancellationToken ct)
    {
        var wanted = await HashAsync(source, ct).ConfigureAwait(false);
        if (File.Exists(destination) && (await HashAsync(destination, ct).ConfigureAwait(false)).AsSpan().SequenceEqual(wanted))
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        // Written beside and renamed at the end, like the VCDs: cancelling or pulling the stick in the middle never leaves
        // a cut launcher under the final name.
        var part = destination + ".part";
        var opened = false;
        try
        {
            await using (var src = OpenRead(source))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
            {
                opened = true;
                await src.CopyToAsync(dst, ct).ConfigureAwait(false);
                dst.Flush(true);
            }
            await WrittenCheck.VerifyAsync(part, Convert.ToHexStringLower(wanted), null, ct).ConfigureAwait(false);
            File.Move(part, destination, overwrite: true);
        }
        catch
        {
            if (opened)
            {
                try { File.Delete(part); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the next writing replaces it */ }
            }
            throw;
        }
    }

    private static async Task<byte[]> HashAsync(string path, CancellationToken ct)
    {
        await using var fs = OpenRead(path);
        return await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
    }

    /// <summary>Extent count, or 0 when the check is impossible: a finished game must never fail because of it.</summary>
    private static int SafeCountExtents(Func<string, int> countExtents, string path)
    {
        try { return countExtents(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Progress over all the discs of one game, reported at most every 100 ms and always at the end.</summary>
    private sealed class Meter(IProgress<CopyProgress>? progress, long total)
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastReportMs = -ReportEveryMs;
        private long _done;

        public void Add(long bytes)
        {
            _done += bytes;
            if (progress is null) return;
            var ms = _clock.ElapsedMilliseconds;
            if (ms - _lastReportMs < ReportEveryMs && _done != total) return;
            _lastReportMs = ms;
            var s = _clock.Elapsed.TotalSeconds;
            progress.Report(new CopyProgress(_done, total, s > 0 ? _done / s : 0, Stage));
        }
    }
}
