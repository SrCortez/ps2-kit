using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Art;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Services;

/// <param name="previewDir">Where previews of images of the computer go; null is the cache's "previa-artes".</param>
/// <param name="rules">The network library rule (proof before each write, Recycle Bin); null: every drive is a pendrive.</param>
public sealed class ArtService(ArtCatalog catalog, ArtInstaller installer, string? previewDir = null, Lazy<WriteRules>? rules = null) : IArtService
{
    private readonly string _previewDir = previewDir ?? Path.Combine(AppPaths.CacheDir, "previa-artes");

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

    public Task<ArtResult> InstallAsync(string artKey, string driveRoot, IReadOnlyDictionary<ArtType, ArtOption> chosen, CancellationToken ct)
    {
        rules?.Value.Require(driveRoot);
        return installer.InstallAsync(artKey, driveRoot, chosen, ct);
    }

    public Task InstallLocalAsync(string artKey, string driveRoot, ArtType slot, string imagePath)
    {
        rules?.Value.Require(driveRoot);
        return installer.InstallLocalAsync(artKey, driveRoot, slot, imagePath);
    }

    public Task<LocalArtPreview> PrepareLocalAsync(ArtType slot, string imagePath, CancellationToken ct) => Task.Run(() =>
    {
        // The same choice ArtInstaller makes when it puts the image on the stick.
        if (installer.Converter is not { } converter || ArtInstaller.GoesAsIs(imagePath))
        {
            var header = ImageHeader.TryRead(imagePath);
            return new LocalArtPreview(imagePath, new ArtConversion(header?.Width ?? 0, header?.Height ?? 0, ArtFit.Untouched));
        }
        // A name of its own for each image, slot and version of the file: the screen never shows an old preview from its cache.
        var file = new FileInfo(imagePath);
        var key = $"{file.FullName.ToUpperInvariant()}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        Directory.CreateDirectory(_previewDir);
        var target = Path.Combine(_previewDir, $"{slot}-{hash}.png");
        var part = target + ".part";
        try
        {
            var conversion = converter.Convert(imagePath, slot, part);
            File.Move(part, target, overwrite: true);
            return new LocalArtPreview(target, conversion);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }, ct);

    public int DeleteFromDrive(string artKey, string driveRoot, ArtType slot)
    {
        rules?.Value.Require(driveRoot);
        return ArtInstaller.DeleteArt(driveRoot, artKey, slot, rules?.Value.FilesFor(driveRoot));
    }

    public int ImportFolder(string sourceArtFolder, string driveRoot, bool overwrite)
    {
        rules?.Value.Require(driveRoot);
        return ArtInstaller.ImportFolder(sourceArtFolder, driveRoot, overwrite, installer.Converter, rules?.Value.FilesFor(driveRoot));
    }
}
