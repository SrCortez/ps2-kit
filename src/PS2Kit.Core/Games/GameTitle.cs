using System.Text.RegularExpressions;

namespace PS2Kit.Core.Games;

/// <summary>Which title a game gets: the one in the file name wins over the database.</summary>
public static partial class GameTitle
{
    // Code at the start (SLUS_203.12, SLUS-20312, SLUS20312), optionally in [] or (), then any run of . space - _
    [GeneratedRegex(@"^[\[(]?[A-Za-z]{4}[_-]?\d{3}\.?\d{2}[\])]?[. \-_]*")]
    private static partial Regex LeadingCode();

    /// <summary>
    /// The file name without extension and without the leading disc code, tidied by
    /// <see cref="GameFileName.SanitizeTitle"/>; null when nothing but a code (or nothing) is left.
    /// </summary>
    public static string? FromFileName(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var rest = LeadingCode().Replace(stem, "", 1);
        var onlyCode = LeadingCode().Match(rest) is { Success: true } m && m.Length == rest.Length;
        if (onlyCode) return null;
        var title = GameFileName.SanitizeTitle(rest);
        return title.Length == 0 ? null : title;
    }

    /// <summary>The disc code the file name starts with, as written (e.g. <c>SLUS-20312</c>); null when it does not start with one.</summary>
    public static string? LeadingCodeOf(string fileName)
    {
        var m = LeadingCode().Match(Path.GetFileNameWithoutExtension(fileName));
        if (!m.Success) return null;
        var text = m.Value.Trim('[', ']', '(', ')', '.', ' ', '-', '_');
        return text.Length == 0 ? null : text;
    }

    /// <summary>File-name title, else the database title, else the code, else the cleaned file name.</summary>
    public static string For(string fileName, GameCode? code, ITitleLookup? db)
    {
        if (FromFileName(fileName) is { } fromFile) return fromFile;
        if (code is { } c)
        {
            if (db?.Find(c) is { Length: > 0 } known && GameFileName.SanitizeTitle(known) is { Length: > 0 } clean) return clean;
            return c.Value;
        }
        return GameFileName.SanitizeTitle(Path.GetFileNameWithoutExtension(fileName));
    }
}
