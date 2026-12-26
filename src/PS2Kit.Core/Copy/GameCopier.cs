using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Copy;

/// <summary>FinalPath is the game file (or ul.cfg in Ul mode); Warning is a pt-BR message or null.</summary>
public sealed record CopyResult(string FinalPath, string? Warning);

public sealed partial class GameCopier
{
    private const int BufferSize = 4 * 1024 * 1024;
    private const long ReportEveryMs = 100;
    public static string FragmentedWarning => Texts.GameCopier_FragmentedWarning;

    /// <summary>The same for a .zso, which the old OPL never opens: there the one at risk is the OPL that reads it.</summary>
    public static string ZsoFragmentedWarning => Texts.GameCopier_ZsoFragmentedWarning;

    internal static string FragmentedWarningFor(string path) =>
        path.EndsWith(".zso", StringComparison.OrdinalIgnoreCase) ? ZsoFragmentedWarning : FragmentedWarning;

    /// <summary>The door of each target (folders, the <c>.part</c> file and its rename); plain acts for a pendrive.</summary>
    public Func<string, Sharing.ITargetFiles> FilesFor { get; init; } = _ => Sharing.PermanentFiles.Instance;

    /// <summary>Test seam: opens the disc image of the source (<see cref="GameSource.OpenIso(string, CancellationToken)"/>).</summary>
    internal Func<string, Stream> OpenSource { get; init; } = path => GameSource.OpenIso(path);

    public Task<CopyResult> CopyAsync(DiscInfo disc, string title, DriveTarget target, CopyMode mode,
        IProgress<CopyProgress>? progress, CancellationToken ct) =>
        CopyAsync(disc, title, target, mode, progress, ct, null);

    /// <param name="zsoMaxFileBytes">Test seam: replaces the file size limit of the ZSO modes (4 GiB - 1 on FAT32).</param>
    /// <remarks>
    /// The whole copy runs on the thread pool, whatever thread calls it: opening a package and its reads are synchronous
    /// (a solid .7z may decompress for minutes before the first byte), and the window must stay responsive. The token and
    /// the progress object are the caller's, unchanged; <see cref="Progress{T}"/> still reports on the screen thread.
    /// </remarks>
    internal Task<CopyResult> CopyAsync(DiscInfo disc, string title, DriveTarget target, CopyMode mode,
        IProgress<CopyProgress>? progress, CancellationToken ct, long? zsoMaxFileBytes) =>
        Task.Run(() => CopyCoreAsync(disc, title, target, mode, progress, ct, zsoMaxFileBytes), CancellationToken.None);

    private async Task<CopyResult> CopyCoreAsync(DiscInfo disc, string title, DriveTarget target, CopyMode mode,
        IProgress<CopyProgress>? progress, CancellationToken ct, long? zsoMaxFileBytes)
    {
        var why = CopyPlanner.WhyCannotCopy(target, disc, mode, title);
        if (why is not null) throw new InvalidOperationException(why);

        if (mode == CopyMode.Ul)
        {
            var entry = await new UlSplitter { OpenSource = OpenSource }.SplitAsync(disc, title, target.Root, progress!, ct);
            string? ulWarning = null;
            if (target.FileSystem == TargetFileSystem.Fat32)
            {
                for (int i = 0; i < entry.Parts && ulWarning is null; i++)
                    if (SafeCountExtents(Path.Combine(target.Root, entry.PartFileName(i))) > 1)
                        ulWarning = FragmentedWarning;
            }
            return new CopyResult(Path.Combine(target.Root, "ul.cfg"), ulWarning);
        }

        var files = FilesFor(target.Root);
        var folder = Path.Combine(target.Root, disc.Media == DiscMedia.CD ? "CD" : "DVD");
        files.CreateFolder(folder);
        var finalPath = target.GamePath(disc, title, mode);
        var tmpPath = files.NewFile(finalPath + ".part");

        try
        {
            if (mode == CopyMode.Zso)
            {
                var maxFile = zsoMaxFileBytes ?? (target.FileSystem == TargetFileSystem.Fat32 ? CopyPlanner.Fat32MaxFileBytes : long.MaxValue);
                if (GameSource.KindOf(disc.IsoPath) == SourceKind.Zso)
                {
                    // Already compressed: the file is copied as it is.
                    using (OpenChecked(disc)) { }   // the image inside must still be the one read (the header says its size)
                    long size = new FileInfo(disc.IsoPath).Length;
                    if (size > maxFile) throw new ZsoTooLargeException();
                    await CopyBytesAsync(disc.IsoPath, tmpPath, size, progress, Texts.GameCopier_CopyCoreAsync, ct);
                }
                else
                {
                    string isoMd5;
                    await using (var iso = OpenChecked(disc))
                        isoMd5 = (await WriteZsoAsync(iso, tmpPath, maxFile, progress, ct)).IsoMd5;
                    // Read back from the device and decompressed: must be the game that was read from the computer.
                    if (await StickConverter.Md5OfIsoAsync(tmpPath, asZso: true, progress, ct) != isoMd5)
                        throw new WriteNotKeptException();
                }
            }
            else
            {
                await using var src = OpenChecked(disc);
                await CopyBytesAsync(src, tmpPath, disc.SizeBytes, progress, Texts.GameCopier_CopyCoreAsync, ct);
            }
            ct.ThrowIfCancellationRequested();
            files.Move(tmpPath, finalPath);
        }
        catch
        {
            try { files.DeletePart(tmpPath); } catch { /* best effort */ }
            throw;
        }

        string? warning = null;
        if (target.FileSystem == TargetFileSystem.Fat32)
        {
            if (SafeCountExtents(finalPath) > 1) warning = FragmentedWarningFor(finalPath);
        }
        return new CopyResult(finalPath, warning);
    }

