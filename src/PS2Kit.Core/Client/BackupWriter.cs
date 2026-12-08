using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PS2Kit.Core.Capacity;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Client;

/// <summary>
/// The stick being updated could not be read while backing up: a file is missing, or reading it failed. The message is a
/// pt-BR reason of ours that fits after "Não consegui ler … do pendrive: "; the Windows error, when there is one, is
/// the inner exception.
/// </summary>
public sealed class StickReadException(string reason, Exception? inner = null) : IOException(reason, inner);

/// <summary>
/// Writes the safety backup of the stick being updated into a folder of its own and checks it. Every file is written as
/// <c>name.ps2kit.part</c> and renamed only when complete; the checksum recorded is the one of what was read from the
/// stick, so <see cref="VerifyAsync"/> compares the backup against the original, not against itself.
/// </summary>
public sealed partial class BackupWriter
{
    [GeneratedRegex(@"\.ELF_[A-Z0-9]+\.(png|jpg)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ps1ArtName();

    /// <summary>Folder, at the root of the backup drive, that holds every backup.</summary>
    public const string ParentFolder = "PS2 Kit - backups";

    private const string PartSuffix = ".ps2kit.part";
    private const string CopyStage = "Guardando o backup";
    private const string VerifyStage = "Conferindo o backup";
    private const int VerifyBufferBytes = 1024 * 1024;
    private const long ReportEveryMs = 100;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Creates <c>&lt;driveRoot&gt;\PS2 Kit - backups\aaaa-MM-dd HH-mm-ss &lt;label&gt;</c> (" (2)", " (3)"... when it exists).</summary>
    public static string CreateFolder(string driveRoot, string stickLabel, DateTime nowLocal)
    {
        var label = CleanLabel(stickLabel);
        var name = nowLocal.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + " " + label;
        var parent = Path.Combine(driveRoot, ParentFolder);
        Directory.CreateDirectory(parent);
        var path = Path.Combine(parent, name);
        for (int n = 2; Directory.Exists(path); n++)
            path = Path.Combine(parent, $"{name} ({n})");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CleanLabel(string label)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string((label ?? "").Where(c => !invalid.Contains(c)).ToArray()).Trim().TrimEnd('.', ' ');
        if (clean.Length > 40) clean = clean[..40].TrimEnd('.', ' ');
        return clean.Length == 0 ? "sem nome" : clean;
    }

    public async Task<BackupItem> CopyGameAsync(string stickRoot, string folder, InstalledGame game, string key,
        IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        if (game.Code is not { } code)
            throw new InvalidOperationException("Este jogo não tem código e não entra no backup.");

        if (game.Storage != GameStorage.Ul)
        {
            var rel = RelativeUnder(stickRoot, game.Path);
            var media = game.Storage == GameStorage.IsoCd ? DiscMedia.CD : DiscMedia.DVD;
            var files = await CopyFilesAsync(stickRoot, folder, [rel], progress, ct);
            return new BackupItem(key, BackupItemKind.Game, game.Title, code, game.Storage, media, null, files);
        }

        // One ul game per code: if the stick has two records of one code, the backup keeps one (UlCfgFile.Add replaces by code).
        var entries = UlCfgFile.Read(stickRoot).Where(e => e.Code.Value == code.Value).ToList();
        var entry = entries.FirstOrDefault(e => e.Name == game.Title) ?? entries.FirstOrDefault()
            ?? throw new InvalidOperationException("Este jogo não está no ul.cfg do pendrive.");
        // The same game again (retry after a failed check or a crash) is re-copied; a different one with this code is the F5 duplicate.
        if (UlCfgFile.Read(folder).Any(e => e.Code.Value == code.Value && (e.Name != entry.Name || e.Parts != entry.Parts)))
            throw new InvalidOperationException("Este jogo já está no backup (dois jogos com o mesmo código contam como um só).");

        var parts = Enumerable.Range(0, entry.Parts).Select(entry.PartFileName).ToList();
        var copied = await CopyFilesAsync(stickRoot, folder, parts, progress, ct);
        try
        {
            UlCfgFile.Add(folder, entry);   // only after every part is final: a backup never lists a game it does not have
        }
        catch
        {
            foreach (var f in copied)
            {
                try { File.Delete(Path.Combine(folder, f.RelativePath)); } catch { /* best effort */ }
            }
            throw;
        }
        return new BackupItem(key, BackupItemKind.Game, entry.Name, code, GameStorage.Ul, entry.Media, entry.Name, copied);
    }

    public async Task<BackupItem> CopyArtAsync(string stickRoot, string folder, GameCode code, CancellationToken ct)
    {
        var rels = new List<string>();
        var dir = Path.Combine(stickRoot, "ART");
        if (Directory.Exists(dir))
        {
            var pattern = new Regex("^" + Regex.Escape(code.Value) + @"_[A-Z0-9]+\.(png|jpg)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            rels.AddRange(Directory.EnumerateFiles(dir)
                .Select(Path.GetFileName).Where(n => n is not null && pattern.IsMatch(n))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => Path.Combine("ART", n!)));
        }
        var files = await CopyFilesAsync(stickRoot, folder, rels, null, ct);
        return new BackupItem("art:" + code.Value, BackupItemKind.Art, null, code, null, null, null, files);
    }

    /// <summary>Key of the backup item that holds the art of the PS1 games.</summary>
    public const string Ps1ArtKey = "art:ps1";

    /// <summary>
    /// The art of the PS1 games: <c>ART\XX.name.ELF_TYPE.png</c>, keyed by the launcher's name and not by a game code,
    /// so <see cref="CopyArtAsync"/> never sees it. None on the stick gives an item without files.
    /// </summary>
    public async Task<BackupItem> CopyPs1ArtAsync(string stickRoot, string folder, CancellationToken ct)
    {
        var rels = new List<string>();
        var dir = Path.Combine(stickRoot, "ART");
        if (Directory.Exists(dir))
        {
            rels.AddRange(Directory.EnumerateFiles(dir)
                .Select(Path.GetFileName).Where(n => n is not null && Ps1ArtName().IsMatch(n))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => Path.Combine("ART", n!)));
        }
        var files = await CopyFilesAsync(stickRoot, folder, rels, null, ct);
        return new BackupItem(Ps1ArtKey, BackupItemKind.Art, null, null, null, null, null, files);
    }

