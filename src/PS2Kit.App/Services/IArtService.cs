using PS2Kit.Core.Art;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Services;

/// <summary>What "Escolher artes" shows for an image of the computer: the file to show and how it was fitted.</summary>
public sealed record LocalArtPreview(string Path, ArtConversion Conversion);

/// <summary>Art operations the screens need (wraps <see cref="ArtCatalog"/> and <see cref="ArtInstaller"/>; faked in tests).</summary>
public interface IArtService
{
    Task<IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>>> GetOptionsAsync(GameCode code, CancellationToken ct);

    /// <summary>
    /// The same options, also telling which slots are empty only because the check failed (no internet, timeout):
    /// "there is no art" and "could not look" are different things to say.
    /// </summary>
    async Task<ArtCatalog.Lookup> LookupAsync(GameCode code, CancellationToken ct) =>
        new(await GetOptionsAsync(code, ct).ConfigureAwait(false), new HashSet<ArtType>());

    /// <summary>Local path of the option's image (downloaded to the cache on first use), or null when it could not be fetched.</summary>
    Task<string?> GetPreviewAsync(ArtOption option, CancellationToken ct);

    /// <summary>Art already in the drive's ART folder for this game, by slot.</summary>
    IReadOnlyDictionary<ArtType, string> FindOnDrive(string artKey, string driveRoot);

    Task<ArtResult> InstallAsync(string artKey, string driveRoot, IReadOnlyDictionary<ArtType, ArtOption> chosen, CancellationToken ct);

    Task InstallLocalAsync(string artKey, string driveRoot, ArtType slot, string imagePath);

    /// <summary>
    /// The picture the stick would get from an image of the computer, to show before Salvar: the image itself when it goes as
    /// it is, else a converted copy in the cache. Never changes the image. Throws <see cref="ArtConvertException"/> when the
    /// image cannot be used, and IOException or UnauthorizedAccessException when it cannot be read.
    /// </summary>
    Task<LocalArtPreview> PrepareLocalAsync(ArtType slot, string imagePath, CancellationToken ct);

    /// <summary>Deletes the slot's image (any extension) of this art key; returns how many files were removed.</summary>
    int DeleteFromDrive(string artKey, string driveRoot, ArtType slot);

    int ImportFolder(string sourceArtFolder, string driveRoot, bool overwrite);
}