    /// <summary>
    /// Opens the source and checks that its disc image still has the size read when it was put on the list; another size
    /// means the file was swapped (<see cref="SourceChangedException"/>).
    /// </summary>
    private Stream OpenChecked(DiscInfo disc)
    {
        var src = OpenSource(disc.IsoPath);
        if (src.Length == disc.SizeBytes) return src;
        src.Dispose();
        throw new SourceChangedException();
    }

    /// <summary>
    /// Compresses <paramref name="iso"/> into <paramref name="destination"/> (created or overwritten), flushed to the
    /// device. Progress is in ISO bytes read, stage "Comprimindo o jogo". Leaves the partial file for the caller to delete.
    /// </summary>
    internal static async Task<ZsoWriteResult> WriteZsoAsync(Stream iso, string destination, long maxFileBytes,
        IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        var report = new ThrottledProgress(iso.Length, Texts.GameCopier_WriteZsoAsync, progress);
        await using var dst = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None,
            BufferSize, FileOptions.Asynchronous);
        var result = await ZsoWriter.WriteAsync(iso, dst, maxFileBytes, report, ct);
        dst.Flush(true);
        return result;
    }

    /// <summary>Turns "bytes done" into <see cref="CopyProgress"/>, at most about every 100 ms (the last one always goes).</summary>
    internal sealed class ThrottledProgress(long total, string stage, IProgress<CopyProgress>? target) : IProgress<long>
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastMs = -ReportEveryMs;

        public void Report(long done)
        {
            if (target is null) return;
            var ms = _clock.ElapsedMilliseconds;
            if (ms - _lastMs < ReportEveryMs && done < total) return;
            _lastMs = ms;
            target.Report(new CopyProgress(done, total, Rate(done, _clock), stage));
        }
    }

    /// <summary>
    /// Copies one file to <paramref name="destination"/> (created or overwritten, space reserved up front) and returns
    /// the SHA-256 (lowercase hex) of what was read. Throws <see cref="EndOfStreamException"/> when the source size
    /// is not <paramref name="expectedSize"/>. Leaves the partial destination for the caller to delete.
    /// </summary>
    /// <param name="verify">
    /// True (a drive that goes to the console): the destination is read back from the device and must be what was
    /// written, or <see cref="WriteNotKeptException"/>. False only for a copy to the computer's own disk.
    /// </param>
    internal static async Task<string> CopyBytesAsync(string source, string destination, long expectedSize,
        IProgress<CopyProgress>? progress, string stage, CancellationToken ct, bool verify = true)
    {
        await using var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
            BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await CopyBytesAsync(src, destination, expectedSize, progress, stage, ct, verify);
    }

    /// <summary>Same as the path overload, reading from an already open stream (the caller disposes it).</summary>
    internal static async Task<string> CopyBytesAsync(Stream src, string destination, long expectedSize,
        IProgress<CopyProgress>? progress, string stage, CancellationToken ct, bool verify = true)
    {
        var clock = Stopwatch.StartNew();
        long lastReportMs = -ReportEveryMs;
        long done = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var dst = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None,
            BufferSize, FileOptions.Asynchronous))
        {
            dst.SetLength(expectedSize);   // reserve the space up front: lets the file system pick a contiguous run
            await PipelinedCopy.CopyAsync(src, dst, BufferSize, (buf, n) => hash.AppendData(buf, 0, n), n =>
            {
                done += n;
                var ms = clock.ElapsedMilliseconds;
                if (ms - lastReportMs >= ReportEveryMs || done == expectedSize)
                {
                    lastReportMs = ms;
                    progress?.Report(new CopyProgress(done, expectedSize, Rate(done, clock), stage));
                }
            }, ct);
            if (done != expectedSize)
                throw new EndOfStreamException(Texts.GameCopier_CopyBytesAsync);
            dst.Flush(true);
        }
        var sha = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (verify && expectedSize > 0) await WrittenCheck.VerifyAsync(destination, sha, progress, ct);
        return sha;
    }

    /// <summary>
    /// Copies a single file to <paramref name="finalPath"/> keeping that exact name: written as <c>finalPath.part</c>,
    /// renamed only at the end, refused when the destination exists. With <paramref name="expectedSha256"/>, a
    /// different checksum deletes the <c>.part</c> and throws <see cref="InvalidDataException"/>. Works by path for any
    /// file (the fragmentation warning only means something for games).
    /// </summary>
    public static async Task<CopyResult> CopyIsoFileAsync(string source, string finalPath, TargetFileSystem fs,
        string? expectedSha256, IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        if (File.Exists(finalPath))
            throw new IOException(Texts.GameCopier_CopyIsoFileAsync);
        var folder = Path.GetDirectoryName(finalPath);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        var tmpPath = finalPath + ".part";
        try
        {
            long size = new FileInfo(source).Length;
            var sha = await CopyBytesAsync(source, tmpPath, size, progress, Texts.GameCopier_CopyIsoFileAsync2, ct);
            if (expectedSha256 is not null && !string.Equals(sha, expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    TextFormat.With(Texts.GameCopier_CopyIsoFileAsync3, Path.GetDirectoryName(source)));
            ct.ThrowIfCancellationRequested();
            File.Move(tmpPath, finalPath);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { /* best effort */ }
            throw;
        }
        string? warning = null;
        if (fs == TargetFileSystem.Fat32 && SafeCountExtents(finalPath) > 1) warning = FragmentedWarningFor(finalPath);
        return new CopyResult(finalPath, warning);
    }

    [GeneratedRegex(@"^.+\.(iso|zso)\.part$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IsoPartName();

    [GeneratedRegex(@"^ul\.[0-9A-F]{8}\.[A-Z]{4}_\d{3}\.\d{2}\.[0-9A-F]{2}\.part$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UlPartName();

    [GeneratedRegex(@"^[A-Z]{4}_\d{3}\.\d{2}_(COV|COV2|ICO|LAB|LGO|SCR|SCR2|BG)\.(png|jpg)\.part$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtPartName();

    [GeneratedRegex(@"^.+\.VCD\.part$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VcdPartName();

    [GeneratedRegex(@"^.+\.bin\.part$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VmcPartName();

    [GeneratedRegex(@"^.+\.cfg\.part$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CfgPartName();

    [GeneratedRegex(@"^.+\.cht(\.bak)?\.part$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChtPartName();

    [GeneratedRegex(@"^XX\..+\.ELF_(COV|COV2|ICO|LAB|LGO|SCR|SCR2|BG)\.(png|jpg)\.part$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ps1ArtPartName();

    /// <summary>
    /// Deletes leftover .part files this app writes, and only those (the drive belongs to its owner: their own
    /// <c>download.part</c> must survive): <c>*.iso.part</c> and <c>*.zso.part</c> in DVD and CD, <c>ul.XXXXXXXX.CODE.nn.part</c> in the
    /// root, <c>CODE_TYPE.png/jpg.part</c> and <c>XX.name.ELF_TYPE.png/jpg.part</c> in ART, <c>*.VCD.part</c> in POPS, <c>*.bin.part</c> in VMC, <c>*.cfg.part</c> in CFG and <c>*.cht.part</c> in CHT.
    /// Not recursive.
    /// </summary>
    /// <param name="files">The door of the target; plain deletes when null (a pendrive).</param>
    public static int CleanupPartials(string driveRoot, Sharing.ITargetFiles? files = null)
    {
        files ??= Sharing.PermanentFiles.Instance;
        int n = 0;
        var places = new (string Dir, Regex Name)[]
        {
            (Path.Combine(driveRoot, "DVD"), IsoPartName()),
            (Path.Combine(driveRoot, "CD"), IsoPartName()),
            (Path.Combine(driveRoot, "ART"), ArtPartName()),
            (Path.Combine(driveRoot, "ART"), Ps1ArtPartName()),
            (Path.Combine(driveRoot, "POPS"), VcdPartName()),
            (Path.Combine(driveRoot, "VMC"), VmcPartName()),
            (Path.Combine(driveRoot, "CFG"), CfgPartName()),
            (Path.Combine(driveRoot, "CHT"), ChtPartName()),
            (driveRoot, UlPartName()),
        };
        foreach (var (dir, name) in places)
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*.part"))
                {
                    if (!name.IsMatch(Path.GetFileName(f))) continue;
                    try { files.DeletePart(f); n++; } catch { /* in use: leave it */ }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* unreadable folder: skip it */ }
        }
        return n;
    }

    /// <summary>Extent count, or 0 when the check is impossible: a finished copy must never fail because of it.</summary>
    internal static int SafeCountExtents(string path)
    {
        try { return FragmentationChecker.CountExtents(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static double Rate(long done, Stopwatch clock)
    {
        var s = clock.Elapsed.TotalSeconds;
        return s > 0 ? done / s : 0;
    }
}
