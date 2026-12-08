using System.Text.RegularExpressions;

namespace PS2Kit.Core.Games;

/// <summary>Parsing of a disc's SYSTEM.CNF.</summary>
public static partial class SystemCnf
{
    [GeneratedRegex(@"^[ \t\0\uFEFF]*BOOT2[ \t]*=[ \t]*(?<v>[^\r\n]*)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Boot2Line();

    [GeneratedRegex(@"^[ \t\0\uFEFF]*BOOT[ \t]*=", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Ps1Line();

    [GeneratedRegex(@"^[ \t\0\uFEFF]*BOOT[ \t]*=[ \t]*(?<v>[^\r\n]*)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Ps1BootLine();

    /// <summary>Game code from the BOOT2 line, or null when absent or without a valid code.</summary>
    public static GameCode? ParseBoot2(string text) => CodeOfPath(ParseBoot2Path(text));

    /// <summary>Game code from the PS1 <c>BOOT = cdrom:\SLUS_007.94;1</c> line, or null when absent or without a valid code.</summary>
    public static GameCode? ParseBoot(string text)
    {
        var m = Ps1BootLine().Match(text);
        return m.Success ? CodeOfPath(CleanPath(m.Groups["v"].Value)) : null;
    }

    private static GameCode? CodeOfPath(string? path)
    {
        if (path is null) return null;
        var last = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        return GameCode.TryParse(last, out var code) ? code : null;
    }

    /// <summary>Boot ELF path relative to the disc root (no <c>cdrom0:</c>, no <c>;1</c>), or null.</summary>
    internal static string? ParseBoot2Path(string text)
    {
        var m = Boot2Line().Match(text);
        return m.Success ? CleanPath(m.Groups["v"].Value) : null;
    }

    private static string? CleanPath(string raw)
    {
        var v = raw.Trim(' ', '\t', '\0', '\uFEFF');
        int semi = v.IndexOf(';');
        if (semi >= 0) v = v[..semi];
        int colon = v.IndexOf(':');
        if (colon >= 0) v = v[(colon + 1)..];
        v = v.Trim(' ', '\t', '\0').TrimStart('\\', '/');
        return v.Length == 0 ? null : v;
    }

    /// <summary>True when SYSTEM.CNF has a PS1-style BOOT line.</summary>
    public static bool HasPs1Boot(string text) => Ps1Line().IsMatch(text);
}
