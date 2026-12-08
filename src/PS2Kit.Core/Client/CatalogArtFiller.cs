using PS2Kit.Core.Art;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Client;

/// <summary>
/// The real <see cref="IArtFiller"/>: the automatic pick of the Jogos screen, limited to the types asked for, and the
/// art the technician chose by hand (the same steps as the App's <c>ArtSelection.ApplyAsync</c>, ruling F7).
/// </summary>
public sealed class CatalogArtFiller(ArtCatalog catalog, ArtInstaller installer) : IArtFiller
{
    /// <summary>
    /// Downloads one image for each type in <paramref name="missing"/> and nothing else: art already on the drive is
    /// never touched. A type the source does not have is in <see cref="ArtResult.NotFound"/>; one that could not be
    /// checked or fetched is in <see cref="ArtResult.Failed"/>. Only the user's cancellation throws.
    /// </summary>
    public Task<ArtResult> FillMissingAsync(GameCode code, string driveRoot, IReadOnlySet<ArtType> missing, CancellationToken ct) =>
        FillAsync(catalog, installer, code, code.Value, driveRoot, missing, ct);

    /// <summary>
    /// <see cref="FillMissingAsync"/> with any catalog (the PS1 one too) and the art written as
    /// <c>ART\{artKey}_{type}</c>.
    /// </summary>
    internal static async Task<ArtResult> FillAsync(ArtCatalog catalog, ArtInstaller installer, GameCode code, string artKey,
        string driveRoot, IReadOnlySet<ArtType> missing, CancellationToken ct)
    {
        if (missing.Count == 0) return new ArtResult([], [], []);
        var wanted = missing.ToHashSet();
        var lookup = await catalog.LookupAsync(code, ct).ConfigureAwait(false);
        var chosen = ArtInstaller.AutoPick(lookup.Options, ArtPickMode.Random, wanted, Random.Shared);
        var installed = await installer.InstallAsync(artKey, driveRoot, chosen, ct).ConfigureAwait(false);

        var notPicked = wanted.Where(t => !chosen.ContainsKey(t)).ToList();
        var notFound = installed.NotFound.Concat(notPicked.Where(t => !lookup.Unreachable.Contains(t)));
        var failed = installed.Failed.Concat(notPicked.Where(lookup.Unreachable.Contains));
        return new ArtResult(installed.Installed, Ordered(notFound), Ordered(failed));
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
