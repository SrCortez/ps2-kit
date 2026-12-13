using PS2Kit.Core.Art;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Services;

public sealed class ArtService(ArtCatalog catalog, ArtInstaller installer) : IArtService
{
    public Task<IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>>> GetOptionsAsync(GameCode code, CancellationToken ct) =>
        catalog.GetOptionsAsync(code, ct);

    public Task<ArtCatalog.Lookup> LookupAsync(GameCode code, CancellationToken ct) => catalog.LookupAsync(code, ct);

    public async Task<string?> GetPreviewAsync(ArtOption option, CancellationToken ct) =>
        await installer.DownloadToCacheAsync(option, ct).ConfigureAwait(false) ? option.CachePath : null;

    public IReadOnlyDictionary<ArtType, string> FindOnDrive(string artKey, string driveRoot)
    {
        var found = new Dictionary<ArtType, string>();
        foreach (var slot in Enum.GetValues<ArtType>())
        {
            foreach (var ext in new[] { ".png", ".jpg" })
            {
                var path = Path.Combine(driveRoot, "ART", $"{artKey}_{slot}{ext}");
                if (File.Exists(path)) { found[slot] = path; break; }
            }
        }
        return found;
    }

    public Task<ArtResult> InstallAsync(string artKey, string driveRoot, IReadOnlyDictionary<ArtType, ArtOption> chosen, CancellationToken ct) =>
        installer.InstallAsync(artKey, driveRoot, chosen, ct);

    public Task InstallLocalAsync(string artKey, string driveRoot, ArtType slot, string imagePath) =>
        installer.InstallLocalAsync(artKey, driveRoot, slot, imagePath);

    public int DeleteFromDrive(string artKey, string driveRoot, ArtType slot) =>
        ArtInstaller.DeleteArt(driveRoot, artKey, slot);

    public int ImportFolder(string sourceArtFolder, string driveRoot, bool overwrite) =>
        ArtInstaller.ImportFolder(sourceArtFolder, driveRoot, overwrite, installer.Converter);
}
