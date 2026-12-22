using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.Snes;

/// <summary>The list of translations could not be used; the message is shown as it is. <c>TooNew</c>: it is of a newer program.</summary>
public sealed class TranslationCatalogException(string message, bool tooNew = false, Exception? inner = null) : Exception(message, inner)
{
    public bool TooNew { get; } = tooNew;
}

/// <summary>Where the patch of a translation is downloaded from, already checked: https, a host in both lists, size and SHA-256.</summary>
/// <param name="Kind"><c>bps</c>, <c>ips</c> or <c>zip</c> (a zip with exactly one patch, and maybe a read-me).</param>
/// <param name="Hosts">The hosts this download may come from (and end at, after redirects): the program's list cut by the catalogue's.</param>
public sealed record TranslationDownload(Uri Url, long Bytes, string Sha256, string Kind, IReadOnlyList<string> Hosts);

/// <summary>
/// One translation of the catalogue for one ROM (by the CRC32 of the image without copier header, as <see cref="SnesRom"/> computes
/// it). <c>Download</c> null: only a notice ("exists, get it on the group's site"), because there is no file, the group did not
/// authorize, or the address broke a rule. <c>Page</c> is only kept when it is https.
/// </summary>
public sealed record CatalogTranslation(string Game, uint RomCrc, string Group, string? Version, int? Progress, Uri? Page,
    string Authorization, TranslationDownload? Download);

/// <summary>
/// The rules to read <c>catalogo.json</c> of the translations (stage 15), in the mould of the themes catalogue. The file comes from
/// the internet and is treated as untrusted: wrong types, huge texts, control characters and duplicates drop only that entry.
/// </summary>
public static partial class TranslationCatalog
{
    /// <summary>The format this program knows. A bigger number comes from a catalogue newer than the program.</summary>
    public const int Format = 1;

    /// <summary>The catalogue is text: more than this is not it.</summary>
    public const long MaxCatalogBytes = 2L * 1024 * 1024;

    /// <summary>The largest file a translation may be (a patch, or a zip with one).</summary>
    public const long MaxDownloadBytes = RomPatch.MaxPatchBytes;

    /// <summary>More entries than this are not read (the rest is cut, not refused).</summary>
    public const int MaxEntries = 5000;

    private const int MaxName = 200;
    private const int MaxAddress = 2000;

    public static readonly Uri Address = new(ProductInfo.TranslationCatalogUrl);

    /// <summary>
    /// The only hosts a translation is downloaded from, fixed in the program; the catalogue's own list can only narrow it.
    /// <c>release-assets</c> is where GitHub sends the download of a release today.
    /// </summary>
    public static readonly IReadOnlyList<string> AllowedHosts =
        ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com", "raw.githubusercontent.com"];

    public static string UnreadableText => Texts.TranslationCatalog_Unreadable;
    public static string TooNewText => Texts.TranslationCatalog_TooNew;

    private static readonly string[] Kinds = ["bps", "ips", "zip"];

