using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Art;

/// <summary>
/// The front cover of a game of another console in the base of covers of RetroArch (<c>libretro-thumbnails</c>): the console as the
/// base names it (<c>Nintendo - Nintendo 64</c>) and the name of the file without <c>.png</c> (<c>Super Mario 64 (USA)</c>). Both
/// follow <see cref="OtherConsoleCovers.IsConsole"/> and <see cref="OtherConsoleCovers.IsFileName"/>, or they never become an address.
/// </summary>
public sealed record OtherConsoleCover(string Console, string File);

/// <summary>What became of one cover: in the cache, not in the base (404 or 410), or could not be checked (network, time, limit).</summary>
public enum CoverFetch { Ok, NotFound, Failed }

/// <summary>
/// Covers of games of other consoles, one file at a time, at the moment they are needed, to the person's cache (stage 17, part 3;
/// the project's internal design notes). Nothing of the base goes into the
/// program or the repository. Only the person's cancellation throws.
/// <list type="bullet">
/// <item>A cover is a PNG. A short text naming another file of the same folder is a link (the base has many): it is followed, at most
/// <see cref="MaxHops"/> times.</item>
/// <item>The list of the names of one console (<see cref="NamesAsync"/>) is kept for <see cref="IndexMaxAge"/>; a renewal that fails
/// keeps the old one, and a refusal for too many requests (403, 429) is never kept as an empty list.</item>
/// </list>
/// </summary>
public sealed class OtherConsoleCovers
{
    /// <summary>The console of the Super Nintendo section, as the base names it.</summary>
    public const string SuperNintendo = "Nintendo - Super Nintendo Entertainment System";

    /// <summary>Links followed for one cover; a third is a failure.</summary>
    public const int MaxHops = 2;

    /// <summary>A link is a short text: more than this is not one.</summary>
    public const int MaxLinkBytes = 400;

    /// <summary>The list of names of the largest console is about 1 MB.</summary>
    public const long MaxIndexBytes = 8L * 1024 * 1024;

    public static readonly TimeSpan IndexMaxAge = TimeSpan.FromDays(30);

    /// <summary>The folder of the cache, under <c>&lt;cache&gt;/art</c>.</summary>
    public const string CacheFolder = "outros-consoles";

    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly IHttpSource _http;
    private readonly string _cacheDir;
    private readonly ArtSourceConfig _config;

    public OtherConsoleCovers(IHttpSource http) : this(http, AppPaths.CacheDir) { }

    public OtherConsoleCovers(IHttpSource http, string cacheDir, ArtSourceConfig? config = null)
    {
        _http = http;
        _cacheDir = cacheDir;
        _config = config ?? ArtSourceConfig.LoadDefault();
    }

    // ---- the rules of the names

