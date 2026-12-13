using System.Text.RegularExpressions;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Games;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Art;

public enum ArtPickMode { Random, First }

/// <summary>
/// What happened to each art slot: <see cref="NotFound"/> = the art source does not have it;
/// <see cref="Failed"/> = it could not be fetched or written (network, timeout, drive). <see cref="Missing"/> is both.
/// </summary>
public sealed record ArtResult(IReadOnlyList<ArtType> Installed, IReadOnlyList<ArtType> NotFound, IReadOnlyList<ArtType> Failed)
{
    public IReadOnlyList<ArtType> Missing => [.. NotFound, .. Failed];
}

/// <summary>Downloads (or reuses cached) art and writes it to ART\ on the drive.</summary>
public sealed partial class ArtInstaller
{
    private readonly IHttpSource _http;

    /// <param name="converter">Turns art that OPL does not show (JPG, above all) into PNG; what the program uses.</param>
    public ArtInstaller(IHttpSource http, IArtConverter? converter) : this(http, AppPaths.CacheDir, converter) { }

    /// <param name="cacheDir">Reserved: cache locations come from <see cref="ArtOption.CachePath"/>.</param>
    /// <param name="converter">Null copies every image as it is.</param>
    public ArtInstaller(IHttpSource http, string cacheDir, IArtConverter? converter = null)
    {
        Converter = converter;
        _http = http;
        _ = cacheDir;
    }

    public IArtConverter? Converter { get; }

