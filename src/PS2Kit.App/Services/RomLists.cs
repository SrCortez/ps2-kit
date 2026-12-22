using PS2Kit.Core.Net;
using PS2Kit.Core.Redump;

namespace PS2Kit.App.Services;

/// <summary>
/// The lists of original discs and cartridges (PS2, PS1, Super Nintendo), kept in the program's data folder. One for the whole
/// program, so a list downloaded or chosen on one screen is the one every screen uses. A list is downloaded only when the person
/// asks (from libretro-database), or chosen from a file; nothing of them comes with the program.
/// </summary>
public class RomLists(string folder, IHttpSource? http)
{
    private readonly object _lock = new();
    private readonly Dictionary<string, (DateTime At, RedumpList List)> _cache = new();

    private RedumpStore Store(RomListKind kind) => new(folder, kind);

    /// <summary>The kept list, or null when none. Read again only when the file changed. Throws <see cref="RedumpListException"/> when it no longer reads.</summary>
    public virtual RedumpList? Load(RomListKind kind, CancellationToken ct = default)
    {
        var store = Store(kind);
        if (store.SavedAtUtc is not { } at) return null;
        lock (_lock)
            if (_cache.TryGetValue(kind.Key, out var c) && c.At == at) return c.List;
        var list = store.Load(ct);
        if (list is not null) lock (_lock) _cache[kind.Key] = (at, list);
        return list;
    }

    /// <summary>Checks the chosen file and keeps a copy. Throws <see cref="RedumpListException"/> with the text to show.</summary>
    public virtual RedumpList Import(RomListKind kind, string path, CancellationToken ct = default) => Remember(kind, Store(kind).Import(path, ct));

    /// <summary>Downloads the list from libretro-database and keeps it. Throws <see cref="HttpRequestException"/> or <see cref="RedumpListException"/>.</summary>
    public virtual async Task<RedumpList> DownloadAsync(RomListKind kind, CancellationToken ct)
    {
        if (http is null) throw new InvalidOperationException("No HTTP source.");
        return Remember(kind, await Store(kind).DownloadAsync(http, ct).ConfigureAwait(false));
    }

    private RedumpList Remember(RomListKind kind, RedumpList list)
    {
        if (Store(kind).SavedAtUtc is { } at) lock (_lock) _cache[kind.Key] = (at, list);
        return list;
    }
}
