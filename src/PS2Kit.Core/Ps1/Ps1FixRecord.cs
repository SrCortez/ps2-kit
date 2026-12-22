using System.Text;
using System.Text.Json;

namespace PS2Kit.Core.Ps1;

/// <summary>One file the fix put in the folder of a disc, with the SHA-256 of what was written.</summary>
internal sealed record Ps1FixEntered(string Name, string Sha256);

/// <summary>
/// The record <c>correcao-ps2kit.json</c> in the folder of each disc (stage 16), written before the first change: the
/// fix, the date, what went in (with its SHA-256), what was set aside, and the old and new <c>CHEATS.TXT</c>. No path of
/// the computer in it. It is input from outside when read back: names only count when they are one of the two accepted
/// forms; anything else makes the whole record unusable.
/// </summary>
internal sealed record Ps1FixRecord(
    string Name, DateTimeOffset Date, IReadOnlyList<Ps1FixEntered> Entered, IReadOnlyList<string> SetAside,
    byte[]? CheatsBefore, byte[]? CheatsAfter, bool NewFolder)
{
    public const string FileName = "correcao-ps2kit.json";
    public const string AsideSuffix = ".antes-da-correcao";
    public const int MaxBytes = 1024 * 1024;
    private const int Version = 1;
    internal const int MaxNameLength = 500;

    public static string AsideOf(string name) => name + AsideSuffix;

    public byte[] ToJson()
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteNumber("versao", Version);
            w.WriteString("programa", ProductInfo.Name);
            w.WriteString("correcao", Name);
            w.WriteString("data", Date.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
            w.WriteStartArray("entram");
            foreach (var e in Entered)
            {
                w.WriteStartObject();
                w.WriteString("nome", e.Name);
                w.WriteString("sha256", e.Sha256);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("saem");
            foreach (var s in SetAside)
            {
                w.WriteStartObject();
                w.WriteString("nome", s);
                w.WriteString("guardadoComo", AsideOf(s));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            if (CheatsBefore is null) w.WriteNull("cheatsAntes"); else w.WriteBase64String("cheatsAntes", CheatsBefore);
            if (CheatsAfter is null) w.WriteNull("cheatsDepois"); else w.WriteBase64String("cheatsDepois", CheatsAfter);
            w.WriteBoolean("pastaNova", NewFolder);
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    /// <summary>The record, or null when it is not in the form this program writes.</summary>
    public static Ps1FixRecord? Parse(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            if (!r.TryGetProperty("versao", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || n != Version) return null;
            if (Text(r, "correcao") is not { Length: > 0 and <= MaxNameLength } name) return null;
            var date = Text(r, "data") is { } d && DateTimeOffset.TryParse(d, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : DateTimeOffset.MinValue;

            if (!r.TryGetProperty("entram", out var inList) || inList.ValueKind != JsonValueKind.Array) return null;
            var entered = new List<Ps1FixEntered>();
            foreach (var e in inList.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object || Text(e, "nome") is not { } en || !IsFixName(en)
                    || Text(e, "sha256") is not { Length: 64 } sha || !sha.All(char.IsAsciiHexDigitLower))
                    return null;
                if (entered.Any(x => x.Name.Equals(en, StringComparison.OrdinalIgnoreCase))) return null;
                entered.Add(new Ps1FixEntered(en, sha));
            }

            if (!r.TryGetProperty("saem", out var outList) || outList.ValueKind != JsonValueKind.Array) return null;
            var aside = new List<string>();
            foreach (var s in outList.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object || Text(s, "nome") is not { } sn || !IsFixName(sn)
                    || Text(s, "guardadoComo") is not { } kept || kept != AsideOf(sn))
                    return null;
                if (aside.Any(x => x.Equals(sn, StringComparison.OrdinalIgnoreCase))) return null;
                aside.Add(sn);
            }

            if (!Cheats(r, "cheatsAntes", out var before) || !Cheats(r, "cheatsDepois", out var after)) return null;
            var newFolder = r.TryGetProperty("pastaNova", out var nf) && nf.ValueKind == JsonValueKind.True;
            return new Ps1FixRecord(name, date, entered, aside, before, after, newFolder);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>One of the two names a fix may have: <c>PATCH_n.BIN</c> or <c>TROJAN_n.BIN</c>, nothing else (no path).</summary>
    public static bool IsFixName(string name) => Ps1FixPackReader.FixName().IsMatch(name) && name == Path.GetFileName(name);

    private static string? Text(JsonElement e, string property) =>
        e.TryGetProperty(property, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static bool Cheats(JsonElement r, string property, out byte[]? bytes)
    {
        bytes = null;
        if (!r.TryGetProperty(property, out var p)) return false;
        if (p.ValueKind == JsonValueKind.Null) return true;
        if (p.ValueKind != JsonValueKind.String || !p.TryGetBytesFromBase64(out var b) || b.Length > Ps1CheatsFile.MaxBytes) return false;
        bytes = b;
        return true;
    }

    /// <summary>The record as text, for tests and the documentation.</summary>
    public override string ToString() => Encoding.UTF8.GetString(ToJson());
}
