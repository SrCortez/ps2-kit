using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Apps;

public sealed record ReleaseAsset(string Name, long Size, string? Sha256, Uri Url, DateTimeOffset Updated);

public sealed record ReleaseInfo(string Version, DateTimeOffset? Date, IReadOnlyList<ReleaseAsset> Assets);

/// <summary>Result of a version lookup: the release (possibly from the cache) and an optional user-facing notice.</summary>
public sealed record ReleaseCheck(ReleaseInfo? Release, string? Notice, FallbackKind? Failure = null, int? HttpStatus = null);

/// <summary>Looks up GitHub releases with a 24 h cache and ETag, without login. Never throws for network trouble.</summary>
public sealed partial class ReleaseClient(IHttpSource http, string cacheFile, Func<DateTimeOffset> now)
{
    public const string LimitedText = "O GitHub limitou as consultas por agora. Tente daqui a uma hora.";
    public static string GitHubTrouble(int? status) => status is { } c
        ? $"O GitHub não respondeu direito agora (erro {c})."
        : "O GitHub respondeu de um jeito que o PS2 Kit não entendeu.";
    public static string GitHubErrorText(int? status) => GitHubTrouble(status) + " Tente de novo mais tarde.";
    public const string OfflineText = "Sem internet agora: não deu para procurar versões novas. Confira a internet e clique em Procurar versões novas.";

    /// <summary>Ceiling for the answer of a version lookup (a few dozen kB of JSON).</summary>
    public const long MaxAnswerBytes = 4L * 1024 * 1024;

    private static readonly TimeSpan Fresh = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private sealed class Entry
    {
        public string? ETag { get; set; }
        public DateTimeOffset CheckedAt { get; set; }
        public ReleaseInfo? Info { get; set; }
    }

    public async Task<ReleaseCheck> GetAsync(AppRecipe recipe, bool force, CancellationToken ct)
    {
        if (recipe.ReleaseApi is null) return new ReleaseCheck(Fixed(recipe), null);

        var cache = Load();
        cache.TryGetValue(recipe.ReleaseApi, out var entry);
        if (entry?.Info is not null && !force && entry.CheckedAt <= now() && now() - entry.CheckedAt < Fresh)
            return new ReleaseCheck(entry.Info, null);

        var headers = new Dictionary<string, string> { ["Accept"] = "application/vnd.github+json" };
        if (entry?.Info is not null && !string.IsNullOrEmpty(entry.ETag)) headers["If-None-Match"] = entry.ETag;

        HttpResult result;
        try
        {
            result = await http.GetAsync(new Uri(recipe.ReleaseApi), MaxAnswerBytes, ct, headers: headers).ConfigureAwait(false);
        }
        catch (HttpTooLargeException) { return new ReleaseCheck(entry?.Info, GitHubErrorText(null), FallbackKind.GitHubError); }
        catch (HttpRequestException) { return new ReleaseCheck(entry?.Info, OfflineText, FallbackKind.NoInternet); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return new ReleaseCheck(entry?.Info, OfflineText, FallbackKind.NoInternet); }

        switch (result.Status)
        {
            case 200 when result.Body is { Length: > 0 }:
                var info = Parse(result.Body, recipe);
                if (info is null) return new ReleaseCheck(entry?.Info, GitHubErrorText(null), FallbackKind.GitHubError);
                cache[recipe.ReleaseApi] = new Entry { ETag = result.ETag, CheckedAt = now(), Info = info };
                Save(cache);
                return new ReleaseCheck(info, null);
            case 304 when entry?.Info is not null:
                entry.CheckedAt = now();
                Save(cache);
                return new ReleaseCheck(entry.Info, null);
            case 403 or 429:
                return new ReleaseCheck(entry?.Info, LimitedText, FallbackKind.RateLimited, result.Status);
            default:
                return new ReleaseCheck(entry?.Info, GitHubErrorText(result.Status), FallbackKind.GitHubError, result.Status);
        }
    }

    /// <summary>What is already known, with no request: the fixed recipe, or the last answer kept in the cache file (any age).</summary>
    public ReleaseInfo? Cached(AppRecipe recipe)
    {
        if (recipe.ReleaseApi is null) return Fixed(recipe);
        return Load().TryGetValue(recipe.ReleaseApi, out var entry) ? entry.Info : null;
    }

