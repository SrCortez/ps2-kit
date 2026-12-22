using System.Text;
using PS2Kit.Core.Art;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Games;

/// <summary>Game titles by disc code, from the community PS2_LIST.csv (downloaded, never embedded).</summary>
public sealed class TitleDatabase : ITitleSearch
{
    public const string DefaultUrl =
        "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2_LIST.csv";

    public static readonly TimeSpan MaxCacheAge = TimeSpan.FromDays(30);

    /// <summary>Ceiling for the list (it has well under 1 MB): more than this is not the title list.</summary>
    public const long MaxListBytes = 16L * 1024 * 1024;

    // Cache dirs whose download already failed in this process while a stale cache existed.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> OfflineWithStale = new();

    /// <summary>Forgets remembered download failures (tests, or a "try again" button).</summary>
    public static void ResetNetworkFailureMemory() => OfflineWithStale.Clear();

    private readonly Dictionary<GameCode, string> _titles;

    private TitleDatabase(Dictionary<GameCode, string> titles) => _titles = titles;

    public int Count => _titles.Count;

    private Func<CancellationToken, Task<ModArtList>>? _loadMods;
    private ModArtList? _mods;

    /// <summary>The same titles, with the list of mods, loaded the first time it is asked for and kept (a failed download too: one try per run).</summary>
    public TitleDatabase WithMods(Func<CancellationToken, Task<ModArtList>> load) => new(_titles) { _loadMods = load };

    /// <inheritdoc/>
    public async Task<ModArtList> ModsAsync(CancellationToken ct) =>
        _mods ??= _loadMods is null ? ModArtList.Empty : await _loadMods(ct).ConfigureAwait(false);

    public string? Find(GameCode code) => _titles.TryGetValue(code, out var t) ? t : null;

    private Dictionary<string, List<GameCode>>? _byTitle;

    /// <inheritdoc/>
    public IReadOnlyList<GameCode> CodesWithTitle(string title)
    {
        var key = TitleKey.Normalize(title);
        if (key.Length == 0) return [];
        var index = _byTitle ??= BuildTitleIndex(_titles);
        return index.TryGetValue(key, out var codes) ? codes : [];
    }

    private static Dictionary<string, List<GameCode>> BuildTitleIndex(Dictionary<GameCode, string> titles)
    {
        var index = new Dictionary<string, List<GameCode>>(StringComparer.Ordinal);
        foreach (var (code, title) in titles)
        {
            var key = TitleKey.Normalize(title);
            if (key.Length == 0) continue;
            if (!index.TryGetValue(key, out var list)) index[key] = list = [];
            list.Add(code);
        }
        return index;
    }

    public static Task<TitleDatabase> LoadAsync(IHttpSource http, CancellationToken ct) =>
        LoadAsync(http, AppPaths.CacheDir, ct);

    /// <summary>Uses the cache when under 30 days old; otherwise downloads. Offline with no cache gives an empty database.</summary>
    public static async Task<TitleDatabase> LoadAsync(IHttpSource http, string cacheDir, CancellationToken ct)
    {
        var file = Path.Combine(cacheDir, "titles", "PS2_LIST.csv");
        var cached = File.Exists(file) ? ReadCache(file) : null;

        // A date in the future (the clock was ahead when the file was written) must not keep an old list for good.
        var age = cached is null ? TimeSpan.MaxValue : DateTime.UtcNow - File.GetLastWriteTimeUtc(file);
        if (age >= TimeSpan.Zero && age < MaxCacheAge)
            return Parse(cached!);

        if (cached is not null && OfflineWithStale.ContainsKey(cacheDir)) return Parse(cached);

        try
        {
            var address = new Uri(DefaultUrl);
            var result = await http.GetAsync(address, MaxListBytes, ct).ConfigureAwait(false);
            if (result.Status == 200 && result.CameFrom(address) && result.Body is { Length: > 0 } body)
            {
                // Only trust (and cache) a body that really is a title list, not a captive-portal page.
                var parsed = Parse(body);
                if (parsed.Count > 0)
                {
                    TryWriteCache(file, body);
                    return parsed;
                }
            }
        }
        catch (HttpRequestException)
        {
            // Offline or GitHub down: fall back to a stale cache, or an empty database.
            if (cached is not null) OfflineWithStale[cacheDir] = true;
        }

        return cached is not null ? Parse(cached) : new TitleDatabase(new());
    }

    private static byte[]? ReadCache(string file)
    {
        try { return File.ReadAllBytes(file); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static void TryWriteCache(string file, byte[] body)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(tmp, body);
            File.Move(tmp, file, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static TitleDatabase Parse(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes).TrimStart((char)0xFEFF);
        var titles = new Dictionary<GameCode, string>();
        int idCol = 0, id2Col = 1, titleCol = 2;

        foreach (var row in ReadRows(text))
        {
            if (row.Count == 0) continue;
            var first = row[0].Trim();
            if (first.StartsWith("sep=", StringComparison.OrdinalIgnoreCase)) continue;
            if (first.Equals("ID", StringComparison.OrdinalIgnoreCase))
            {
                idCol = row.FindIndex(c => c.Trim().Equals("ID", StringComparison.OrdinalIgnoreCase));
                id2Col = row.FindIndex(c => c.Trim().Equals("ID2", StringComparison.OrdinalIgnoreCase));
                titleCol = row.FindIndex(c => c.Trim().Equals("Title", StringComparison.OrdinalIgnoreCase));
                if (titleCol < 0) titleCol = 2;
                continue;
            }
            if (titleCol >= row.Count) continue;
            var title = row[titleCol].Trim();
            if (title.Length == 0) continue;

            GameCode code = default;
            if ((id2Col >= 0 && id2Col < row.Count && GameCode.TryParse(row[id2Col], out code)) ||
                (idCol >= 0 && idCol < row.Count && GameCode.TryParse(row[idCol], out code)))
                titles.TryAdd(code, title);
        }
        return new TitleDatabase(titles);
    }

    /// <summary>RFC 4180-style reader: quoted fields, doubled quotes, commas and newlines inside quotes.</summary>
    private static IEnumerable<List<string>> ReadRows(string text)
    {
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var any = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': inQuotes = true; any = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); any = true; break;
                case '\r': break;
                case '\n':
                    if (any || field.Length > 0) { row.Add(field.ToString()); yield return row; }
                    row = new List<string>(); field.Clear(); any = false;
                    break;
                default: field.Append(c); any = true; break;
            }
        }
        if (any || field.Length > 0) { row.Add(field.ToString()); yield return row; }
    }
}
