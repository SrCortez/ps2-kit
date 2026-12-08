using System.Globalization;
using System.Text;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Apps;

/// <summary>Names the user types for an "App do computador": checked, and turned into a safe folder name.</summary>
public static class AppNames
{
    /// <summary>Null when the name is fine; otherwise what to tell the user.</summary>
    public static string? Check(string name)
    {
        if (Ps1Title.Check(name) is { } problem) return problem;
        return Folder(name).Length == 0 ? "Use um nome com letras ou números." : null;
    }

    /// <summary>The name without characters Windows refuses in a file name, and without spaces or dots at the ends.</summary>
    public static string Folder(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => Array.IndexOf(bad, c) < 0).ToArray());
        cleaned = cleaned.Trim(' ', '.');
        return IsReserved(cleaned) ? cleaned + "_" : cleaned;
    }

    /// <summary>
    /// The file name written on the stick (and in <c>boot=</c>): accents stripped, anything but letters, digits, dot, dash and underscore
    /// turned into <c>_</c>, at most 32 characters before the extension, which is kept (<c>.ELF</c> or <c>.elf</c>; <c>.elf</c> when missing).
    /// </summary>
    public static string FileName(string picked)
    {
        var ext = Path.GetExtension(picked);
        var stem = ext.Length == 0 ? picked : picked[..^ext.Length];
        var decomposed = stem.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '-' or '_' ? c : '_');
        }
        var clean = sb.ToString().Trim('.');
        if (clean.Length > 32) clean = clean[..32];
        if (clean.Trim('_').Length == 0) clean = "app";
        return clean + (ext.Equals(".ELF", StringComparison.Ordinal) ? ".ELF" : ".elf");
    }

    /// <summary>CON, PRN, AUX, NUL, COM1-9 and LPT1-9, with or without an extension: Windows cannot create them.</summary>
    internal static bool IsReserved(string name)
    {
        var stem = name.Split('.')[0].TrimEnd(' ');
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4 && stem[3] is >= '1' and <= '9'
                && (stem[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) || stem[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase)));
    }
}