    private static ReleaseInfo Fixed(AppRecipe recipe)
    {
        if (string.IsNullOrEmpty(recipe.Url))
            throw new InvalidOperationException($"apps-sources.json não traz o endereço de {recipe.Id}: reinstale o PS2 Kit.");
        var fixedAsset = new ReleaseAsset(recipe.Asset, recipe.Size ?? 0, recipe.Sha256, new Uri(recipe.Url), DateTimeOffset.MinValue);
        return new ReleaseInfo(recipe.Version ?? "", recipe.Tested?.Date, [fixedAsset]);
    }

    /// <summary>Version shown to the user: from the first asset name that carries one, else the date as dd/MM/yyyy.</summary>
    public static string VersionText(IReadOnlyList<string> assetNames, DateTimeOffset date)
    {
        foreach (var name in assetNames)
        {
            var m = VersionPattern().Match(name);
            if (!m.Success) continue;
            var parts = new List<string> { m.Groups["v"].Value };
            if (m.Groups["t"].Success) parts.Add(m.Groups["t"].Value);
            if (m.Groups["b"].Success) parts.Add(m.Groups["b"].Value);
            return string.Join(' ', parts);
        }
        return date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^.+-v(?<v>\d+(?:\.\d+)+)(?:-(?<t>[A-Za-z]+))?(?:-(?<b>\d+))?(?:-[0-9a-f]{7,})?\.[^.]+$")]
    private static partial Regex VersionPattern();

    private ReleaseInfo? Parse(byte[] body, AppRecipe recipe)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("assets", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
            var assets = new List<ReleaseAsset>();
            foreach (var a in arr.EnumerateArray())
            {
                var name = Str(a, "name");
                var url = Str(a, "browser_download_url");
                // An address that is not GitHub's own over https is not followed: the file counts as not published.
                if (name is null || url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsGitHubDownload(uri)) continue;
                var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz) ? sz : 0;
                var digest = Str(a, "digest");
                string? sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                    ? digest["sha256:".Length..].ToUpperInvariant() : null;
                var updated = DateTimeOffset.TryParse(Str(a, "updated_at"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var u) ? u : DateTimeOffset.MinValue;
                assets.Add(new ReleaseAsset(name, size, sha, uri, updated));
            }
            var main = assets.FirstOrDefault(a => a.Name.Equals(recipe.Asset, StringComparison.OrdinalIgnoreCase));
            DateTimeOffset? date = main is { Updated.Year: > 1 } ? main.Updated : null;
            var version = VersionText(assets.Select(a => a.Name).ToList(), date ?? now());
            return new ReleaseInfo(version, date, assets);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// True for the addresses GitHub announces for a release file: https on <c>github.com</c> (what <c>browser_download_url</c>
    /// brings) or on its file servers under <c>githubusercontent.com</c>. Anything else (http, file, another site) is refused.
    /// </summary>
    internal static bool IsGitHubDownload(Uri uri) =>
        uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private Dictionary<string, Entry> Load()
    {
        try
        {
            if (File.Exists(cacheFile))
            {
                var read = JsonSerializer.Deserialize<Dictionary<string, Entry?>>(File.ReadAllText(cacheFile, Encoding.UTF8), Json);
                var good = new Dictionary<string, Entry>();
                if (read is null) return good;
                // Well-formed JSON may still carry nulls where the code expects values (a file cut short and "fixed", or edited
                // by hand): such an entry is dropped, which is the same as never having asked.
                foreach (var (key, entry) in read)
                    if (entry is not null && (entry.Info is null || IsUsable(entry.Info))) good[key] = entry;
                return good;
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { }
        return new Dictionary<string, Entry>();
    }

    /// <summary>What a release read back from the file must have: a version, a list of files, each with a name and a GitHub address.</summary>
    private static bool IsUsable(ReleaseInfo info) =>
        info.Version is not null && info.Assets is not null
        && info.Assets.All(a => a is not null && !string.IsNullOrEmpty(a.Name) && a.Url is not null && IsGitHubDownload(a.Url));

    private void Save(Dictionary<string, Entry> cache)
    {
        try
        {
            var dir = Path.GetDirectoryName(cacheFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = cacheFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cache, Json), new UTF8Encoding(false));
            File.Move(tmp, cacheFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
