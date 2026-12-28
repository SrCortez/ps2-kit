using System.Security.Cryptography;
using PS2Kit.Core.Client;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Apps;

/// <summary>
/// The app's own picture, in its official source: address (fixed to one commit), size and checksum, like every other download.
/// <c>Crop</c>: the part of the picture to use (left, top, width, height), when the name is only a piece of a bigger one.
/// </summary>
public sealed record AppLogo(string Url, long Size, string Sha256, IReadOnlyList<int>? Crop = null);

/// <summary>What goes on the cover of an app: its name and, when it has one, the file of its own picture.</summary>
public sealed record AppCoverRequest(string Title, string? LogoPath = null, IReadOnlyList<int>? Crop = null);

/// <summary>Draws the cover of an app as a PNG that OPL shows. The Core has no image library: the App brings this.</summary>
public interface IAppCoverMaker
{
    /// <summary>Writes the cover to <paramref name="targetPath"/> (replacing it). A logo that cannot be read is left out, never an error.</summary>
    void Make(AppCoverRequest request, string targetPath);
}

/// <summary>
/// The cover OPL shows beside an app in its list: <c>ART\&lt;boot file&gt;_COV.png</c>, the same name it uses for the Super
/// Nintendo games. A convenience, never a reason for an install to fail: every problem here is swallowed.
/// </summary>
public sealed class AppCovers(IHttpSource http, string cacheRoot, IAppCoverMaker maker)
{
    /// <summary>A logo is a small picture; anything bigger than this is not what the recipe meant.</summary>
    private const long MaxLogoBytes = 4L * 1024 * 1024;

    public static string PathOf(string root, string boot) => Path.Combine(root, "ART", boot + "_COV.png");

    /// <summary>
    /// Writes the cover of the app whose boot file is <paramref name="boot"/>, unless there is one already (it may be a picture
    /// the user chose). Returns true when a cover was written.
    /// </summary>
    public async Task<bool> TryWriteAsync(string root, string title, string boot, AppLogo? logo, CancellationToken ct)
    {
        try
        {
            var target = PathOf(root, boot);
            if (StickGameEdits.Inside(root, target) is null || File.Exists(target)) return false;
            var logoPath = logo is null ? null : await LogoAsync(logo, ct).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var part = target + ".part";
            try
            {
                maker.Make(new AppCoverRequest(title, logoPath, logo?.Crop), part);
                Copy.WrittenCheck.VerifyKept(part);
                File.Move(part, target, overwrite: false);
            }
            finally
            {
                try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or ArgumentException
            or NotSupportedException or InvalidOperationException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Deletes the cover of an app that was removed. Never an error.</summary>
    public static void TryRemove(string root, string boot)
    {
        try
        {
            var target = PathOf(root, boot);
            if (StickGameEdits.Inside(root, target) is not null) File.Delete(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    /// <summary>The logo in the cache, downloaded when it is not there; null when it cannot be had or is not the file of the recipe.</summary>
    private async Task<string?> LogoAsync(AppLogo logo, CancellationToken ct)
    {
        var file = Path.Combine(cacheRoot, "logos", logo.Sha256.ToUpperInvariant() + ".img");
        if (File.Exists(file) && Matches(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false), logo)) return file;
        if (logo.Size > MaxLogoBytes) return null;
        try
        {
            var result = await http.GetAsync(new Uri(logo.Url), ct).ConfigureAwait(false);
            if (!result.IsSuccess || result.Body is not { } body || !Matches(body, logo)) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, body, ct).ConfigureAwait(false);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or UriFormatException)
        {
            return null;
        }
    }

    private static bool Matches(byte[] body, AppLogo logo) =>
        body.LongLength == logo.Size && Convert.ToHexString(SHA256.HashData(body)).Equals(logo.Sha256, StringComparison.OrdinalIgnoreCase);
}
