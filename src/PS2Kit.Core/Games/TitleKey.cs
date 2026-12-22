using System.Globalization;
using System.Text;

namespace PS2Kit.Core.Games;

/// <summary>
/// A game title reduced to what tells one game from another, to find the same game under another disc code (a translation
/// or hack that changed the code). Conservative on purpose: only marks that never name a different game are dropped.
/// </summary>
public static class TitleKey
{
    /// <summary>Words a translation adds at the end of the name ("Jogo - Tradução PT-BR"); dropped only at the end.</summary>
    private static readonly HashSet<string> TrailingMarks = new(StringComparer.Ordinal)
    {
        "traducao", "traduzido", "traduzida", "dublado", "dublada", "legendado", "legendada",
        "pt", "br", "ptbr", "portugues",
    };

    /// <summary>
    /// Lower case, no accents, no text in (), [] or {} ("(BR)", "(USA)", "[PT-BR]"), no translation words at the end, and
    /// no punctuation or spaces ("D.O.N" = "D.O.N.", "Spider-Man" = "Spider Man"). Empty when nothing is left, or when the
    /// title is only a disc code.
    /// </summary>
    public static string Normalize(string? title)
    {
        if (string.IsNullOrWhiteSpace(title) || GameCode.TryParse(title, out _)) return "";
        var plain = new StringBuilder(title.Length);
        var depth = 0;
        foreach (var c in title.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is '(' or '[' or '{') { depth++; continue; }
            if (c is ')' or ']' or '}') { if (depth > 0) depth--; continue; }
            if (depth > 0) continue;
            // A dot or apostrophe joins its neighbours ("D.O.N" = "DON"); any other punctuation separates words.
            if (c is '.' or '\'' or '’' or '`') continue;
            plain.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        var words = plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 0 && TrailingMarks.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return string.Concat(words);
    }
}
