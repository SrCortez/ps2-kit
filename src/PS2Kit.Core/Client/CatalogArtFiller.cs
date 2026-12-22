using PS2Kit.Core.Art;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Client;

/// <summary>
/// The real <see cref="IArtFiller"/>: the automatic pick of the Jogos screen, limited to the types asked for, and the
/// art the technician chose by hand (the same steps as the App's <c>ArtSelection.ApplyAsync</c>, ruling F7).
/// </summary>
/// <param name="titles">The title list, to borrow the art of the same game under another code (<see cref="ArtByTitle"/>);
/// null: only the game's own code.</param>
public sealed class CatalogArtFiller(ArtCatalog catalog, ArtInstaller installer,
    Func<CancellationToken, Task<ITitleSearch?>>? titles = null) : IArtFiller
{
    /// <summary>
    /// Downloads one image for each type in <paramref name="missing"/> and nothing else: art already on the drive is
    /// never touched. A type the source does not have is in <see cref="ArtResult.NotFound"/>; one that could not be
    /// checked or fetched is in <see cref="ArtResult.Failed"/>. Only the user's cancellation throws.
    /// </summary>
    public Task<ArtResult> FillMissingAsync(GameCode code, string driveRoot, IReadOnlySet<ArtType> missing, CancellationToken ct) =>
        FillAsync(catalog, installer, code, code.Value, driveRoot, missing, ct);

    /// <summary>
    /// <see cref="FillMissingAsync(GameCode, string, IReadOnlySet{ArtType}, CancellationToken)"/>, and when the source has no
    /// art at all for the code, the art of the game with the same <paramref name="title"/> under another code (see
    /// <see cref="ArtByTitle"/>), written with <paramref name="code"/>; <see cref="ArtResult.BorrowedFrom"/> says which.
    /// </summary>
    public async Task<ArtResult> FillMissingAsync(GameCode code, string? title, string driveRoot, IReadOnlySet<ArtType> missing,
        CancellationToken ct)
    {
        var list = missing.Count == 0 ? null : await LoadTitlesAsync(titles, ct).ConfigureAwait(false);
        return await FillAsync(catalog, installer, code, code.Value, driveRoot, missing, ct, title, list).ConfigureAwait(false);
    }

    /// <summary>The title list, or null when there is none or it could not be had: borrowing is a bonus, never a failure.</summary>
    internal static async Task<ITitleSearch?> LoadTitlesAsync(Func<CancellationToken, Task<ITitleSearch?>>? titles, CancellationToken ct)
    {
        if (titles is null) return null;
        try { return await titles(ct).ConfigureAwait(false); }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>
    /// <see cref="FillMissingAsync"/> with any catalog (the PS1 one too) and the art written as
    /// <c>ART\{artKey}_{type}</c>.
    /// </summary>
    /// <param name="title">With <paramref name="titles"/>: the game's name, to borrow the art of the same game under another
    /// code when the source has none for <paramref name="code"/> (see <see cref="ArtByTitle"/>).</param>
    internal static async Task<ArtResult> FillAsync(ArtCatalog catalog, ArtInstaller installer, GameCode code, string artKey,
        string driveRoot, IReadOnlySet<ArtType> missing, CancellationToken ct, string? title = null, ITitleSearch? titles = null)
    {
        if (missing.Count == 0) return new ArtResult([], [], []);
        var wanted = missing.ToHashSet();
        var found = await ArtByTitle.LookupAsync(catalog, code, title, titles, ct).ConfigureAwait(false);
        var lookup = found.Lookup;
        var chosen = ArtInstaller.AutoPick(lookup.Options, ArtPickMode.Random, wanted, Random.Shared);
        var installed = await installer.InstallAsync(artKey, driveRoot, chosen, ct).ConfigureAwait(false);

        var notPicked = wanted.Where(t => !chosen.ContainsKey(t)).ToList();
        var notFound = installed.NotFound.Concat(notPicked.Where(t => !lookup.Unreachable.Contains(t)));
        var failed = installed.Failed.Concat(notPicked.Where(lookup.Unreachable.Contains));
        return new ArtResult(installed.Installed, Ordered(notFound), Ordered(failed))
        {
            BorrowedFrom = installed.Installed.Count > 0 && found.MadeFor is null ? found.OriginOf(installed.Installed) : null,
            MadeFor = installed.Installed.Count > 0 && found.MadeFor is not null ? found.OriginOf(installed.Installed) : null,
        };
    }

    /// <summary>Writes the chosen art. Returns the types that could not be written; only cancellation throws.</summary>
    public async Task<IReadOnlyList<ArtType>> ApplyAsync(GameCode code, string driveRoot, ManualArt art, CancellationToken ct)
    {
        var missing = new List<ArtType>();
        if (art.Chosen.Count > 0)
            missing.AddRange((await installer.InstallAsync(code, driveRoot, art.Chosen, ct).ConfigureAwait(false)).Missing);
        foreach (var (slot, path) in art.LocalImages)
        {
            ct.ThrowIfCancellationRequested();
            try { await installer.InstallLocalAsync(code, driveRoot, slot, path).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { missing.Add(slot); }
        }
        return missing;
    }

    private static List<ArtType> Ordered(IEnumerable<ArtType> types) => types.Distinct().Order().ToList();
}
