using PS2Kit.Core.Art;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Games;

/// <summary>
/// The one owner of the title list for a run of the program: loaded (from the cache, or downloaded) on first use and
/// kept. A list that came back empty (no internet and no cache) is handed over but not kept: the download is tried
/// again later, so the names come back by themselves when the internet does.
/// </summary>
public sealed class SharedTitles
{
    /// <summary>How long an empty answer stands before the download is tried again: adding many games must not ask once per game.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

    private readonly Func<CancellationToken, Task<TitleDatabase>> _load;
    private readonly Func<DateTimeOffset> _now;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private TitleDatabase? _titles;
    private (TitleDatabase Empty, DateTimeOffset At)? _failed;

    public SharedTitles(IHttpSource http) : this(ct => LoadAsync(http, AppPaths.CacheDir, ct), () => DateTimeOffset.UtcNow) { }

    /// <summary>The titles, with the list of mods behind them: that one is only downloaded when a game without art asks for it.</summary>
    internal static async Task<TitleDatabase> LoadAsync(IHttpSource http, string cacheDir, CancellationToken ct) =>
        (await TitleDatabase.LoadAsync(http, cacheDir, ct).ConfigureAwait(false)).WithMods(c => ModArtList.LoadAsync(http, cacheDir, c));

    public SharedTitles(Func<CancellationToken, Task<TitleDatabase>> load, Func<DateTimeOffset> now)
    {
        _load = load;
        _now = now;
    }

    public async Task<TitleDatabase> GetAsync(CancellationToken ct)
    {
        if (_titles is { } ready) return ready;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_titles is { } loaded) return loaded;
            if (_failed is { } failed && _now() >= failed.At && _now() - failed.At < RetryAfter) return failed.Empty;

            var titles = await _load(ct).ConfigureAwait(false);
            if (titles.Count > 0)
            {
                _titles = titles;
                _failed = null;
            }
            else
            {
                _failed = (titles, _now());
            }
            return titles;
        }
        finally { _gate.Release(); }
    }
}
