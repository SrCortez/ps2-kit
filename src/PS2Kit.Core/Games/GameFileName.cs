using System.Globalization;
using System.Text;
using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Games;

/// <summary>
/// The ISO naming the kit writes on its own, on every file system: with the game code. The current OPL beta does not
/// list an ISO named by title only (OPL issues #1749, #1805, #1812), and every OPL lists the one with the code.
/// </summary>
public static class GameNaming
{
    public const IsoNaming Default = IsoNaming.Old;
}

/// <summary>
/// How a whole ISO is named. Old = game code in the file name (every OPL). New = title only, OPL 0.9.3 or later
/// reads the code from SYSTEM.CNF. See docs/nomes-dos-jogos.md.
/// </summary>
public enum IsoNaming { Old, New }

/// <summary>File names OPL accepts for games on USB.</summary>
public static class GameFileName
{
    /// <summary>Longest game name stored in a ul.cfg record.</summary>
    public const int UlNameMax = 32;

    /// <summary>
    /// Longest title OPL 0.9 to 1.1 lists (ISO_GAME_NAME_MAX = 64 there, 160 only since 1.2.0; 32 in 0.8).
    /// Counted in UTF-8 bytes, which is what OPL's strlen sees.
    /// </summary>
    public const int IsoTitleMaxBytes = 64;

    /// <summary>
    /// Old naming: <c>SLUS_203.12.Final Fantasy X.iso</c>. New naming: <c>Final Fantasy X.iso</c>.
    /// The title is cut at <see cref="IsoTitleMaxBytes"/> so every OPL from 0.9 on lists the game.
    /// </summary>
    public static string ForIso(GameCode code, string title, IsoNaming naming = IsoNaming.Old, string extension = ".iso")
    {
        var name = CutToBytes(SanitizeTitle(title), IsoTitleMaxBytes).TrimEnd(' ', '.', '-');
        if (name.Length == 0) name = code.Value;
        return naming == IsoNaming.New ? NotReserved(name) + extension : code.Value + "." + name + extension;
    }

    /// <summary>
    /// A title-only name whose first word is a Windows device (CON, AUX, NUL, COM1...) gets a <c>_</c> right after that word:
    /// the title comes from a downloaded list, and "AUX.iso" would open the device instead of creating a file.
    /// </summary>
    private static string NotReserved(string name)
    {
        if (!Apps.AppNames.IsReserved(name)) return name;
        var dot = name.IndexOf('.');
        return dot < 0 ? name + "_" : name[..dot] + "_" + name[dot..];
    }

    private static string CutToBytes(string text, int maxBytes)
    {
        var bytes = 0;
        var chars = 0;
        // Runes, so a surrogate pair (emoji and other astral characters) is never split.
        foreach (var rune in text.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > maxBytes) break;
            bytes += rune.Utf8SequenceLength;
            chars += rune.Utf16SequenceLength;
        }
        return text[..chars];
    }

    /// <summary>Replaces separators with " - ", drops characters Windows/OPL reject and tidies spaces.</summary>
    public static string SanitizeTitle(string title)
    {
        var sb = new StringBuilder(title.Length + 8);
        foreach (var c in title)
        {
            switch (c)
            {
                case ':' or '/' or '\\' or '|': sb.Append(" - "); break;
                case '?' or '*' or '"' or '<' or '>': break;
                default:
                    if (!char.IsControl(c)) sb.Append(c);
                    break;
            }
        }
        var parts = sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts).Trim(' ', '.', '-');
    }

    private static readonly Dictionary<char, string> Transliteration = new()
    {
        ['ø'] = "o", ['Ø'] = "O", ['ß'] = "ss", ['æ'] = "ae", ['Æ'] = "AE",
        ['œ'] = "oe", ['Œ'] = "OE", ['đ'] = "d", ['Đ'] = "D", ['ł'] = "l", ['Ł'] = "L",
    };

    /// <summary>
    /// ASCII-only name of at most <see cref="UlNameMax"/> bytes for ul.cfg;
    /// the disc code when nothing ASCII is left.
    /// </summary>
    public static string ForUl(string title, GameCode code)
    {
        var ascii = UlAscii(title);
        if (ascii.Length > UlNameMax) ascii = ascii[..UlNameMax];
        ascii = ascii.Trim();
        return ascii.Length == 0 ? code.Value : ascii;
    }

    /// <summary>The ASCII-only form of a title as ul.cfg would store it, before it is cut to <see cref="UlNameMax"/>.</summary>
    public static string UlAscii(string title)
    {
        var translit = new StringBuilder(title.Length);
        foreach (var c in SanitizeTitle(title))
            translit.Append(Transliteration.TryGetValue(c, out var r) ? r : c.ToString());
        var decomposed = translit.ToString().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is >= ' ' and <= '~') sb.Append(c);
        }
        return sb.ToString();
    }
}
