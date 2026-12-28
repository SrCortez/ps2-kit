using System.Text.RegularExpressions;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Net;
using PS2Kit.Core.Sharing;

namespace PS2Kit.Core.Art;

public enum ArtPickMode { Random, First }

/// <summary>
/// What happened to each art slot: <see cref="NotFound"/> = the art source does not have it;
/// <see cref="Failed"/> = it could not be fetched or written (network, timeout, drive). <see cref="Missing"/> is both.
/// </summary>
public sealed record ArtResult(IReadOnlyList<ArtType> Installed, IReadOnlyList<ArtType> NotFound, IReadOnlyList<ArtType> Failed)
{
    public IReadOnlyList<ArtType> Missing => [.. NotFound, .. Failed];

    /// <summary>
    /// Where the art came from when it is the art of the same game under another code (see <see cref="ArtByTitle"/>),
    /// for the user ("capas de Battle Stadium D.O.N. (SLPS_256.75)"); null when it is the game's own.
    /// </summary>
    public string? BorrowedFrom { get; init; }

    /// <summary>
    /// Where the art came from when it is art made for the mod in our list (see <see cref="ArtByTitle"/>), for the user ("capas feitas
    /// para Mod, por Fulano"); null otherwise. When this is set, <see cref="BorrowedFrom"/> is not: the text already cites the original.
    /// </summary>
    public string? MadeFor { get; init; }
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

