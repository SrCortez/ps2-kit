using System.Globalization;
using System.Text;

namespace PS2Kit.Core.Library;

public static class LibrarySearch
{
    /// <summary>Lower case without accents.</summary>
    public static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().ToLowerInvariant();
    }

    /// <summary>Games whose name has every word of the query, ordered by name.</summary>
    public static IReadOnlyList<LibraryGame> Find(IReadOnlyList<LibraryGame> all, string query)
    {
        var words = Fold(query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return all.Where(g => { var n = Fold(g.Name); return words.All(w => n.Contains(w, StringComparison.Ordinal)); })
                  .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                  .ToList();
    }
}
