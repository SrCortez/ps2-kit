using System.Security.Cryptography;
using System.Text.Json;
using PS2Kit.Core.Client;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Themes;

/// <summary>The catalogue or a theme of ThemeLab PS could not be used; the message is shown as it is.</summary>
public sealed class ThemeLabException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A PS2 theme of the ThemeLab PS catalogue, already checked field by field.</summary>
/// <param name="Author">Null when the site does not know who made it.</param>
/// <param name="License">Null when none was declared (themes made by fans).</param>
/// <param name="ByFan">Made by a fan and only listed by the site; false for the site's own.</param>
/// <param name="Checked">Whether the site says it was seen on a real PS2; null when it says nothing.</param>
/// <param name="Folder">The folder it gets in THM, when the catalogue tells it.</param>
public sealed record CatalogTheme(string Name, string? Author, string? License, string Genre, string Comment, bool ByFan, bool? Checked,
    string? Folder, string FileName, long Size, string Sha256, Uri Url, Uri? Preview, Uri? Page);

/// <summary>The rules to read <c>catalogo.json</c>. Themes that are only for the PS3 never come out of here.</summary>
public static class ThemeCatalog
{
    /// <summary>The format this program knows. A bigger number comes from a catalogue newer than the program.</summary>
    public const int Format = 1;
    public static readonly Uri Address = new("https://themelabps.pages.dev/catalogo.json");

    private const string UnreadableText = "A lista de temas do ThemeLab PS não veio como esperado. Tente de novo mais tarde.";

    /// <summary>The site's own themes first, then the ones made by fans. A broken item is skipped without taking the others with it.</summary>
    public static IReadOnlyList<CatalogTheme> Parse(byte[] json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { throw new ThemeLabException(UnreadableText, e); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Number(root, "formato") is not { } format
                || !root.TryGetProperty("temas", out var own) || own.ValueKind != JsonValueKind.Array)
                throw new ThemeLabException(UnreadableText);
            if (format > Format) throw new ThemeLabException("A lista de temas mudou de formato. Procure uma versão mais nova do PS2 Kit.");

            var list = own.EnumerateArray().Select(t => Part(t, "ps2") is { } ps2 ? One(t, ps2, byFan: false) : null).ToList();
            if (root.TryGetProperty("deFas", out var fans) && fans.ValueKind == JsonValueKind.Array)
                list.AddRange(fans.EnumerateArray().Select(t => Text(t, "console") == "ps2" ? One(t, t, byFan: true) : null));
            return list.OfType<CatalogTheme>().DistinctBy(t => t.FileName, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <param name="file">Where the file is described: the "ps2" part of an own theme, the item itself of a fan's.</param>
    private static CatalogTheme? One(JsonElement t, JsonElement file, bool byFan)
    {
        if (Text(t, "nome") is not { } name || Text(file, "arquivo") is not { } fileName) return null;
        if (!fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !StickGameEdits.IsPlainName(fileName)) return null;
        if (Number(file, "bytes") is not { } size || size is <= 0 or > ThemePackage.MaxThemeBytes) return null;
        if (Text(file, "sha256") is not { Length: 64 } sum || !sum.All(char.IsAsciiHexDigit)) return null;
        if (OfTheSite(Text(file, "url")) is not { } url) return null;
        return new CatalogTheme(name, Text(t, "autor"), Text(t, "licenca"), InPortuguese(t, "genero"), InPortuguese(t, "comentario"), byFan,
            Flag(file, "conferido"), Text(file, "pasta"), fileName, size, sum.ToLowerInvariant(), url, OfTheSite(Text(file, "previa")), OfTheSite(Text(t, "pagina")));
    }

    /// <summary>The address when it is of the catalogue's own site, by https; null otherwise.</summary>
    internal static Uri? OfTheSite(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme == Address.Scheme && u.Host == Address.Host && u.Port == Address.Port
        && u.UserInfo.Length == 0 ? u : null;

    private static string InPortuguese(JsonElement t, string name) => Part(t, name) is { } both ? Text(both, "pt") ?? "" : Text(t, name) ?? "";

    private static JsonElement? Property(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    private static JsonElement? Part(JsonElement e, string name) => Property(e, name) is { ValueKind: JsonValueKind.Object } v ? v : null;

    private static string? Text(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.String } v && v.GetString()?.Trim() is { Length: > 0 } s ? s : null;

    private static long? Number(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var n) ? n : null;

    private static bool? Flag(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.True or JsonValueKind.False } v ? v.GetBoolean() : null;
}

/// <summary>ThemeLab PS on the internet: the list, the pictures and the themes. Nothing about the user goes in a request.</summary>
public sealed class ThemeLab(IHttpSource http)
{
    private const long MaxCatalogBytes = 4L * 1024 * 1024;
    private const long MaxPreviewBytes = 2L * 1024 * 1024;

    public async Task<IReadOnlyList<CatalogTheme>> ListAsync(CancellationToken ct) =>
        ThemeCatalog.Parse(await GetAsync(ThemeCatalog.Address, MaxCatalogBytes, null, ct).ConfigureAwait(false));

    /// <summary>The picture of the theme as it came; null when there is none or it did not come (the list does without it).</summary>
    public async Task<byte[]?> PreviewAsync(CatalogTheme theme, CancellationToken ct)
    {
        if (theme.Preview is not { } address) return null;
        try { return await GetAsync(address, MaxPreviewBytes, null, ct).ConfigureAwait(false); }
        catch (ThemeLabException) { return null; }
    }

    /// <summary>Downloads to memory and opens the zip only when size and SHA-256 are the ones the catalogue gives.</summary>
    public async Task<ThemePackage> DownloadAsync(CatalogTheme theme, IProgress<double>? progress, CancellationToken ct)
    {
        byte[] body;
        try
        {
            var counted = progress is null ? null : new Bytes(n => progress.Report(Math.Min(1, (double)n / theme.Size)));
            body = await GetAsync(theme.Url, theme.Size, counted, ct).ConfigureAwait(false);
        }
        catch (ThemeLabException e) when (e.InnerException is HttpTooLargeException) { throw NotTheSame(theme); }
        if (body.LongLength != theme.Size || !Convert.ToHexString(SHA256.HashData(body)).Equals(theme.Sha256, StringComparison.OrdinalIgnoreCase))
            throw NotTheSame(theme);
        return ThemePackage.OpenZip(new MemoryStream(body, writable: false), theme.FileName);
    }

    private static ThemeLabException NotTheSame(CatalogTheme theme) =>
        new($"O arquivo do tema {theme.Name} que chegou não é o que o ThemeLab PS publicou, então não usei. Clique em Atualizar e tente de novo.");

    private async Task<byte[]> GetAsync(Uri address, long max, IProgress<long>? progress, CancellationToken ct)
    {
        HttpResult result;
        try { result = await http.GetAsync(address, max, ct, progress).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ThemeLabException("Não consegui falar com o ThemeLab PS. Confira a internet e tente de novo.", e);
        }
        return result is { IsSuccess: true, Body: { } body } ? body
            : throw new ThemeLabException($"O site do ThemeLab PS não entregou o que pedi (resposta {result.Status}). Tente de novo mais tarde.");
    }

    private sealed class Bytes(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
