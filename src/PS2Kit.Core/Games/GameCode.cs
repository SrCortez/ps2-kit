using System.Text.RegularExpressions;

namespace PS2Kit.Core.Games;

/// <summary>PS2 disc code in canonical form, e.g. <c>SLUS_203.12</c>.</summary>
public readonly partial record struct GameCode(string Value)
{
    [GeneratedRegex(@"^([A-Z]{4})[_-](\d{3})\.?(\d{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    /// <summary>The code as used in OPL "ul" names, e.g. <c>SLUS-20312</c>.</summary>
    public string Dashed => (Value ?? "").Replace("_", "-").Replace(".", "");

    public override string ToString() => Value ?? "";

    public static bool TryParse(string? s, out GameCode code)
    {
        code = default;
        if (s is null) return false;
        var m = CodePattern().Match(s.Trim());
        if (!m.Success) return false;
        code = new GameCode($"{m.Groups[1].Value.ToUpperInvariant()}_{m.Groups[2].Value}.{m.Groups[3].Value}");
        return true;
    }
}
