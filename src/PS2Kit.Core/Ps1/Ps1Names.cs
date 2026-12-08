using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.Ps1;

/// <summary>Names of a PS1 game: readable name, OPL title and the ASCII names written to the drive.</summary>
public static partial class Ps1Names
{
    public const int MaxFileBase = 48;
    private const string FatForbidden = "\\/:*?\"<>|";

    [GeneratedRegex(@"\s*\((?:Disc|Disco|Track)\s*\d+\)", RegexOptions.IgnoreCase)]
    private static partial Regex DiscOrTrack();

    [GeneratedRegex(@"\((?:Disc|Disco)\s*(?<n>\d+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex DiscNumberTag();

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>The file name without "(Disc N)", "(Disco N)" and "(Track N)".</summary>
    public static string BaseName(string fileNameWithoutExt) =>
        Collapse(DiscOrTrack().Replace(fileNameWithoutExt, " "));

    /// <summary>The disc number written as "(Disc N)" or "(Disco N)" in the name, or 1 when there is none.</summary>
    public static int DiscNumber(string fileNameWithoutExt)
    {
        var m = DiscNumberTag().Match(fileNameWithoutExt);
        return m.Success && int.TryParse(m.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? n : 1;
    }

    /// <summary>The name without anything in parentheses or brackets (the OPL title).</summary>
    public static string OplTitle(string name)
    {
        var t = Collapse(Bracketed().Replace(name, " "));
        return t.Length > 0 ? t : Collapse(name);
    }

    /// <summary>ASCII-only base for file names on the drive, at most <see cref="MaxFileBase"/> characters.</summary>
    public static string FileBase(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c is < ' ' or > '~' || FatForbidden.Contains(c) ? ' ' : c);
        }
        var s = Collapse(sb.ToString());
        if (s.Length > MaxFileBase) s = s[..MaxFileBase];
        s = s.TrimEnd(' ', '.');
        // A name made only of non-Latin letters would end up empty; the drive still needs a file name.
        return s.Length > 0 ? s : "Jogo de PS1";
    }

    /// <summary>"&lt;FileBase&gt;.VCD" for one disc, "D{n}_&lt;FileBase&gt;.VCD" for several.</summary>
    public static string VcdFileName(Ps1Game g, int discNumber) =>
        g.MultiDisc ? $"D{discNumber}_{FileBase(g.Name)}.VCD" : $"{FileBase(g.Name)}.VCD";

    /// <summary>"XX.&lt;VCD name of disc 1 without .VCD&gt;.ELF", the launcher the OPL lists.</summary>
    public static string ElfName(Ps1Game g) => $"XX.{VcdFileName(g, 1)[..^4]}.ELF";

    private static string Collapse(string s) => Spaces().Replace(s, " ").Trim();
}
