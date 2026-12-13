using System.Text.Json;
using System.Text.RegularExpressions;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Updates;

/// <summary>
/// Asks the public releases page whether there is a newer PS2 Kit. After an answer, or a refusal for the limit of GitHub, it waits a day
/// (the last version seen is kept in <paramref name="cacheFile"/>); no internet, a refusal of GitHub or an answer that makes no sense all mean "nothing to
/// say". It only looks: nothing is ever downloaded or installed.
/// </summary>
public sealed partial class ProgramUpdates(IHttpSource http, string cacheFile, Func<DateTimeOffset> now)
{
    private const long MaxAnswerBytes = 4L * 1024 * 1024;
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(24);

    private sealed record Answer(DateTimeOffset CheckedAt, string? Latest);

    /// <summary>The newest published version when it is above <paramref name="current"/> ("0.11.0"); null otherwise.</summary>
    public async Task<Version?> NewerThanAsync(string current, CancellationToken ct)
    {
        if (Parse(current) is not { } mine) return null;
        var latest = await LatestAsync(ct).ConfigureAwait(false);
        return latest is not null && latest > mine ? latest : null;
    }

    private async Task<Version?> LatestAsync(CancellationToken ct)
    {
        var kept = Load();
        if (kept is not null && kept.CheckedAt <= now() && now() - kept.CheckedAt < Fresh) return Parse(kept.Latest);

        HttpResult result;
        try
        {
            result = await http.GetAsync(new Uri(ProductInfo.ReleasesApiUrl), MaxAnswerBytes, ct,
                headers: new Dictionary<string, string> { ["Accept"] = "application/vnd.github+json" }).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or HttpTooLargeException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }

        if (result.Status is 403 or 429)
        {
            // GitHub's limit for this internet address: asking again at every opening would only keep hitting it.
            Save(new Answer(now(), kept?.Latest));
            return Parse(kept?.Latest);
        }
        if (result.Status != 200 || result.Body is not { Length: > 0 } body || !TryRead(body, out var latest)) return null;
        Save(new Answer(now(), latest?.ToString(3)));
        return latest;
    }

    /// <summary>False when the answer is not a list of releases. Drafts and names that are not "v1.2.3" are skipped.</summary>
    private static bool TryRead(byte[] body, out Version? latest)
    {
        latest = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return false;
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.ValueKind != JsonValueKind.Object) continue;
                if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
                if (!release.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) continue;
                if (Parse(tag.GetString()) is { } version && (latest is null || version > latest)) latest = version;
            }
            return true;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>"v0.12.0" or "0.12.0"; anything else is null.</summary>
    internal static Version? Parse(string? text) =>
        text is not null && VersionText().Match(text) is { Success: true } m ? Version.Parse(m.Groups["v"].Value) : null;

    [GeneratedRegex(@"\A[vV]?(?<v>[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionText();

    private Answer? Load()
    {
        try { return File.Exists(cacheFile) ? JsonSerializer.Deserialize<Answer>(File.ReadAllText(cacheFile)) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    private void Save(Answer answer)
    {
        try
        {
            if (Path.GetDirectoryName(cacheFile) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            var tmp = cacheFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(answer));
            File.Move(tmp, cacheFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* asked again at the next opening */ }
    }
}
