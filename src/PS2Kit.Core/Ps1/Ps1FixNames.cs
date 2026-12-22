using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ps1;

/// <summary>The regions a PS1 disc or a folder of a fix pack is for. A folder may say more than one.</summary>
[Flags]
public enum Ps1Region
{
    Unknown = 0,
    Usa = 1,
    Europe = 2,
    Japan = 4,
    All = Usa | Europe | Japan,
}

/// <summary>
/// How the names of a fix pack are read (stage 16): the region of a code or of a folder, the codes written in a name, and
/// the title key that compares a game of the stick with a folder of the pack (no accents, punctuation, articles, nor what
/// is in parentheses or brackets; Roman and Arabic numbers alike; numbers are part of the name).
/// </summary>
public static partial class Ps1FixNames
{
    [GeneratedRegex(@"(?<![0-9\p{L}])(?<pre>S\p{L}{3})[ _\-]?(?<mid>\d{3})\.?(?<end>\d{2})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CodeInName();

    [GeneratedRegex(@"\(([^()]*)\)|\[([^\[\]]*)\]", RegexOptions.CultureInvariant)]
    private static partial Regex Tags();

    [GeneratedRegex(@"[0-9A-Z]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"[\[(]\s*(v\d+(\.\d+)*)\s*[\])]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionTag();

    /// <summary>The disc versions a folder name says ("v1.0, v1.1"), or "" when it says none.</summary>
    public static string Versions(string name) =>
        string.Join(", ", VersionTag().Matches(name).Select(m => m.Groups[1].Value.ToLowerInvariant()).Distinct());

    [GeneratedRegex(@"^v\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionWord();

    private static readonly HashSet<string> UsaWords = new(["usa", "us", "america", "ntscu", "ntsc-u"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> EuropeWords = new(["europe", "eu", "eur", "pal", "uk", "france", "germany", "spain", "italy"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> JapanWords = new(["japan", "jp", "jpn", "jap", "ntscj", "ntsc-j"], StringComparer.OrdinalIgnoreCase);

    // Words that only name a region, a version or a kind of fix: a folder named only with them is not a title.
    private static readonly HashSet<string> VariantWords = new(
    [
        "usa", "us", "america", "europe", "eu", "eur", "pal", "uk", "france", "germany", "spain", "italy", "japan", "jp",
        "jpn", "jap", "ntsc", "ntscu", "ntscj", "u", "j", "e", "en", "fr", "de", "es", "it", "ver", "version", "versions",
        "all", "region", "regions", "rev", "fix", "fixes", "game", "widescreen", "ws", "patch", "patches", "trojan",
        "disc", "disco", "cd",
    ], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> Articles = new(
        ["the", "a", "an", "o", "os", "as", "um", "uma", "le", "la", "les", "l", "el", "los", "las", "der", "die", "das", "il", "lo", "gli"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Romans =
        ["i", "ii", "iii", "iv", "v", "vi", "vii", "viii", "ix", "x", "xi", "xii", "xiii", "xiv", "xv", "xvi", "xvii", "xviii", "xix", "xx"];

    /// <summary>The region of a disc by the start of its code: SLUS/SCUS USA; SLES/SCES Europe; SLPS/SLPM/SCPS Japan.</summary>
    public static Ps1Region RegionOf(GameCode? code)
    {
        var p = code?.Value is { Length: >= 4 } v ? v[..4].ToUpperInvariant() : "";
        return p switch
        {
            "SLUS" or "SCUS" => Ps1Region.Usa,
            "SLES" or "SCES" => Ps1Region.Europe,
            "SLPS" or "SLPM" or "SCPS" => Ps1Region.Japan,
            _ => Ps1Region.Unknown,
        };
    }

    /// <summary>
    /// The regions a name says: in its parentheses or brackets ("(USA)", "[All versions]"), or the whole name when it is
    /// only region words ("USA", "PAL"), or a code written in it. Unknown when it says none.
    /// </summary>
    public static Ps1Region RegionOfName(string name)
    {
        var r = Ps1Region.Unknown;
        foreach (Match m in Tags().Matches(name))
            r |= RegionOfWords(m.Groups[1].Success && m.Groups[1].Length > 0 ? m.Groups[1].Value : m.Groups[2].Value, tag: true);
        var bare = Tags().Replace(name, " ");
        var words = WordsOf(bare);
        if (words.Count > 0 && words.All(w => VariantWords.Contains(w) || IsNumber(w) || VersionWord().IsMatch(w)))
            r |= RegionOfWords(bare, tag: true);
        foreach (var code in CodesIn(name)) r |= RegionOf(code);
        return r;
    }

    /// <summary>The region words of a text that is a tag or a file name ("USA Ver CHEATS.TXT").</summary>
    internal static Ps1Region RegionOfWords(string text, bool tag)
    {
        var r = Ps1Region.Unknown;
        var lower = text.ToLowerInvariant();
        if (tag && (lower.Contains("all versions", StringComparison.Ordinal) || lower.Contains("all regions", StringComparison.Ordinal)
                    || lower.Trim() == "all"))
            return Ps1Region.All;
        var normalized = lower.Replace("ntsc-u", "ntscu", StringComparison.Ordinal).Replace("ntsc-j", "ntscj", StringComparison.Ordinal);
        foreach (var w in WordsOf(normalized))
        {
            if (UsaWords.Contains(w) || (tag && w == "u")) r |= Ps1Region.Usa;
            else if (EuropeWords.Contains(w) || (tag && w == "e")) r |= Ps1Region.Europe;
            else if (JapanWords.Contains(w) || (tag && w == "j")) r |= Ps1Region.Japan;
        }
        return r;
    }

    /// <summary>The codes of PS1 discs written in a name ("SLUS_012.34", "SLUS-01234", "SLUS01234"), in order, once each.</summary>
    public static IReadOnlyList<GameCode> CodesIn(string name)
    {
        var list = new List<GameCode>();
        foreach (Match m in CodeInName().Matches(name))
        {
            if (GameCode.TryParse($"{m.Groups["pre"].Value}_{m.Groups["mid"].Value}.{m.Groups["end"].Value}", out var code) && !list.Contains(code))
                list.Add(code);
        }
        return list;
    }

    /// <summary>
    /// The title of a name, to compare: what is in parentheses and brackets and the codes go; accents, punctuation and
    /// articles go; Roman numbers become Arabic. "" when nothing is left.
    /// </summary>
    public static string TitleKey(string name) => string.Join(" ", TitleWords(name));

    /// <summary>
    /// <see cref="TitleKey"/> without the words that only name a region, a version or a kind of fix: "" for "USA",
    /// "v1.1", "16-9", "Widescreen". Two folders with the same core are variants of one game.
    /// </summary>
    public static string CoreKey(string name)
    {
        var rest = TitleWords(name).Where(w => !VariantWords.Contains(w) && !VersionWord().IsMatch(w)).ToList();
        // Only numbers left ("16 9", "4 3", "1 1"): the name says a variant, not a title.
        return rest.All(IsNumber) ? "" : string.Join(" ", rest);
    }

    private static List<string> TitleWords(string name)
    {
        var text = Tags().Replace(name, " ");
        text = CodeInName().Replace(text, " ");
        var words = new List<string>();
        foreach (var raw in WordsOf(Plain(text)))
        {
            var w = raw.ToLowerInvariant();
            if (Articles.Contains(w)) continue;
            var roman = Array.IndexOf(Romans, w);
            words.Add(roman >= 0 ? (roman + 1).ToString(CultureInfo.InvariantCulture) : w);
        }
        return words;
    }

    private static bool IsNumber(string w) => w.Length > 0 && w.All(char.IsAsciiDigit);

    private static List<string> WordsOf(string text) => Word().Matches(text).Select(m => m.Value).ToList();

    /// <summary>The text without accents ("é" to "e"); letters outside A–Z that remain are dropped by the word split.</summary>
    private static string Plain(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }
}
