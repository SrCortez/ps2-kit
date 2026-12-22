using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Client;

/// <summary>
/// The real <see cref="IPs1Adder"/>: the PS1 files from <see cref="Ps1AssetStore"/>, the games by
/// <see cref="Ps1Installer"/> (fragmentation by <see cref="FragmentationChecker.CountExtents"/>) and every art type by
/// the automatic pick from the PS1 catalog (<see cref="ArtSourceConfig.ForPs1"/>).
/// </summary>
/// <param name="ps1Catalog">An <see cref="ArtCatalog"/> built with <see cref="ArtSourceConfig.ForPs1"/>.</param>
public sealed class Ps1Adder(Ps1AssetStore assets, ArtCatalog ps1Catalog, ArtInstaller installer) : IPs1Adder
{
    private static readonly IReadOnlySet<ArtType> AllArt = Enum.GetValues<ArtType>().ToHashSet();

    public Task<Ps1AssetSet> EnsureAssetsAsync(CancellationToken ct) => assets.EnsureAsync(ct);

    public Task WriteSharedAsync(string root, Ps1AssetSet a, bool exFat, CancellationToken ct) =>
        Ps1Installer.WriteSharedAsync(root, a, exFat, ct);

    public Task<Ps1Written> InstallAsync(Ps1Game g, string root, Ps1AssetSet a, IProgress<CopyProgress> p, CancellationToken ct) =>
        Ps1Installer.InstallAsync(g, root, a, FragmentationChecker.CountExtents, p, ct);

    public Ps1Inspection Inspect(Ps1Game g, string root) => InspectOnStick(g, root, FragmentationChecker.CountExtents);

    /// <summary>
    /// <see cref="Inspect"/> with the piece counter given (tests have no real volume): the VCDs as
    /// <see cref="Ps1Installer"/> names them, the code from the lowest disc, the cover by the launcher name.
    /// </summary>
    internal static Ps1Inspection InspectOnStick(Ps1Game g, string root, Func<string, int> countExtents)
    {
        var pops = Path.Combine(root, "POPS");
        var vcds = g.Discs.Select(d => d.Number).Distinct().Order()
            .Select(n => Path.Combine(pops, Ps1Names.VcdFileName(g, n))).ToList();

        GameCode? code = vcds.Count == 0 ? null : Safe(() => Ps1Code.FromVcd(vcds[0]), null);
        var fragmented = vcds.Any(p => Safe(() => countExtents(p), 0) > 1);
        var art = Path.Combine(root, "ART", Ps1Names.ElfName(g) + "_COV");
        var cover = Safe(() => File.Exists(art + ".png") || File.Exists(art + ".jpg"), false);
        return new Ps1Inspection(code, fragmented, cover);
    }

    /// <summary>A stick that cannot be read here only means "unknown": the resume goes on.</summary>
    private static T Safe<T>(Func<T> read, T unknown)
    {
        try { return read(); }
        catch (Exception e) when (e is not OperationCanceledException) { return unknown; }
    }

    public Task<ArtResult> FillArtAsync(GameCode code, string artKey, string root, CancellationToken ct) =>
        CatalogArtFiller.FillAsync(ps1Catalog, installer, code, artKey, root, AllArt, ct);
}