    [GeneratedRegex(@"^[A-Z]{4}_[0-9]{3}\.[0-9]{2}_(COV|COV2|ICO|LAB|LGO|SCR|SCR2|BG)\.(jpg|png)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OplArtName();

    /// <summary>
    /// Installs each chosen image. A slot the server answers 404 for goes to NotFound; any other failure (network,
    /// timeout, not an image, drive error) goes to Failed. Only user cancellation throws.
    /// </summary>
    public Task<ArtResult> InstallAsync(GameCode code, string driveRoot,
        IReadOnlyDictionary<ArtType, ArtOption> chosen, CancellationToken ct) =>
        InstallAsync(code.Value, driveRoot, chosen, ct);

    /// <summary>Same as the <see cref="GameCode"/> overload, writing ART\{artKey}_{slot}{ext} (PS1 uses the shortcut name as key).</summary>
    public async Task<ArtResult> InstallAsync(string artKey, string driveRoot,
        IReadOnlyDictionary<ArtType, ArtOption> chosen, CancellationToken ct)
    {
        var installed = new List<ArtType>();
        var notFound = new List<ArtType>();
        var failed = new List<ArtType>();
        var artDir = Path.Combine(driveRoot, "ART");

        foreach (var (slot, option) in chosen)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var ext = ExtensionOf(option.Source);
                var fetched = await EnsureCachedAsync(option, ext, ct).ConfigureAwait(false);
                if (fetched != Fetch.Ok)
                {
                    (fetched == Fetch.NotFound ? notFound : failed).Add(slot);
                    continue;
                }
                Directory.CreateDirectory(artDir);
                await Task.Run(() => Put(option.CachePath, artDir, $"{artKey}_{slot}", slot, ext, Converter), CancellationToken.None).ConfigureAwait(false);
                installed.Add(slot);
            }
            catch (HttpRequestException) { failed.Add(slot); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { failed.Add(slot); }
            catch (IOException) { failed.Add(slot); }
            catch (UnauthorizedAccessException) { failed.Add(slot); }
        }
        return new ArtResult(installed, notFound, failed);
    }

    /// <summary>
    /// Downloads one option to its <see cref="ArtOption.CachePath"/> (for a preview) without touching any drive.
    /// True when a valid image is in the cache afterwards; network failures and timeouts give false. Only user cancellation throws.
    /// </summary>
    public async Task<bool> DownloadToCacheAsync(ArtOption option, CancellationToken ct)
    {
        try
        {
            return await EnsureCachedAsync(option, ExtensionOf(option.Source), ct).ConfigureAwait(false) == Fetch.Ok;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>True when the bytes start with the PNG or JPEG signature matching <paramref name="ext"/>.</summary>
    internal static bool HasImageMagic(ReadOnlySpan<byte> b, string ext) => ext == ".png"
        ? b.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
        : b.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF });

    /// <summary>Ceiling for one image: the largest in the sources stays well under it, so more than this is not art.</summary>
    public const long MaxArtBytes = 8L * 1024 * 1024;

    private enum Fetch { Ok, NotFound, Failed }

    private async Task<Fetch> EnsureCachedAsync(ArtOption option, string ext, CancellationToken ct)
    {
        if (File.Exists(option.CachePath))
        {
            try
            {
                if (HasImageMagic(File.ReadAllBytes(option.CachePath), ext)) return Fetch.Ok;
                File.Delete(option.CachePath); // garbage in the cache: download again
            }
            catch (IOException) { }
        }
        var result = await _http.GetAsync(option.Source, MaxArtBytes, ct).ConfigureAwait(false);
        if (result.Status is 404 or 410) return Fetch.NotFound;
        if (!result.IsSuccess || result.Body is not { Length: > 0 } body || !HasImageMagic(body, ext)) return Fetch.Failed;
        Directory.CreateDirectory(Path.GetDirectoryName(option.CachePath)!);
        var tmp = option.CachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, body);
            File.Move(tmp, option.CachePath, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
        return Fetch.Ok;
    }

    private static string ExtensionOf(Uri source)
    {
        var ext = Path.GetExtension(source.LocalPath).ToLowerInvariant();
        return ext == ".jpeg" ? ".jpg" : ext is ".jpg" or ".png" ? ext : ".png";
    }

    /// <summary>
    /// Puts one image in ART as <c>{stem}.png</c> (or with its own extension when there is no converter), then deletes the
    /// same slot's art with the other extension. An image OPL shows goes byte for byte; the others are converted.
    /// </summary>
    private static void Put(string from, string artDir, string stem, ArtType slot, string ext, IArtConverter? converter)
    {
        if (converter is not null && !(ImageHeader.TryRead(from) is { } header && ArtStandard.OplShows(header)))
        {
            ext = ".png";
            WriteAtomic(Path.Combine(artDir, stem + ext), tmp => converter.Convert(from, slot, tmp));
        }
        else
        {
            if (converter is not null) ext = ".png";   // a PNG named .jpg: OPL only opens the .png name
            CopyAtomic(from, Path.Combine(artDir, stem + ext));
        }
        var other = Path.Combine(artDir, stem + (ext == ".png" ? ".jpg" : ".png"));
        if (File.Exists(other)) File.Delete(other);
    }

    private static void CopyAtomic(string from, string to) => WriteAtomic(to, tmp => File.Copy(from, tmp, overwrite: true));

    private static void WriteAtomic(string to, Action<string> write)
    {
        var tmp = to + ".part";
        try
        {
            write(tmp);
            File.Move(tmp, to, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    /// <summary>Picks one option per enabled slot; SCR and SCR2 differ whenever at least two screenshots exist.</summary>
    public static IReadOnlyDictionary<ArtType, ArtOption> AutoPick(
        IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>> options, ArtPickMode mode, ISet<ArtType> enabled, Random rng)
    {
        var picked = new Dictionary<ArtType, ArtOption>();
        int Index(int count) => mode == ArtPickMode.First ? 0 : rng.Next(count);

        foreach (var (slot, list) in options)
        {
            if (slot is ArtType.SCR or ArtType.SCR2) continue;
            if (enabled.Contains(slot) && list.Count > 0) picked[slot] = list[Index(list.Count)];
        }

        IReadOnlyList<ArtOption> scr = options.TryGetValue(ArtType.SCR, out var s) ? s : [];
        IReadOnlyList<ArtOption> scr2 = options.TryGetValue(ArtType.SCR2, out var s2) ? s2 : [];
        var first = -1;
        if (enabled.Contains(ArtType.SCR) && scr.Count > 0)
        {
            first = Index(scr.Count);
            picked[ArtType.SCR] = scr[first];
        }
        if (enabled.Contains(ArtType.SCR2) && scr2.Count > 0)
        {
            if (first >= 0)
            {
                // SCR also picked: SCR2 must differ, so it needs at least two screenshots.
                if (scr2.Count > 1)
                {
                    var candidates = Enumerable.Range(0, scr2.Count).Where(i => scr2[i].Source != scr[first].Source).ToList();
                    picked[ArtType.SCR2] = scr2[mode == ArtPickMode.First ? candidates[0] : candidates[rng.Next(candidates.Count)]];
                }
            }
            else
            {
                // SCR disabled: First keeps the "second screenshot" convention (option[1]) when it exists.
                picked[ArtType.SCR2] = scr2[mode == ArtPickMode.First ? Math.Min(1, scr2.Count - 1) : rng.Next(scr2.Count)];
            }
        }
        return picked;
    }

    /// <summary>
    /// Copies OPL-named art (SLUS_203.12_COV.jpg ...) from an existing ART folder. Returns how many slots were copied.
    /// Without <paramref name="overwrite"/>, a slot already on the drive in any extension (.png or .jpg) is kept.
    /// When the folder has both a .png and a .jpg for one slot, the .png is used (one slot, counted once).
    /// </summary>
    /// <param name="converter">Turns what OPL does not show into PNG; an image it refuses is skipped. Null copies as it is.</param>
    public static int ImportFolder(string sourceArtFolder, string driveRoot, bool overwrite, IArtConverter? converter = null)
    {
        if (!Directory.Exists(sourceArtFolder)) return 0;
        var artDir = Path.Combine(driveRoot, "ART");
        var bySlot = Directory.EnumerateFiles(sourceArtFolder)
            .Where(f => OplArtName().IsMatch(Path.GetFileName(f)))
            .GroupBy(f => Path.GetFileNameWithoutExtension(f).ToUpperInvariant(), StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        var count = 0;
        foreach (var slot in bySlot)
        {
            var file = slot.FirstOrDefault(f => Path.GetExtension(f).Equals(".png", StringComparison.OrdinalIgnoreCase))
                       ?? slot.OrderBy(f => f, StringComparer.Ordinal).First();
            var name = Path.GetFileName(file);
            var ext = Path.GetExtension(name).ToLowerInvariant();
            var stem = name[..^ext.Length];
            var otherPath = Path.Combine(artDir, stem + (ext == ".png" ? ".jpg" : ".png"));
            var dest = Path.Combine(artDir, name);
            if (!overwrite && (File.Exists(dest) || File.Exists(otherPath))) continue;
            Directory.CreateDirectory(artDir);
            var slotType = Enum.Parse<ArtType>(stem[(stem.LastIndexOf('_') + 1)..], ignoreCase: true);
            try { Put(file, artDir, stem, slotType, ext, converter); }
            catch (ArtConvertException) { continue; }   // one bad image does not stop the others
            count++;
        }
        return count;
    }

    /// <summary>Installs an image the user picked on the computer into a slot.</summary>
    public Task InstallLocalAsync(GameCode code, string driveRoot, ArtType slot, string imagePath) =>
        InstallLocalAsync(code.Value, driveRoot, slot, imagePath);

    /// <summary>Same as the <see cref="GameCode"/> overload, writing ART\{artKey}_{slot}{ext} (PS1 uses the shortcut name as key).</summary>
    public async Task InstallLocalAsync(string artKey, string driveRoot, ArtType slot, string imagePath)
    {
        var ext = Path.GetExtension(imagePath).ToLowerInvariant();
        if (ext == ".jpeg") ext = ".jpg";
        if (ext is not (".jpg" or ".png"))
            throw new ArgumentException("A imagem precisa ser .jpg ou .png. Converta o arquivo e tente de novo.", nameof(imagePath));
        var artDir = Path.Combine(driveRoot, "ART");
        Directory.CreateDirectory(artDir);
        await Task.Run(() => Put(imagePath, artDir, $"{artKey}_{slot}", slot, ext, Converter)).ConfigureAwait(false);
    }

    /// <summary>Deletes ART\{artKey}_{slot}.png and .jpg (every slot when <paramref name="slot"/> is null). Returns how many files went.</summary>
    public static int DeleteArt(string driveRoot, string artKey, ArtType? slot = null)
    {
        var artDir = Path.Combine(driveRoot, "ART");
        if (!Directory.Exists(artDir) || !Client.StickGameEdits.IsPlainName(artKey)) return 0;
        var slots = slot is { } one ? [one] : Enum.GetValues<ArtType>();
        var n = 0;
        foreach (var s in slots)
            foreach (var ext in new[] { ".png", ".jpg" })
            {
                var p = Path.Combine(artDir, $"{artKey}_{s}{ext}");
                if (!File.Exists(p)) continue;
                File.Delete(p);
                n++;
            }
        return n;
    }
}
