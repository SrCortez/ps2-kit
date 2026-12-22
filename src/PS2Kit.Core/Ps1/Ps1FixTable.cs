using System.Text.Json;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ps1;

/// <summary>
/// Our table of a fix pack (stage 16, <c>correcoes-ps1.json</c>, inside the program): the path of a folder of the pack →
/// the codes of the discs it is for. Only names and codes, nothing of the pack. The path is relative to the folder that
/// holds the game folders, with "\"; a folder of the pack is found by its last path parts, whatever level the person
/// chose. A malformed entry is left out alone; a file that is not the format (or a newer one) gives an empty table.
/// </summary>
public sealed class Ps1FixTable
{
    public const string ResourceName = "correcoes-ps1.json";
    private const int Version = 1;

    private readonly List<(string[] Parts, IReadOnlyList<GameCode> Codes)> _entries;

    private Ps1FixTable(List<(string[] Parts, IReadOnlyList<GameCode> Codes)> entries) => _entries = entries;

    public static Ps1FixTable Empty { get; } = new([]);

    /// <summary>How many entries were taken.</summary>
    public int Count => _entries.Count;

    /// <summary>The table inside the program.</summary>
    public static Ps1FixTable Load()
    {
        using var stream = typeof(Ps1FixTable).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return Empty;
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Reads a table in the format <c>{"versao":1,"correcoes":[{"pasta":"…","codigos":["SLUS_000.00"]}]}</c>.</summary>
    public static Ps1FixTable Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 }); }
        catch (JsonException) { return Empty; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("versao", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || n != Version
                || !root.TryGetProperty("correcoes", out var list) || list.ValueKind != JsonValueKind.Array)
                return Empty;
            var entries = new List<(string[], IReadOnlyList<GameCode>)>();
            foreach (var item in list.EnumerateArray())
                if (Entry(item) is { } e) entries.Add(e);
            return new Ps1FixTable(entries);
        }
    }

    private static (string[], IReadOnlyList<GameCode>)? Entry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("pasta", out var p) || p.ValueKind != JsonValueKind.String
            || !item.TryGetProperty("codigos", out var c) || c.ValueKind != JsonValueKind.Array)
            return null;
        var parts = Parts(p.GetString() ?? "");
        if (parts is null) return null;
        var codes = new List<GameCode>();
        foreach (var x in c.EnumerateArray())
        {
            if (x.ValueKind != JsonValueKind.String || !GameCode.TryParse(x.GetString(), out var code)
                || !(x.GetString() ?? "").Trim().Equals(code.Value, StringComparison.OrdinalIgnoreCase))
                return null;   // a code that is not in the form SLUS_000.00 drops the whole entry
            if (!codes.Contains(code)) codes.Add(code);
        }
        return codes.Count == 0 ? null : (parts, codes);
    }

    /// <summary>The parts of a relative path; null when it is empty, rooted or has an empty, "." or ".." part.</summary>
    private static string[]? Parts(string path)
    {
        if (path.Length == 0 || path.Length > 1024 || path.Contains(':') || path.StartsWith('\\') || path.StartsWith('/')) return null;
        var parts = path.Split('\\', '/');
        foreach (var part in parts)
            if (part.Trim().Length == 0 || part is "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        return parts;
    }

    /// <summary>
    /// The codes of the folder at <paramref name="folderPath"/> (a full path): the entry whose parts are the last parts of
    /// the path, the longest one when more match. Null when the folder is not in the table.
    /// </summary>
    public IReadOnlyList<GameCode>? CodesFor(string folderPath)
    {
        var path = folderPath.TrimEnd('\\', '/').Split('\\', '/');
        IReadOnlyList<GameCode>? best = null;
        var bestLength = 0;
        foreach (var (parts, codes) in _entries)
        {
            if (parts.Length > path.Length || parts.Length <= bestLength) continue;
            var same = true;
            for (var i = 1; i <= parts.Length && same; i++)
                same = string.Equals(parts[^i], path[^i], StringComparison.OrdinalIgnoreCase);
            if (!same) continue;
            best = codes;
            bestLength = parts.Length;
        }
        return best;
    }
}
