using PS2Kit.Core.Art;

namespace PS2Kit.Core.Games;

/// <summary>The title list searched by title too: the codes of a game under its other codes (see <see cref="TitleKey"/>).</summary>
public interface ITitleSearch : ITitleLookup
{
    /// <summary>Every code whose title has the same <see cref="TitleKey.Normalize"/> as <paramref name="title"/>; empty when that is empty.</summary>
    IReadOnlyList<GameCode> CodesWithTitle(string title);

    /// <summary>
    /// The list of mods and translations that changed the disc code; empty when there is none. It may be downloaded here, so ask only
    /// when a game has no art of its own: nothing else has to wait for it. Only the user's cancellation throws.
    /// </summary>
    Task<ModArtList> ModsAsync(CancellationToken ct) => Task.FromResult(ModArtList.Empty);
}