    /// <summary>How a file of this root is removed or replaced: for good on a pendrive, to the Recycle Bin in the network library.</summary>
    public Func<string, ITargetFiles> FilesFor { get; init; } = _ => PermanentFiles.Instance;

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
                var files = FilesFor(driveRoot);
                files.CreateFolder(artDir);
                var redraw = option.OtherConsole is not null;
                await Task.Run(() => Put(option.CachePath, artDir, $"{artKey}_{slot}", slot, ext, Converter, files, redraw), CancellationToken.None).ConfigureAwait(false);
                installed.Add(slot);
            }
            catch (ArtConvertException) when (option.OtherConsole is not null)
            {
                // It started as a PNG and could not be drawn: out of the cache, so the next try downloads it again.
                OtherConsoleCovers.Forget(option.CachePath);
                failed.Add(slot);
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
        if (option is { Sha256: { } sha, Bytes: { } bytes }) return await EnsureListedAsync(option, sha, bytes, ct).ConfigureAwait(false);
        if (option.OtherConsole is not null)
            return await OtherConsoleCovers.FetchToCacheAsync(_http, option.Source, option.CachePath, ct).ConfigureAwait(false) switch
            {
                CoverFetch.Ok => Fetch.Ok,
                CoverFetch.NotFound => Fetch.NotFound,
                _ => Fetch.Failed,
            };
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
        WriteCache(option.CachePath, body);
        return Fetch.Ok;
    }

    /// <summary>
    /// Art made for a mod (<see cref="ArtOption.Sha256"/>): the cache file is used only when it is still the one listed; the download
    /// only when it is the one listed (size, SHA-256) and a PNG that OPL shows. Anything else, a missing file included, is a failure,
    /// never "the source does not have it", and nothing of it is kept.
    /// </summary>
    private async Task<Fetch> EnsureListedAsync(ArtOption option, string sha, long bytes, CancellationToken ct)
    {
        if (File.Exists(option.CachePath))
        {
            try
            {
                if (new FileInfo(option.CachePath).Length == bytes && IsListed(File.ReadAllBytes(option.CachePath), sha, bytes)) return Fetch.Ok;
                File.Delete(option.CachePath); // spoiled or changed: download again
            }
            catch (IOException) { }
        }
        ct.ThrowIfCancellationRequested();
        var result = await _http.GetAsync(option.Source, bytes, ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Body is not { } body || !IsListed(body, sha, bytes)) return Fetch.Failed;
        WriteCache(option.CachePath, body);
        return Fetch.Ok;
    }

    /// <summary>Removes one file of the program's own cache folder (the caller checks that it is one).</summary>
    internal static void DropCache(string path) => File.Delete(path);

    /// <summary>Puts a downloaded image in the program's own cache folder, whole or not at all.</summary>
    internal static void WriteCache(string path, byte[] body)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, body);
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    /// <summary>The exact size and SHA-256 of the list, the PNG signature, and a picture OPL shows (<see cref="ArtStandard.OplShows"/>).</summary>
    internal static bool IsListed(byte[] body, string sha, long bytes)
    {
        if (body.LongLength != bytes || !HasImageMagic(body, ".png")
            || !string.Equals(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(body)), sha, StringComparison.Ordinal))
            return false;
        using var stream = new MemoryStream(body, writable: false);
        return ImageHeader.TryRead(stream) is { } header && ArtStandard.OplShows(header);
    }

    private static string ExtensionOf(Uri source)
    {
        var ext = Path.GetExtension(source.LocalPath).ToLowerInvariant();
        return ext == ".jpeg" ? ".jpg" : ext is ".jpg" or ".png" ? ext : ".png";
    }

    /// <summary>
    /// Puts one image in ART as <c>{stem}.png</c> (or with its own extension when there is no converter), then deletes the
    /// same slot's art with the other extension. An image OPL shows goes byte for byte; the others are converted, and so is every one
    /// with <paramref name="redraw"/> (a cover of another console: OPL would show it, stretched).
    /// </summary>
    private static void Put(string from, string artDir, string stem, ArtType slot, string ext, IArtConverter? converter, ITargetFiles files,
        bool redraw = false)
    {
        if (converter is not null && (redraw || !GoesAsIs(from)))
        {
            ext = ".png";
            WriteAtomic(Path.Combine(artDir, stem + ext), tmp => { converter.Convert(from, slot, tmp); WrittenCheck.VerifyKept(tmp); }, files);
        }
        else
        {
            if (converter is not null) ext = ".png";   // a PNG named .jpg: OPL only opens the .png name
            WriteAtomic(Path.Combine(artDir, stem + ext), tmp => { File.Copy(from, tmp, overwrite: true); WrittenCheck.VerifyCopy(from, tmp); }, files);   // own .part
        }
        files.Delete(Path.Combine(artDir, stem + (ext == ".png" ? ".jpg" : ".png")));
    }

    /// <summary>
    /// True when the content of <paramref name="path"/> is a picture OPL shows: with a converter, it goes to the stick byte for
    /// byte (as .png); otherwise it is converted. The preview of "Escolher artes" asks the same. A disk error is thrown.
    /// </summary>
    public static bool GoesAsIs(string path) => ImageHeader.TryRead(path) is { } header && ArtStandard.OplShows(header);

    private static void WriteAtomic(string to, Action<string> write, ITargetFiles files)
    {
        var tmp = files.NewFile(to + ".part");
        try
        {
            write(tmp);
            files.Replace(tmp, to);
        }
        finally
        {
            try { files.DeletePart(tmp); }   // own .part, when it is still there
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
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
                // SCR also picked: SCR2 must differ. From the art base (one list for both) it needs at least two screenshots; art made
                // for a mod has a file of its own for each.
                var candidates = Enumerable.Range(0, scr2.Count).Where(i => scr2[i].Source != scr[first].Source).ToList();
                if (candidates.Count > 0)
                    picked[ArtType.SCR2] = scr2[mode == ArtPickMode.First ? candidates[0] : candidates[rng.Next(candidates.Count)]];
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
    /// <param name="files">How a file of the drive is replaced; for good when null (a pendrive).</param>
    public static int ImportFolder(string sourceArtFolder, string driveRoot, bool overwrite, IArtConverter? converter = null, ITargetFiles? files = null)
    {
        files ??= PermanentFiles.Instance;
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
            files.CreateFolder(artDir);
            var slotType = Enum.Parse<ArtType>(stem[(stem.LastIndexOf('_') + 1)..], ignoreCase: true);
            try { Put(file, artDir, stem, slotType, ext, converter, files); }
            catch (ArtConvertException) { continue; }   // one bad image does not stop the others
            count++;
        }
        return count;
    }

    /// <summary>Installs an image the user picked on the computer into a slot.</summary>
    public Task InstallLocalAsync(GameCode code, string driveRoot, ArtType slot, string imagePath) =>
        InstallLocalAsync(code.Value, driveRoot, slot, imagePath);

    /// <summary>Same as the <see cref="GameCode"/> overload, writing ART\{artKey}_{slot}{ext} (PS1 uses the shortcut name as key).</summary>
    public Task InstallLocalAsync(string artKey, string driveRoot, ArtType slot, string imagePath) =>
        InstallLocalAsync(artKey, driveRoot, slot, imagePath, redraw: false);

    /// <summary>
    /// Same, and with <paramref name="redraw"/> the picture is always redrawn to the size of the type, even one OPL would show as it is
    /// (a cover of another console, downloaded: it is lying down). An image the person picked keeps going as it is when OPL shows it.
    /// </summary>
    public async Task InstallLocalAsync(string artKey, string driveRoot, ArtType slot, string imagePath, bool redraw)
    {
        var ext = Path.GetExtension(imagePath).ToLowerInvariant();
        if (ext == ".jpeg") ext = ".jpg";
        if (ext is not (".jpg" or ".png"))
            throw new ArgumentException(Texts.ArtInstaller_InstallLocalAsync, nameof(imagePath));
        var artDir = Path.Combine(driveRoot, "ART");
        var files = FilesFor(driveRoot);
        files.CreateFolder(artDir);
        await Task.Run(() => Put(imagePath, artDir, $"{artKey}_{slot}", slot, ext, Converter, files, redraw)).ConfigureAwait(false);
    }

    /// <summary>Deletes ART\{artKey}_{slot}.png and .jpg (every slot when <paramref name="slot"/> is null). Returns how many files went.</summary>
    /// <param name="files">How a file of the drive is removed; for good when null (a pendrive).</param>
    public static int DeleteArt(string driveRoot, string artKey, ArtType? slot = null, ITargetFiles? files = null)
    {
        files ??= PermanentFiles.Instance;
        var artDir = Path.Combine(driveRoot, "ART");
        if (!Directory.Exists(artDir) || !Client.StickGameEdits.IsPlainName(artKey)) return 0;
        var slots = slot is { } one ? [one] : Enum.GetValues<ArtType>();
        var n = 0;
        foreach (var s in slots)
            foreach (var ext in new[] { ".png", ".jpg" })
            {
                var p = Path.Combine(artDir, $"{artKey}_{s}{ext}");
                if (!File.Exists(p)) continue;
                files.Delete(p);
                n++;
            }
        return n;
    }
}
