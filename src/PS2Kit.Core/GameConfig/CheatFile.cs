using System.Text;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.GameConfig;

/// <summary>One cheat: a name and its raw codes, each normalized to <c>XXXXXXXX YYYYYYYY</c>.</summary>
/// <param name="Body">
/// The lines as they were in the file, comments included, when there was any comment: who made the cheat is written there,
/// and saving must not erase it. Null when there was none. <paramref name="Codes"/> always decides what is written.
/// </param>
public sealed record Cheat(string Name, IReadOnlyList<string> Codes, IReadOnlyList<string>? Body = null);

/// <summary>Result of reading a cheat text. <paramref name="Ignored"/> counts name lines that were discarded.</summary>
public sealed record CheatParse(IReadOnlyList<Cheat> Cheats, int Ignored);

/// <summary>Reads and writes the OPL cheat file (<c>CHT/&lt;startup&gt;.cht</c>), following OPL's own parsing rules.</summary>
public static class CheatFile
{
    public const int MaxCheats = 250;
    /// <summary>OPL loads at most this many code lines among the cheats switched ON; a file may hold more (not a save blocker).</summary>
    public const int MaxCodeLines = 255;
    public const int MaxName = 128;

    /// <summary>OPL reads lines of at most 255 bytes and takes the rest of a longer one as a new line, which would become a cheat name.</summary>
    private const int MaxLineBytes = 250;

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex Hex16 = new("^[0-9A-Fa-f]{16}$", RegexOptions.Compiled);

    /// <summary>The text of a cheat file: UTF-8, or the old Windows encoding when it is not valid UTF-8 (author names have accents).</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }

    /// <summary>
    /// Reads the cheats. A comment above a name belongs to that cheat, not to the one before it: that is where authors sign.
    /// Text that became no cheat is counted and also kept, as a comment of the next one.
    /// </summary>
    public static CheatParse Parse(string text)
    {
        var cheats = new List<(string Name, List<string> Codes, List<string> Body)>();
        var notes = new List<string>(); // comments waiting for the code that says whose they are
        var ignored = 0;
        string? pending = null;   // last name that has not received a code yet
        var pendingIsTitle = false; // the pending line is the game title ("Nome /ID SLUS_123.45"): never a loss to report
        var open = false;         // the last cheat in the list still accepts more codes

        foreach (var raw in text.Split('\n'))
        {
            var line = Cut(raw.Replace("\r", "")).Trim();
            if (line.Length == 0)
            {
                var note = raw.Trim();
                if (note.Length > 0) notes.Add(note);
                continue;
            }
            var digits = Digits(line);
            if (Hex16.IsMatch(digits))
            {
                var code = Normalize(digits);
                if (pending is not null)
                {
                    cheats.Add((pending, [code], [.. notes, raw.Trim()]));
                    pending = null;
                    pendingIsTitle = false;
                    open = true;
                }
                else if (open)
                {
                    cheats[^1].Codes.Add(code);
                    cheats[^1].Body.AddRange([.. notes, raw.Trim()]);
                }
                else continue; // a code before any name belongs to no cheat and is skipped
                notes.Clear();
            }
            else
            {
                if (pending is not null && !pendingIsTitle)
                {
                    ignored++;
                    notes.Add("// " + pending);
                }
                pending = line;
                if (CommentOf(raw) is { Length: > 0 } beside) notes.Add(beside);
                pendingIsTitle = IsTitle(line);
                open = false;
            }
        }
        if (pending is not null && !pendingIsTitle) ignored++;
        if (cheats.Count > 0) cheats[^1].Body.AddRange(notes);
        return new CheatParse([.. cheats.Select(c => new Cheat(c.Name, c.Codes, c.Body.Any(HasComment) ? c.Body : null))], ignored);
    }

    /// <summary>Null when the list can be written; otherwise a pt-BR message naming the bad cheat and what to do.</summary>
    public static string? Problem(IReadOnlyList<Cheat> cheats)
    {
        if (cheats.Count > MaxCheats)
            return $"São {cheats.Count} cheats e o OPL aceita no máximo {MaxCheats}. Tire algumas cheats da lista.";
        for (var i = 0; i < cheats.Count; i++)
        {
            var c = cheats[i];
            var name = c.Name.Trim();
            var who = $"Cheat {i + 1} ({name})";
            if (name.Length == 0) return $"{who}: o nome está vazio. Escreva um nome para a cheat.";
            if (name.Contains('#') || name.Contains("//", StringComparison.Ordinal))
                return $"{who}: o nome não pode ter # nem //. Tire esses sinais do nome.";
            if (name.Contains('\n') || name.Contains('\r'))
                return $"{who}: o nome tem uma quebra de linha. Escreva o nome em uma linha só.";
            if (Hex16.IsMatch(name.Replace(" ", "")))
                return $"{who}: o nome parece um código (16 dígitos de 0 a 9 e A a F) e o OPL leria como código. Escreva um nome com letras.";
            if (name.Length > MaxName)
                return $"{who}: o nome tem {name.Length} letras e o máximo é {MaxName}. Encurte o nome.";
            if (c.Codes.Count == 0) return $"{who}: não tem nenhum código. Acrescente um código ou tire a cheat.";
            foreach (var code in c.Codes)
                if (!Hex16.IsMatch(code.Replace(" ", "")))
                    return $"{who}: o código \"{code}\" não é válido. Use 16 dígitos de 0 a 9 e A a F, como 10B8DAFA 00003F00.";
        }
        return null;
    }

