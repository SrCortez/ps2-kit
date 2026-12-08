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

    public Task<ArtResult> FillArtAsync(GameCode code, string artKey, string root, CancellationToken ct) =>
        CatalogArtFiller.FillAsync(ps1Catalog, installer, code, artKey, root, AllArt, ct);
}