    /// <summary>Every usable entry, in the catalogue's order. Throws <see cref="TranslationCatalogException"/> when the file is not a catalogue.</summary>
    public static IReadOnlyList<CatalogTranslation> Parse(byte[] json)
    {
        try
        {
            var body = json.AsMemory(json.AsSpan().StartsWith((byte[])[0xEF, 0xBB, 0xBF]) ? 3 : 0);
            // A file saved in another encoding would only fail when that text is read: refused whole, here.
            if (!System.Text.Unicode.Utf8.IsValid(body.Span)) throw new TranslationCatalogException(UnreadableText);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Number(root, "formato") is not { } format || format < 1
                || Property(root, "traducoes") is not { ValueKind: JsonValueKind.Array } entries)
                throw new TranslationCatalogException(UnreadableText);
            if (format > Format) throw new TranslationCatalogException(TooNewText, tooNew: true);

            var hosts = Property(root, "hosts") is { ValueKind: JsonValueKind.Array } named
                ? AllowedHosts.Where(h => named.EnumerateArray().Any(n => n.ValueKind == JsonValueKind.String
                    && string.Equals(String(n)?.Trim(), h, StringComparison.OrdinalIgnoreCase))).ToArray()
                : [];
            return entries.EnumerateArray().Take(MaxEntries).Select(e => One(e, hosts)).OfType<CatalogTranslation>()
                .DistinctBy(t => (t.RomCrc, t.Group.ToLowerInvariant(), t.Version?.ToLowerInvariant(), t.Download?.Url.AbsoluteUri))
                .ToList();
        }
        catch (JsonException e) { throw new TranslationCatalogException(UnreadableText, inner: e); }
        catch (InvalidOperationException e) { throw new TranslationCatalogException(UnreadableText, inner: e); }   // text that is not valid UTF-8
        catch (ArgumentException e) { throw new TranslationCatalogException(UnreadableText, inner: e); }
    }

    /// <summary>The translations of one ROM: those that can be downloaded first, then the complete ones, then the newest version.</summary>
    public static IReadOnlyList<CatalogTranslation> For(IEnumerable<CatalogTranslation> all, uint romCrc) =>
        all.Where(t => t.RomCrc == romCrc)
            .OrderByDescending(t => t.Download is not null)
            .ThenByDescending(t => t.Progress == 100)
            .ThenByDescending(t => t.Version, VersionOrder.Instance)
            .ThenByDescending(t => t.Progress ?? -1)
            .ThenBy(t => t.Group, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Whether <paramref name="address"/> may be downloaded from: https on the usual port, no user in it, and a host that is both in
    /// the program's list and in <paramref name="hosts"/>. Used for the catalogue's address and again for where a download ended.
    /// </summary>
    public static bool IsAllowed(Uri? address, IEnumerable<string> hosts) =>
        address is { IsAbsoluteUri: true } u && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0
        && AllowedHosts.Contains(u.IdnHost, StringComparer.OrdinalIgnoreCase) && hosts.Contains(u.IdnHost, StringComparer.OrdinalIgnoreCase);

    private static CatalogTranslation? One(JsonElement e, string[] hosts)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        // The CRC of the catalogue is always of the image without copier header; an entry that says otherwise would never match.
        if (Property(e, "semCabecalho") is not { ValueKind: JsonValueKind.True }) return null;
        if (Text(e, "jogo", MaxName) is not { } game || Text(e, "grupo", MaxName) is not { } group) return null;
        if (Text(e, "crcRom", 8) is not { Length: 8 } crcText || !crcText.All(char.IsAsciiHexDigit)) return null;
        var crc = uint.Parse(crcText, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        var version = Text(e, "versao", 50);
        var progress = Number(e, "progresso") is { } p and >= 0 and <= 100 ? (int)p : (int?)null;
        var page = Text(e, "pagina", MaxAddress) is { } pageText && Uri.TryCreate(pageText, UriKind.Absolute, out var pageUri)
            && pageUri.Scheme == Uri.UriSchemeHttps && pageUri.UserInfo.Length == 0 ? pageUri : null;
        var authorization = Text(e, "autorizacao", MaxName) ?? "";
        // Only a group that authorized (or our own work) is downloaded by the program; the others are only a notice.
        var authorized = IsAuthorized(authorization);
        var download = authorized && Part(e, "download") is { } d ? Download(d, hosts) : null;
        return new CatalogTranslation(game, crc, group, version, progress, page, authorization, download);
    }

    /// <summary>Only a clear yes counts: "própria", or "autorizado"/"autorizada" and where it is registered. A pending request is not one.</summary>
    private static bool IsAuthorized(string text) =>
        ((string[])["própria", "autorizado", "autorizada"]).Any(w => text.Equals(w, StringComparison.OrdinalIgnoreCase)
            || (text.StartsWith(w, StringComparison.OrdinalIgnoreCase) && text[w.Length] is ' ' or ':' or ',' or '('));

    private static TranslationDownload? Download(JsonElement d, string[] hosts)
    {
        if (Text(d, "url", MaxAddress) is not { } text || !Uri.TryCreate(text, UriKind.Absolute, out var url) || !IsAllowed(url, hosts)) return null;
        if (Number(d, "bytes") is not { } bytes || bytes is <= 0 or > MaxDownloadBytes) return null;
        if (Text(d, "sha256", 64) is not { Length: 64 } sum || !sum.All(char.IsAsciiHexDigit)) return null;
        if (Text(d, "tipo", 10)?.ToLowerInvariant() is not { } kind || !Kinds.Contains(kind)) return null;
        return new TranslationDownload(url, bytes, sum.ToLowerInvariant(), kind, hosts);
    }

    private static JsonElement? Property(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    private static JsonElement? Part(JsonElement e, string name) => Property(e, name) is { ValueKind: JsonValueKind.Object } v ? v : null;

    /// <summary>The text; null when it has half of a pair of characters (<c>"\ud800"</c>), which is not text.</summary>
    private static string? String(JsonElement v)
    {
        try { return v.GetString(); }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>The text, trimmed; null when it is missing, blank, longer than <paramref name="max"/> or has a control or direction character.</summary>
    private static string? Text(JsonElement e, string name, int max) =>
        Property(e, name) is { ValueKind: JsonValueKind.String } v && String(v)?.Trim() is { Length: > 0 } s && s.Length <= max
        && !s.Any(IsHidden) ? s : null;

    /// <summary>Control characters and the ones that turn the direction of the text (they can make a name look like another).</summary>
    internal static bool IsHidden(char c) => char.IsControl(c) || c is >= '‪' and <= '‮' or >= '⁦' and <= '⁩' or '‎' or '‏';

    private static long? Number(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var n) ? n : null;

    /// <summary>"1.10" after "1.9": the numbers of a version compared one by one, then the text.</summary>
    private sealed partial class VersionOrder : IComparer<string?>
    {
        public static readonly VersionOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            if (x is null || y is null) return x is null ? (y is null ? 0 : -1) : 1;
            var a = Digits().Matches(x).Select(m => m.Value).ToList();
            var b = Digits().Matches(y).Select(m => m.Value).ToList();
            for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
            {
                var (p, q) = (a[i].TrimStart('0'), b[i].TrimStart('0'));
                var c = p.Length != q.Length ? p.Length.CompareTo(q.Length) : string.CompareOrdinal(p, q);
                if (c != 0) return c;
            }
            return a.Count != b.Count ? a.Count.CompareTo(b.Count) : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
        }

        [GeneratedRegex(@"\d+")]
        private static partial Regex Digits();
    }
}