    /// <summary>1 to 80 ASCII letters, digits, spaces, "-" and "."; not starting or ending with a space or a dot; no "..".</summary>
    public static bool IsConsole(string? console) =>
        console is { Length: >= 1 and <= 80 }
        && console.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '.')
        && console[0] is not (' ' or '.') && console[^1] is not (' ' or '.')
        && !console.Contains("..", StringComparison.Ordinal)
        && !IsDeviceName(console);

    /// <summary>A name Windows keeps for a device (CON, NUL, COM1…): it would be the name of a folder of the cache.</summary>
    private static bool IsDeviceName(string name)
    {
        var stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(stem[3]));
    }

    /// <summary>1 to 200 characters, no control character, none of <c>/ \ : * ? " &lt; &gt; |</c>, not starting with a dot, no <c>.png</c> at the end.</summary>
    public static bool IsFileName(string? file) =>
        file is { Length: >= 1 and <= 200 }
        && !file.Any(c => char.IsControl(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
        && file[0] != '.'
        && !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase);

    /// <summary>The repository of a console: each space becomes "_".</summary>
    public static string Repo(string console) => console.Replace(' ', '_');

    /// <summary>Where the cover is; null when the names break a rule or there is no pattern.</summary>
    public static Uri? CoverUri(ArtSourceConfig config, string console, string file) =>
        config.OtherConsoleCoverPattern is { } pattern && IsConsole(console) && IsFileName(file)
            ? new Uri(pattern.Replace("{repo}", Uri.EscapeDataString(Repo(console))).Replace("{file}", Uri.EscapeDataString(file)))
            : null;

    /// <summary>Where the list of names of a console is; null when the console breaks the rule or there is no pattern.</summary>
    public static Uri? IndexUri(ArtSourceConfig config, string console) =>
        config.OtherConsoleIndexPattern is { } pattern && IsConsole(console)
            ? new Uri(pattern.Replace("{repo}", Uri.EscapeDataString(Repo(console))))
            : null;

    /// <summary><c>&lt;cache&gt;/art/outros-consoles/&lt;repo&gt;/&lt;16 hex of the SHA-256 of the name&gt;.png</c>.</summary>
    public static string CachePathFor(string cacheDir, string console, string file) =>
        Path.Combine(cacheDir, "art", CacheFolder, Repo(console),
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(file)))[..16] + ".png");

    /// <summary><c>&lt;cache&gt;/art/outros-consoles/&lt;repo&gt;.nomes.json</c>.</summary>
    public static string IndexCachePathFor(string cacheDir, string console) =>
        Path.Combine(cacheDir, "art", CacheFolder, Repo(console) + ".nomes.json");

    /// <summary>The cover as an option of COV, marked so that the download follows links and the picture is always redrawn.</summary>
    public static ArtOption? Option(ArtSourceConfig config, string cacheDir, OtherConsoleCover cover) =>
        CoverUri(config, cover.Console, cover.File) is { } uri
            ? new ArtOption(ArtType.COV, uri, CachePathFor(cacheDir, cover.Console, cover.File)) { OtherConsole = cover }
            : null;

    // ---- one cover

    /// <summary>
    /// The cover in the cache (downloaded when missing) and where it is. A name that breaks a rule is "not found" (it never becomes an
    /// address). Only the person's cancellation throws.
    /// </summary>
    public async Task<(CoverFetch Outcome, string CachePath)> FetchAsync(string console, string file, CancellationToken ct)
    {
        if (CoverUri(_config, console, file) is not { } uri) return (CoverFetch.NotFound, "");
        var path = CachePathFor(_cacheDir, console, file);
        try
        {
            return (await FetchToCacheAsync(_http, uri, path, ct).ConfigureAwait(false), path);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
                                      || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return (CoverFetch.Failed, path);
        }
    }

    /// <summary>
    /// The cover of <paramref name="source"/> in <paramref name="cachePath"/>: the cache file when it still starts as a PNG, otherwise
    /// the download, following links in the same folder. 404 or 410 is "not found"; any other answer, "failed". Network errors throw
    /// (the caller counts them as failed).
    /// </summary>
    internal static async Task<CoverFetch> FetchToCacheAsync(IHttpSource http, Uri source, string cachePath, CancellationToken ct)
    {
        if (CachedPng(cachePath)) return CoverFetch.Ok;
        var uri = source;
        for (var hop = 0; ; hop++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await http.GetAsync(uri, ArtInstaller.MaxArtBytes, ct).ConfigureAwait(false);
            if (result.Status is 404 or 410) return CoverFetch.NotFound;
            if (!result.IsSuccess || result.Body is not { Length: > 0 } body) return CoverFetch.Failed;
            if (body.AsSpan().StartsWith(PngMagic))
            {
                ArtInstaller.WriteCache(cachePath, body);   // a spoiled file there is replaced, never kept beside it
                return CoverFetch.Ok;
            }
            if (hop >= MaxHops || LinkTarget(body) is not { } target) return CoverFetch.Failed;
            var next = new Uri(uri, Uri.EscapeDataString(target) + ".png");
            if (!SameFolder(uri, next)) return CoverFetch.Failed;
            uri = next;
        }
    }

    /// <summary>
    /// Takes a cover out of the cache, so that the next try downloads it again: for a file that starts as a PNG and still cannot be
    /// drawn (spoiled on the way or on the disk). Only a file of this cache; anything else is left alone. Never throws.
    /// </summary>
    public static void Forget(string cachePath)
    {
        try
        {
            // <cache>/art/outros-consoles/<repo>/<16 hex>.png, as CachePathFor makes it.
            var full = Path.GetFullPath(cachePath);
            var name = Path.GetFileNameWithoutExtension(full);
            if (Path.GetExtension(full) == ".png" && name.Length == 16 && name.All(char.IsAsciiHexDigit)
                && Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(full))) == CacheFolder)
                ArtInstaller.DropCache(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    /// <summary>True when the file is there and starts with the PNG signature.</summary>
    private static bool CachedPng(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[8];
            return stream.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8 && head.SequenceEqual(PngMagic);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The name a link points at, without <c>.png</c>: up to <see cref="MaxLinkBytes"/> bytes of valid UTF-8, one line (one newline at the
    /// end is tolerated), ending in <c>.png</c>, a valid file name without it. Null for anything else.
    /// </summary>
    internal static string? LinkTarget(byte[] body)
    {
        if (body.Length > MaxLinkBytes) return null;
        string text;
        try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(body); }
        catch (ArgumentException) { return null; }
        if (text.EndsWith("\r\n", StringComparison.Ordinal)) text = text[..^2];
        else if (text.EndsWith('\n')) text = text[..^1];
        if (text.Contains('\n') || text.Contains('\r') || !text.EndsWith(".png", StringComparison.Ordinal)) return null;
        var name = text[..^4];
        return IsFileName(name) ? name : null;
    }

    private static bool SameFolder(Uri a, Uri b) =>
        a.Scheme == b.Scheme && a.Authority == b.Authority && b.Query.Length == 0 && b.Fragment.Length == 0
        && string.Equals(a.AbsolutePath[..(a.AbsolutePath.LastIndexOf('/') + 1)], b.AbsolutePath[..(b.AbsolutePath.LastIndexOf('/') + 1)], StringComparison.Ordinal);

    // ---- the list of names of a console

    /// <summary>
    /// The names of the covers of a console, without <c>.png</c>: the kept list when under <see cref="IndexMaxAge"/>, otherwise a new
    /// download; when that fails, the old list. Empty when the base does not have the console; null when there is no list and the
    /// network failed (then try again later). Only the person's cancellation throws.
    /// </summary>
    public async Task<IReadOnlyList<string>?> NamesAsync(string console, CancellationToken ct)
    {
        if (IndexUri(_config, console) is not { } uri) return [];
        var file = IndexCachePathFor(_cacheDir, console);
        var cached = ReadIndexCache(file, out var age);
        if (cached is not null && age < IndexMaxAge) return cached;
        try
        {
            ct.ThrowIfCancellationRequested();
            var result = await _http.GetAsync(uri, MaxIndexBytes, ct).ConfigureAwait(false);
            if (result.Status is 404 or 410) return cached ?? [];
            if (result is { Status: 200, Body: { Length: > 0 } body } && ParseIndex(body) is { } names)
            {
                TryWriteIndexCache(file, names);
                return names;
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
                                      || (e is OperationCanceledException && !ct.IsCancellationRequested)) { }
        return cached;   // 403 and 429 (too many requests) land here: never an empty list kept
    }

    /// <summary>
    /// The names of the answer of the index: the <c>path</c> of each <c>blob</c> ending in <c>.png</c>, without it, that follows
    /// <see cref="IsFileName"/>. A cut list (<c>truncated</c>) is used as it came. Null when the answer is not the index.
    /// </summary>
    internal static IReadOnlyList<string>? ParseIndex(byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("tree", out var tree) || tree.ValueKind != JsonValueKind.Array) return null;
            var names = new List<string>();
            foreach (var entry in tree.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "blob"
                    || !entry.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String
                    || path.GetString() is not { } name || !name.EndsWith(".png", StringComparison.Ordinal)) continue;
                if (IsFileName(name[..^4])) names.Add(name[..^4]);
            }
            return names;
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private sealed record IndexFile(List<string>? Nomes);

    private static List<string>? ReadIndexCache(string file, out TimeSpan age)
    {
        age = TimeSpan.MaxValue;
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > MaxIndexBytes) return null;
            age = DateTime.UtcNow - File.GetLastWriteTimeUtc(file);
            if (age < TimeSpan.Zero) age = TimeSpan.MaxValue;   // a clock set back must not keep an old list forever
            var names = JsonSerializer.Deserialize<IndexFile>(File.ReadAllBytes(file))?.Nomes;
            return names?.Where(IsFileName).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static void TryWriteIndexCache(string file, IReadOnlyList<string> names)
    {
        try { ArtInstaller.WriteCache(file, JsonSerializer.SerializeToUtf8Bytes(new IndexFile([.. names]))); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
