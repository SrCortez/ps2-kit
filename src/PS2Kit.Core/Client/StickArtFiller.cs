using PS2Kit.Core.Art;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Client;

public sealed record ArtFillProgress(int Done, int Total, string Title);

/// <param name="CoversPut">Games whose cover was missing and has been installed.</param>
/// <param name="WithoutCover">Games still without a cover, in list order, with the reason in pt-BR.</param>
public sealed record ArtFillReport(int CoversPut, IReadOnlyList<(string Title, string Why)> WithoutCover)
{
    /// <summary>
    /// Games that got the art of the same game under another code (see <see cref="ArtByTitle"/>), with where it came from
    /// in pt-BR ("capas de Battle Stadium D.O.N. (SLPS_256.75)"), in list order, once per code.
    /// </summary>
    public IReadOnlyList<(string Title, string From)> Borrowed { get; init; } = [];

    /// <summary>Games that got art made for the mod in our list, with where it came from in pt-BR, in list order, once per code.</summary>
    public IReadOnlyList<(string Title, string From)> MadeFor { get; init; } = [];
}

/// <summary>
/// Fills every art type missing for every game on the stick, never replacing art already there. PS2 art is
/// per code, so a code with two copies (ISO and ul) is filled once; PS1 art uses the PS1 catalog and the launcher name.
/// A PS2 code the art source does not know at all borrows the art of the same game under another code (<see cref="ArtByTitle"/>).
/// </summary>
/// <param name="titles">The title list for that borrowing; null: only the game's own code.</param>
public sealed class StickArtFiller(ArtCatalog ps2Catalog, ArtCatalog ps1Catalog, ArtInstaller installer,
    Func<CancellationToken, Task<ITitleSearch?>>? titles = null)
{
    private static string NoCode => Texts.StickArtFiller_NoCode;
    private static string NotInDatabase => Texts.StickArtFiller_NotInDatabase;
    private static string Offline => Texts.StickArtFiller_Offline;

    private static readonly IReadOnlySet<ArtType> AllTypes = Enum.GetValues<ArtType>().ToHashSet();

    /// <summary>Only the user's cancellation throws; every other problem ends up in <see cref="ArtFillReport.WithoutCover"/>.</summary>
    public async Task<ArtFillReport> FillAsync(string root, IReadOnlyList<InstalledGame> games,
        IProgress<ArtFillProgress>? progress, CancellationToken ct)
    {
        var coversPut = 0;
        var without = new List<(string Title, string Why)>();
        var borrowed = new List<(string Title, string From)>();
        var madeFor = new List<(string Title, string From)>();
        ITitleSearch? titleList = null;
        var titlesLoaded = false;
        // One result per PS2 code: the art belongs to the code, not to the copy.
        var ps2Done = new Dictionary<string, ArtResult>(StringComparer.OrdinalIgnoreCase);
        var ps2Present = games.Where(g => g.Storage != GameStorage.Ps1 && g.Code is not null)
            .GroupBy(g => g.Code!.Value.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => PresentTypes(g.SelectMany(x => x.ArtTypesPresent)), StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < games.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var game = games[i];
            ArtResult? result = null;
            var hadCover = false;

            if (game.Code is not { } code)
            {
                without.Add((game.Title, NoCode));
            }
            else if (game.Storage == GameStorage.Ps1)
            {
                var present = PresentTypes(game.ArtTypesPresent);
                hadCover = present.Contains(ArtType.COV);
                result = await CatalogArtFiller.FillAsync(ps1Catalog, installer, code, Ps1OnStick.ArtKey(game), root,
                    Missing(present), ct).ConfigureAwait(false);
            }
            else
            {
                var present = ps2Present[code.Value];
                hadCover = present.Contains(ArtType.COV);
                if (!ps2Done.TryGetValue(code.Value, out result))
                {
                    var missing = Missing(present);
                    if (!titlesLoaded && missing.Count > 0)
                    {
                        titleList = await CatalogArtFiller.LoadTitlesAsync(titles, ct).ConfigureAwait(false);
                        titlesLoaded = true;
                    }
                    result = await CatalogArtFiller.FillAsync(ps2Catalog, installer, code, code.Value, root,
                        missing, ct, game.Title, titleList).ConfigureAwait(false);
                    ps2Done[code.Value] = result;
                    if (result.BorrowedFrom is { } from) borrowed.Add((game.Title, from));
                    if (result.MadeFor is { } made) madeFor.Add((game.Title, made));
                }
            }

            if (result is not null && !hadCover)
            {
                if (result.Installed.Contains(ArtType.COV)) coversPut++;
                else without.Add((game.Title, result.NotFound.Contains(ArtType.COV) ? NotInDatabase : Offline));
            }
            progress?.Report(new ArtFillProgress(i + 1, games.Count, game.Title));
        }
        return new ArtFillReport(coversPut, without) { Borrowed = borrowed, MadeFor = madeFor };
    }

    private static HashSet<ArtType> PresentTypes(IEnumerable<string> names) =>
        names.Select(n => Enum.TryParse<ArtType>(n, true, out var t) ? (ArtType?)t : null)
            .Where(t => t is not null).Select(t => t!.Value).ToHashSet();

    private static IReadOnlySet<ArtType> Missing(HashSet<ArtType> present) =>
        AllTypes.Where(t => !present.Contains(t)).ToHashSet();
}
