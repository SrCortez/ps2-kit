using System.Text.Json;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Games;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Art;

/// <summary>Finds which art images exist for a game, remembering the answers (also "does not exist") for 30 days.</summary>
public sealed class ArtCatalog
{
    public static readonly TimeSpan MaxCacheAge = TimeSpan.FromDays(30);
    private const int Parallelism = 4;

    private readonly IHttpSource _http;
    private readonly string _cacheDir;
    private readonly ArtSourceConfig _config;

    public ArtCatalog(IHttpSource http) : this(http, AppPaths.CacheDir) { }

    public ArtCatalog(IHttpSource http, string cacheDir, ArtSourceConfig? config = null)
    {
        _http = http;
        _cacheDir = cacheDir;
        _config = config ?? ArtSourceConfig.LoadDefault();
    }

    public static string GameCacheDir(string cacheDir, GameCode code) => Path.Combine(cacheDir, "art", code.Value);

    public sealed record Entry(bool Exists, DateTime Checked);

    /// <summary>
    /// Options per slot plus the slots that could not be checked (<see cref="Unreachable"/>: network failure or
    /// timeout). A slot with no options that is not unreachable is one the art source does not have.
    /// </summary>
    public sealed record Lookup(IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>> Options, IReadOnlySet<ArtType> Unreachable);

    /// <summary>
    /// Slots with at least one existing image. A network failure leaves the affected slot without options
    /// (and is not cached); it never throws, except when the user cancels.
    /// </summary>
    public async Task<IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>>> GetOptionsAsync(GameCode code, CancellationToken ct) =>
        (await LookupAsync(code, ct).ConfigureAwait(false)).Options;

    /// <summary>Like <see cref="GetOptionsAsync"/>, also telling which empty slots are empty only because the check failed.</summary>
    public async Task<Lookup> LookupAsync(GameCode code, CancellationToken ct)
    {
        var dir = GameCacheDir(_cacheDir, code);
        var cacheFile = Path.Combine(dir, "exists.json");
        var cache = LoadCache(cacheFile);
        var changed = false;
        var gate = new object();
        var results = new Dictionary<string, bool?>(); // url -> exists (null = unknown)
        using var sem = new SemaphoreSlim(Parallelism);

        async Task<bool?> ProbeAsync(Uri uri)
        {
            var key = uri.ToString();
            lock (gate)
            {
                if (results.TryGetValue(key, out var done)) return done;
                if (cache.TryGetValue(key, out var e) && e.Checked <= DateTime.UtcNow && DateTime.UtcNow - e.Checked < MaxCacheAge)
                    return results[key] = e.Exists;
            }
            await sem.WaitAsync(ct).ConfigureAwait(false);
            bool? answer;
            try
            {
                answer = await _http.ExistsAsync(uri, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException) { answer = null; }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { answer = null; }
            finally { sem.Release(); }
            lock (gate)
            {
                results[key] = answer;
                if (answer is { } a) { cache[key] = new Entry(a, DateTime.UtcNow); changed = true; }
            }
            return answer;
        }

        IEnumerable<Uri> Variations(string prefix) =>
            Enumerable.Range(0, _config.MaxVariations).Select(i => _config.FullSetUri(code, $"{prefix}_{i:00}"));

        var singles = new[] { ArtType.COV, ArtType.COV2, ArtType.ICO, ArtType.LAB, ArtType.LGO };
        var singleUris = singles.ToDictionary(t => t, t => _config.FullSetUri(code, t.ToString()));
        var scrUris = Variations("SCR").ToList();
        var bgUris = Variations("BG").ToList();

        var all = singleUris.Values.Concat(scrUris).Concat(bgUris).ToList();
        await Task.WhenAll(all.Select(ProbeAsync)).ConfigureAwait(false);

        var map = new Dictionary<ArtType, IReadOnlyList<ArtOption>>();
        void Add(ArtType slot, IEnumerable<Uri> uris)
        {
            var list = uris.Select(u => new ArtOption(slot, u, Path.Combine(dir, Path.GetFileName(u.LocalPath)))).ToList();
            if (list.Count > 0) map[slot] = list;
        }

        var unreachable = new HashSet<ArtType>();
        bool Unknown(Uri u) => results[u.ToString()] is null;

        foreach (var t in singles)
        {
            var answer = results[singleUris[t].ToString()];
            if (answer == true) { Add(t, [singleUris[t]]); continue; }
            if (t != ArtType.COV)
            {
                if (answer is null) unreachable.Add(t);
                continue;
            }
            if (_config.FrontFallbackPattern.Length == 0)
            {
                if (answer is null) unreachable.Add(t); // no fallback source (PS1): only the full set counts
                continue;
            }
            var fb = _config.FrontFallbackUri(code);
            var fbAnswer = await ProbeAsync(fb).ConfigureAwait(false);
            if (fbAnswer == true) Add(t, [fb]);
            else if (answer is null || fbAnswer is null) unreachable.Add(t);
        }

        var scr = scrUris.Where(u => results[u.ToString()] == true).ToList();
        if (scr.Count > 0) { Add(ArtType.SCR, scr); Add(ArtType.SCR2, scr); }
        if (scrUris.Any(Unknown))
        {
            // A screenshot that could not be checked may exist: SCR (none found) or SCR2 (fewer than two) is unknown.
            if (scr.Count == 0) unreachable.Add(ArtType.SCR);
            if (scr.Count < 2) unreachable.Add(ArtType.SCR2);
        }
        var bg = bgUris.Where(u => results[u.ToString()] == true).ToList();
        Add(ArtType.BG, bg);
        if (bg.Count == 0 && bgUris.Any(Unknown)) unreachable.Add(ArtType.BG);

        if (changed) SaveCache(cacheFile, cache);
        return new Lookup(map, unreachable);
    }

    /// <summary>
    /// The art made for a mod (<see cref="ModArt"/>) as options of <paramref name="code"/>: one per file, with the SHA-256 and size it
    /// must have. Nothing is asked of the network here; the download checks each file. The cache file is in the folder of
    /// <paramref name="code"/>, named with the start of the SHA-256, so art changed in the list never uses the old file.
    /// </summary>
    public Lookup OwnArt(GameCode code, ModArt art)
    {
        var dir = GameCacheDir(_cacheDir, code);
        var map = art.Files.ToDictionary(f => f.Type, f => (IReadOnlyList<ArtOption>)
        [
            new ArtOption(f.Type, ModArtList.ArtUri(art.Folder, f.Type), Path.Combine(dir, $"mod-{f.Type}-{f.Sha256[..16]}.png"))
            {
                Sha256 = f.Sha256,
                Bytes = f.Bytes,
            },
        ]);
        return new Lookup(map, new HashSet<ArtType>());
    }

    /// <summary>
    /// The cover of a game of another console (<see cref="OtherConsoleCovers"/>) as the option of COV; no option when the names break a
    /// rule or the configuration has no such base. Nothing is asked of the network here.
    /// </summary>
    public Lookup OtherConsoleArt(OtherConsoleCover cover)
    {
        var map = new Dictionary<ArtType, IReadOnlyList<ArtOption>>();
        if (OtherConsoleCovers.Option(_config, _cacheDir, cover) is { } option) map[ArtType.COV] = [option];
        return new Lookup(map, new HashSet<ArtType>());
    }

    private static Dictionary<string, Entry> LoadCache(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                var raw = JsonSerializer.Deserialize<Dictionary<string, Entry?>>(File.ReadAllText(file));
                return raw?.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!) ?? new();
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }

    private static void SaveCache(string file, Dictionary<string, Entry> cache)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cache));
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
