using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Snes;

/// <summary>A translation could not be downloaded or used; the message says what to do.</summary>
public sealed class TranslationException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>What became of the list of translations: read, not reachable (no internet, or not published yet), of a newer program, or damaged.</summary>
public enum TranslationListState { Ok, Unavailable, TooNew, Broken }

/// <summary>The list of translations of this run. <c>Notice</c> is only for what the person can act on (update, or wait for a fixed list).</summary>
public sealed record TranslationList(IReadOnlyList<CatalogTranslation> Entries, TranslationListState State)
{
    public static TranslationList Unavailable { get; } = new([], TranslationListState.Unavailable);

    public string? Notice => State switch
    {
        TranslationListState.TooNew => TranslationCatalog.TooNewText,
        TranslationListState.Broken => TranslationCatalog.UnreadableText,
        _ => null,
    };
}

/// <summary>A downloaded and checked patch in the program's cache, and the text of its read-me when the zip had one.</summary>
public sealed record PatchFile(string PatchPath, string? ReadMe);

/// <summary>
/// The translations catalogue on the internet (stage 15), with the cache of the program (<c>cache\traducoes</c>): the list,
/// kept for a day, and each patch, downloaded from the original source only, checked by size and SHA-256 (also when it comes from
/// the cache) and opened in memory. Nothing about the person goes in a request; nothing is written outside the cache.
/// </summary>
public sealed class Translations(IHttpSource http, string cacheDir)
{
    /// <summary>The list changes seldom; a day keeps the program from asking at every start.</summary>
    public static readonly TimeSpan MaxCacheAge = TimeSpan.FromDays(1);

    /// <summary>The list is a bonus: a slow server must not hold the section.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    public const int MaxReadMeChars = 20_000;
    private const long MaxReadMeBytes = 256 * 1024;
    private const int MaxZipEntries = 200;

    private const string ListFile = "catalogo.json";

    private string Folder => Path.Combine(cacheDir, "traducoes");

    // ---- the list

    /// <summary>
    /// The list kept when it is under a day old; otherwise a new download; without one, the old list. Never fails for lack of
    /// internet or a bad answer (then <see cref="TranslationListState.Unavailable"/>); only the person's cancellation throws.
    /// </summary>
    public async Task<TranslationList> ListAsync(CancellationToken ct)
    {
        var file = Path.Combine(Folder, ListFile);
        var cached = ReadList(file, out var age);
        if (cached is not null && age < MaxCacheAge) return new(cached, TranslationListState.Ok);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Patience);
        try
        {
            var result = await http.GetAsync(TranslationCatalog.Address, TranslationCatalog.MaxCatalogBytes, limit.Token).ConfigureAwait(false);
            // A list that ended somewhere else (a hotel's Wi-Fi, a redirect) is not the catalogue.
            if (result is { Status: 200, Body: { Length: > 0 } body }
                && (result.FinalUri is null || TranslationCatalog.IsAllowed(result.FinalUri, TranslationCatalog.AllowedHosts)))
            {
                try
                {
                    var fresh = TranslationCatalog.Parse(body);
                    TryWrite(file, body);
                    return new(fresh, TranslationListState.Ok);
                }
                catch (TranslationCatalogException e)
                {
                    // The list of before still serves: saying that there is none would contradict the screen.
                    if (cached is not null) return new(cached, TranslationListState.Ok);
                    return new([], e.TooNew ? TranslationListState.TooNew : TranslationListState.Broken);
                }
            }
        }
        catch (HttpRequestException) { }
        catch (IOException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return cached is null ? TranslationList.Unavailable : new(cached, TranslationListState.Ok);
    }