    /// <summary>Builds the file: a title line, the Mastercode first, then the cheats in the given order. CRLF, UTF-8 without BOM.</summary>
    public static byte[] ToBytes(string title, string code, IReadOnlyList<Cheat> cheats)
    {
        var sb = new StringBuilder();
        sb.Append('"').Append(CleanTitle(title).Trim()).Append(" /ID ").Append(code).Append("\"\r\n");
        List<Cheat> ordered = [.. cheats.Where(c => IsMaster(c.Name)), .. cheats.Where(c => !IsMaster(c.Name))];
        foreach (var c in ordered)
        {
            sb.Append(c.Name.Trim()).Append("\r\n");
            var body = BodyOf(c).ToList();
            // Comments after the last code would be read back as the next cheat's: they go above the codes.
            var end = body.FindLastIndex(l => CodeOf(l) is { Length: > 0 }) + 1;
            if (!ReferenceEquals(c, ordered[^1]) && end < body.Count) body = [.. body[end..], .. body[..end]];
            foreach (var line in body.SelectMany(Shorten)) sb.Append(line).Append("\r\n");
        }
        return new UTF8Encoding(false).GetBytes(sb.ToString());
    }

    /// <summary>
    /// The lines to write under the name: the original ones while the codes are still the same; when the user changed them,
    /// the comments and then the codes; and only the codes when nothing of the original is left (it is another cheat now).
    /// </summary>
    private static IEnumerable<string> BodyOf(Cheat c)
    {
        var codes = c.Codes.Select(k => Normalize(k.Replace(" ", ""))).ToList();
        if (c.Body is null) return codes;
        // A line OPL would read as a name never gets here from Parse; dropped all the same.
        var body = c.Body.Select(l => (Text: l, Code: CodeOf(l))).Where(l => l.Code is not null).ToList();
        var original = body.Where(l => l.Code!.Length > 0).Select(l => l.Code!).ToList();
        if (original.SequenceEqual(codes)) return body.Select(l => HasComment(l.Text) ? l.Text : l.Code!);
        if (!original.Intersect(codes).Any()) return codes;
        // A comment beside a code goes with that code.
        var beside = body.Where(l => l.Code!.Length > 0 && HasComment(l.Text)).DistinctBy(l => l.Code).ToDictionary(l => l.Code!, l => l.Text);
        return [.. body.Where(l => l.Code!.Length == 0).Select(l => l.Text), .. codes.Select(k => beside.GetValueOrDefault(k, k))];
    }

    private static IEnumerable<string> Shorten(string line)
    {
        while (Encoding.UTF8.GetByteCount(line) > MaxLineBytes)
        {
            var (end, bytes) = (0, 0);
            foreach (var r in line.EnumerateRunes())
            {
                if (bytes + r.Utf8SequenceLength > MaxLineBytes) break;
                bytes += r.Utf8SequenceLength;
                end += r.Utf16SequenceLength;
            }
            yield return line[..end];
            line = "//" + line[end..];
        }
        yield return line;
    }

    /// <summary>The code of one line, "" for a line that is only a comment, null for anything OPL would read as a name.</summary>
    internal static string? CodeOf(string line)
    {
        if (line.AsSpan().ContainsAny('\r', '\n')) return null;
        var digits = Digits(Cut(line));
        return digits.Length == 0 ? "" : Hex16.IsMatch(digits) ? Normalize(digits) : null;
    }

    /// <summary>The comment at the end of a line, with its sign; empty without one.</summary>
    internal static string CommentOf(string line) => line[Cut(line).Length..].Trim();

    // OPL takes any blank between the two halves of a code, tabs included.
    private static string Digits(string line) => Spaces.Replace(line, "");

    internal static bool HasComment(string line) => Cut(line).Length < line.Length;

    /// <summary>True for the names OPL treats as the always-on master code.</summary>
    public static bool IsMaster(string name)
    {
        var n = Spaces.Replace(name.Trim(), " ").ToLowerInvariant();
        return n is "mastercode" or "master code" or "enable code (must be on)";
    }

    private static string Normalize(string digits16) => (digits16[..8] + " " + digits16[8..]).ToUpperInvariant();

    // The title line OPL expects on top ("God Hand /ID SLUS_215.03"); the program writes its own, so it is not counted as lost.
    private static bool IsTitle(string line) => line.Length >= 2 && line[0] == '"' && line[^1] == '"';

    // OPL drops everything from the first '#' or '//' on a line.
    internal static string Cut(string line)
    {
        var cut = line.Length;
        var h = line.IndexOf('#');
        if (h >= 0) cut = h;
        var s = line.IndexOf("//", StringComparison.Ordinal);
        if (s >= 0 && s < cut) cut = s;
        return line[..cut];
    }

    // In the title the comment signs become spaces instead of cutting the line.
    private static string CleanTitle(string title) => title.Replace("//", " ").Replace('#', ' ');
}