    /// <summary>A single file of the stick's root that may not be there (then the item has no files).</summary>
    public async Task<BackupItem> CopyOptionalFileAsync(string stickRoot, string folder, string fileName, CancellationToken ct)
    {
        var rel = RelativeUnder(stickRoot, Path.Combine(stickRoot, fileName));
        IReadOnlyList<string> rels = File.Exists(Path.Combine(stickRoot, rel)) ? [rel] : [];
        var files = await CopyFilesAsync(stickRoot, folder, rels, null, ct);
        return new BackupItem("stray:" + rel, BackupItemKind.Stray, null, null, null, null, null, files);
    }

    /// <summary>Copies a folder (every file under it, empty subfolders too) or a single file of the stick, keeping its relative path.</summary>
    public async Task<BackupItem> CopyTreeAsync(string stickRoot, string folder, string relativePath, BackupItemKind kind,
        IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        var rel = RelativeUnder(stickRoot, Path.Combine(stickRoot, relativePath));
        var full = Path.Combine(stickRoot, rel);
        var rels = new List<string>();
        if (Directory.Exists(full))
        {
            Directory.CreateDirectory(Path.Combine(folder, rel));
            foreach (var dir in Directory.EnumerateDirectories(full, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(folder, Path.GetRelativePath(stickRoot, dir)));
            rels.AddRange(Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(stickRoot, f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        }
        else if (File.Exists(full)) rels.Add(rel);
        else throw new StickReadException($"não encontrei \"{rel}\"");

        var files = await CopyFilesAsync(stickRoot, folder, rels, progress, ct);
        var prefix = kind == BackupItemKind.OplFolder ? "opl:" : "stray:";
        return new BackupItem(prefix + rel, kind, null, null, null, null, null, files);
    }

    /// <summary>Rereads the backup (straight from the disk, never from memory) and returns the keys of the items that do not match.</summary>
    public async Task<IReadOnlyList<string>> VerifyAsync(string stickRoot, string folder, IReadOnlyList<BackupItem> items,
        bool stickSide, IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        long total = items.Sum(i => i.Files.Sum(f => f.SizeBytes));
        long done = 0;
        var clock = Stopwatch.StartNew();
        long lastReport = -ReportEveryMs;
        var bad = new List<string>();
        var buffer = new byte[VerifyBufferBytes];

        void Report(bool force)
        {
            var ms = clock.ElapsedMilliseconds;
            if (!force && ms - lastReport < ReportEveryMs) return;
            lastReport = ms;
            var s = clock.Elapsed.TotalSeconds;
            progress?.Report(new CopyProgress(done, total, s > 0 ? done / s : 0, VerifyStage));
        }

        foreach (var item in items)
        {
            bool ok = true;
            foreach (var f in item.Files)
            {
                ct.ThrowIfCancellationRequested();
                if (!ok) { done += f.SizeBytes; continue; }
                var path = Path.Combine(folder, f.RelativePath);
                try
                {
                    if (!File.Exists(path) || new FileInfo(path).Length != f.SizeBytes) ok = false;
                    else if (stickSide)
                    {
                        var onStick = Path.Combine(stickRoot, f.RelativePath);
                        if (!File.Exists(onStick) || new FileInfo(onStick).Length != f.SizeBytes) ok = false;
                    }
                    if (ok)
                    {
                        var sha = await Task.Run(() => HashUncached(path, buffer, n => { done += n; Report(false); }, ct), ct);
                        ok = string.Equals(sha, f.Sha256, StringComparison.OrdinalIgnoreCase);
                    }
                    else done += f.SizeBytes;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    ok = false;
                }
            }
            if (!ok) bad.Add(item.Key);
        }
        Report(true);
        return bad;
    }

    private static string HashUncached(string path, byte[] buffer, Action<int> counted, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stream = new UncachedReadStream(path);
        int got;
        while ((got = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, got);
            counted(got);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static void WriteManifest(string folder, BackupManifest m)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, BackupManifest.FileName);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(m, Json)));
            fs.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Null when the folder has no record, it cannot be read, or it was not written by this program.</summary>
    public static BackupManifest? ReadManifest(string folder)
    {
        var path = Path.Combine(folder, BackupManifest.FileName);
        try
        {
            if (!File.Exists(path)) return null;
            var m = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(path, Encoding.UTF8), Json);
            if (m is null || m.Program != BackupManifest.ProgramMark || m.Items is null || m.Stick is null) return null;
            return m;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    // ---- internals ----

    /// <summary>Copies each stick-relative file into the folder; on any failure removes everything this call created.</summary>
    private static async Task<IReadOnlyList<BackupFile>> CopyFilesAsync(string stickRoot, string folder,
        IReadOnlyList<string> relatives, IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        var sizes = new List<long>();
        foreach (var rel in relatives)
        {
            var src = Path.Combine(stickRoot, rel);
            try
            {
                if (!File.Exists(src)) throw new StickReadException($"falta o arquivo \"{rel}\"");
                sizes.Add(new FileInfo(src).Length);
            }
            catch (Exception e) when (e is not StickReadException && e is IOException or UnauthorizedAccessException)
            {
                throw new StickReadException(IoReason.Of(e), e);
            }
        }
        long total = sizes.Sum();

        var created = new List<string>();
        var result = new List<BackupFile>();
        try
        {
            long before = 0;
            for (int i = 0; i < relatives.Count; i++)
            {
                var finalPath = Path.Combine(folder, relatives[i]);
                var tmp = finalPath + PartSuffix;
                Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
                created.Add(tmp);
                var p = progress is null ? null : new Offset(progress, before, total);
                string sha;
                await using (var src = OpenOnStick(Path.Combine(stickRoot, relatives[i])))
                    sha = await GameCopier.CopyBytesAsync(src, tmp, sizes[i], p, CopyStage, ct);
                ct.ThrowIfCancellationRequested();
                File.Move(tmp, finalPath, overwrite: true);
                created.Remove(tmp);
                created.Add(finalPath);
                result.Add(new BackupFile(relatives[i], sizes[i], sha));
                before += sizes[i];
            }
        }
        catch
        {
            foreach (var path in created)
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
            }
            throw;
        }
        return result;
    }

    private static StickSource OpenOnStick(string path)
    {
        try
        {
            return new StickSource(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, VerifyBufferBytes,
                FileOptions.Asynchronous | FileOptions.SequentialScan));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickReadException(IoReason.Of(e), e);
        }
    }

    /// <summary>
    /// A file of the stick being read for the backup: a failed read comes out as <see cref="StickReadException"/>, so
    /// the job can tell "could not read the stick" from "could not write the backup".
    /// </summary>
    private sealed class StickSource(FileStream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            try { return inner.Read(buffer, offset, count); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new StickReadException(IoReason.Of(e), e); }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try { return await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new StickReadException(IoReason.Of(e), e); }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Path of <paramref name="path"/> under <paramref name="stickRoot"/>; refuses anything that is not inside it.</summary>
    private static string RelativeUnder(string stickRoot, string path)
    {
        var root = Path.GetFullPath(stickRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || full.Length == root.Length)
            throw new ArgumentException("Este caminho não está dentro do pendrive, então não entra no backup.", nameof(path));
        return full[root.Length..];
    }

    private sealed class Offset(IProgress<CopyProgress> inner, long before, long total) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress p) => inner.Report(p with { BytesDone = before + p.BytesDone, BytesTotal = total });
    }
}