    private static IReadOnlyList<CatalogTranslation>? ReadList(string file, out TimeSpan age)
    {
        age = TimeSpan.MaxValue;
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > TranslationCatalog.MaxCatalogBytes) return null;
            age = DateTime.UtcNow - File.GetLastWriteTimeUtc(file);
            if (age < TimeSpan.Zero) age = TimeSpan.MaxValue;   // a clock set back must not keep an old list forever
            return TranslationCatalog.Parse(File.ReadAllBytes(file));
        }
        catch (TranslationCatalogException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    // ---- one patch

    /// <summary>
    /// The patch of <paramref name="translation"/>, from the cache when it is there and still the same, else downloaded. Throws
    /// <see cref="TranslationException"/> with what to do; <paramref name="progress"/> gets 0..1.
    /// </summary>
    public async Task<PatchFile> DownloadAsync(CatalogTranslation translation, IProgress<double>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var d = translation.Download ?? throw new InvalidOperationException(Texts.Translations_NotAllowed);
        // Checked again here: the record may not have come from the catalogue's reader.
        if (!TranslationCatalog.IsAllowed(d.Url, d.Hosts) || d.Bytes is <= 0 or > TranslationCatalog.MaxDownloadBytes
            || d.Sha256.Length != 64 || !d.Sha256.All(char.IsAsciiHexDigit) || d.Kind is not ("bps" or "ips" or "zip"))
            throw new TranslationException(Texts.Translations_NotAllowed);

        var raw = Path.Combine(Folder, d.Sha256.ToLowerInvariant() + ".baixado");
        var body = ReadSame(raw, d);
        if (body is null)
        {
            body = await GetAsync(translation, d, progress, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            Write(raw, body);
        }
        var (patch, extension, readMe) = Unpack(body, d.Kind);
        var patchPath = Path.Combine(Folder, d.Sha256.ToLowerInvariant() + extension);
        if (!Same(patchPath, patch)) Write(patchPath, patch);
        progress?.Report(1);
        return new PatchFile(patchPath, readMe);
    }

    private async Task<byte[]> GetAsync(CatalogTranslation translation, TranslationDownload d, IProgress<double>? progress, CancellationToken ct)
    {
        HttpResult result;
        try
        {
            var counted = progress is null ? null : new Bytes(n => progress.Report(Math.Min(1, (double)n / d.Bytes)));
            result = await http.GetAsync(d.Url, d.Bytes, ct, counted).ConfigureAwait(false);
        }
        catch (HttpTooLargeException) { throw NotTheSame(translation); }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new TranslationException(Texts.Translations_Offline, e);
        }
        // Where the download really ended is checked before anything else: a file from elsewhere never reaches the disk.
        if (result.FinalUri is { } final && !TranslationCatalog.IsAllowed(final, d.Hosts)) throw new TranslationException(Texts.Translations_Elsewhere);
        if (!result.IsSuccess || result.Body is not { } body) throw new TranslationException(TextFormat.With(Texts.Translations_Gone, result.Status));
        if (!IsSame(body, d)) throw NotTheSame(translation);
        return body;
    }

    private static TranslationException NotTheSame(CatalogTranslation t) => new(TextFormat.With(Texts.Translations_NotTheSame, t.Game));

    private static bool IsSame(byte[] body, TranslationDownload d) =>
        body.LongLength == d.Bytes && Convert.ToHexString(SHA256.HashData(body)).Equals(d.Sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>The file kept in the cache when it is still exactly the one of the catalogue; a changed one is thrown away.</summary>
    private static byte[]? ReadSame(string file, TranslationDownload d)
    {
        try
        {
            if (!File.Exists(file)) return null;
            if (new FileInfo(file).Length == d.Bytes && File.ReadAllBytes(file) is var bytes && IsSame(bytes, d)) return bytes;
            File.Delete(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    private static bool Same(string file, byte[] bytes)
    {
        try { return File.Exists(file) && new FileInfo(file).Length == bytes.LongLength && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // ---- what is inside

    private static readonly byte[] Ips = "PATCH"u8.ToArray();
    private static readonly byte[] Bps = "BPS1"u8.ToArray();

    /// <summary>The patch (with its extension) and the read-me; a zip is read in memory and never extracted to disk.</summary>
    internal static (byte[] Patch, string Extension, string? ReadMe) Unpack(byte[] body, string kind)
    {
        if (kind != "zip")
        {
            var extension = "." + kind;
            return Fits(body, extension) ? (body, extension, null) : throw new TranslationException(Texts.Translations_WrongKind);
        }
        try
        {
            using var zip = new ZipArchive(new MemoryStream(body, writable: false), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxZipEntries) throw new TranslationException(Texts.Translations_BadZip);
            if (zip.Entries.Any(e => Suspicious(e.FullName))) throw new TranslationException(Texts.Translations_ZipPath);
            var files = zip.Entries.Where(e => e.Name.Length > 0).ToList();
            var patches = files.Where(e => RomPatch.IsKnown(e.Name)).ToList();
            if (patches.Count == 0) throw new TranslationException(Texts.Translations_ZipNoPatch);
            if (patches.Count > 1) throw new TranslationException(Texts.Translations_ZipManyPatches);
            var entry = patches[0];
            var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
            var patch = Read(entry, RomPatch.MaxPatchBytes, cut: false) ?? throw new TranslationException(RomPatch.TooBigText);
            if (!Fits(patch, extension)) throw new TranslationException(Texts.Translations_WrongKind);
            var texts = files.Where(e => Path.GetExtension(e.Name).Equals(".txt", StringComparison.OrdinalIgnoreCase)).ToList();
            var readMe = texts.FirstOrDefault(e => e.Name.Contains("leia", StringComparison.OrdinalIgnoreCase)
                || e.Name.Contains("readme", StringComparison.OrdinalIgnoreCase)) ?? texts.FirstOrDefault();
            return (patch, extension, readMe is null ? null : ReadMeText(Read(readMe, MaxReadMeBytes, cut: true)!));
        }
        catch (InvalidDataException e) { throw new TranslationException(Texts.Translations_BadZip, e); }
        catch (NotSupportedException e) { throw new TranslationException(Texts.Translations_BadZip, e); }   // encrypted or an unknown method
    }

    private static bool Fits(byte[] patch, string extension) =>
        patch.AsSpan().StartsWith(extension == ".bps" ? Bps : Ips);

    /// <summary>A name that climbs out of a folder, starts at a root or names a drive: the zip is not one to trust.</summary>
    private static bool Suspicious(string fullName)
    {
        var name = fullName.Replace('\\', '/');
        return name.StartsWith('/') || name.Contains(':') || name.Split('/').Any(part => part == "..")
            || name.Any(TranslationCatalog.IsHidden);
    }

    /// <summary>The bytes of the entry up to <paramref name="max"/> (the size the zip declares is not trusted); past it, null or the first part.</summary>
    private static byte[]? Read(ZipArchiveEntry entry, long max, bool cut)
    {
        using var s = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int got;
        while ((got = s.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + got > max)
            {
                if (!cut) return null;
                buffer.Write(chunk, 0, (int)(max - buffer.Length));
                break;
            }
            buffer.Write(chunk, 0, got);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// The read-me as text: UTF-8 when it is valid, otherwise Windows-1252 (old translations were written in it); without control or
    /// direction characters, and cut when it is very long.
    /// </summary>
    internal static string ReadMeText(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes); }
        text = text.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n');
        var clean = new StringBuilder(Math.Min(text.Length, MaxReadMeChars));
        foreach (var c in text)
        {
            if (c is not ('\n' or '\t') && TranslationCatalog.IsHidden(c)) continue;
            if (clean.Length == MaxReadMeChars) return clean.Append('…').ToString();
            clean.Append(c);
        }
        return clean.ToString().Trim();
    }

    // ---- the cache

    /// <summary>Written whole or not at all (a temporary file, then moved): a half file is never taken for a checked one.</summary>
    private void Write(string file, byte[] bytes)
    {
        var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (Exception f) when (f is IOException or UnauthorizedAccessException) { }
            throw new TranslationException(Texts.Translations_CacheFailed, e);
        }
    }

    private void TryWrite(string file, byte[] bytes)
    {
        try { Write(file, bytes); }
        catch (TranslationException) { }   // the list is used anyway; it is only asked again next time
    }

    private sealed class Bytes(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
