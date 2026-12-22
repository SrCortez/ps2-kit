using System.Text;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary>One record of ul.cfg exactly as it is on the drive: its position and its 64 bytes.</summary>
public sealed record UlRawRecord(int Index, byte[] Bytes)
{
    /// <summary>Latin-1, up to the first NUL of the 32-byte name field (another program may have written accents).</summary>
    public string Name { get; } = CString(Bytes.AsSpan(0, 32));

    /// <summary>The code field as written, up to the first NUL.</summary>
    public string CodeText { get; } = CString(Bytes.AsSpan(35, 12));

    /// <summary>Only when the code field is a canonical game code (the rule of <see cref="UlEntry.FromBytes"/>); null for a broken record.</summary>
    public GameCode? Code { get; } = GameCode.TryParse(CString(Bytes.AsSpan(35, 12)), out var c) && c.Value == CString(Bytes.AsSpan(35, 12)) ? c : null;

    public byte Parts => Bytes[47];
    public byte Media => Bytes[48];

    private static string CString(ReadOnlySpan<byte> field)
    {
        int nul = field.IndexOf((byte)0);
        if (nul >= 0) field = field[..nul];
        return Encoding.Latin1.GetString(field);
    }

    public bool Equals(UlRawRecord? other) =>
        other is not null && Index == other.Index && Bytes.AsSpan().SequenceEqual(other.Bytes);

    public override int GetHashCode() => HashCode.Combine(Index, Bytes.Length);
}

/// <summary>A name for a game in parts and whether its sum is the one in the names of the parts.</summary>
public sealed record UlName(string Text, bool Matches);

/// <summary>
/// The sum in the names of the parts does not give the name back; it only tells whether a candidate is right
/// (<see cref="UsbaCrc32"/>). This tries the names other programs may have written for a title.
/// </summary>
public static class UlNameFinder
{
    private static readonly char[] Symbols = [':', '/', '\\', '|', '?', '*', '"', '<', '>'];

    /// <summary>Distinct names other programs may have written for this title, best first; ASCII, 1 to 32 characters.</summary>
    internal static IReadOnlyList<string> Variants(string title, GameCode code) => Collect(TitleVariants(title, code).Concat(CodeVariants(code)));

    /// <summary>
    /// The first candidate whose sum is <paramref name="nameCrc"/>: names already known (records of ul.cfg, kept copies),
    /// then the variants of the base title, then the code. Otherwise the suggestion: the base title as a ul name, else the
    /// code, with <see cref="UlName.Matches"/> false. A known name is never suggested: it may be another game's.
    /// </summary>
    public static UlName Find(uint nameCrc, GameCode code, IEnumerable<string> known, string? baseTitle)
    {
        var candidates = known.Where(IsUlName)
            .Concat(string.IsNullOrWhiteSpace(baseTitle) ? [] : TitleVariants(baseTitle, code))
            .Concat(CodeVariants(code));
        foreach (var c in Collect(candidates))
            if (UsbaCrc32.Compute(c) == nameCrc) return new UlName(c, true);
        return new UlName(string.IsNullOrWhiteSpace(baseTitle) ? code.Value : GameFileName.ForUl(baseTitle, code), false);
    }

    /// <summary>
    /// What a typed name becomes: itself or one of its variants when the sum matches, else its ul form
    /// (<see cref="GameFileName.ForUl"/>). Null when nothing usable was typed (empty, or only symbols).
    /// </summary>
    public static UlName? FromTyped(uint nameCrc, GameCode code, string typed)
    {
        if (string.IsNullOrWhiteSpace(typed) || GameFileName.UlAscii(typed).Trim().Length == 0) return null;
        var candidates = Collect(new[] { typed }.Where(IsUlName).Concat(TitleVariants(typed, code)));
        foreach (var c in candidates)
            if (UsbaCrc32.Compute(c) == nameCrc) return new UlName(c, true);
        var ul = GameFileName.ForUl(typed, code);
        return new UlName(ul, UsbaCrc32.Compute(ul) == nameCrc);
    }

    /// <summary>A name that fits a ul.cfg record as it is: 1 to 32 printable ASCII characters.</summary>
    public static bool IsUlName(string? s) =>
        !string.IsNullOrEmpty(s) && s.Length <= UlEntry.NameMax && s.All(ch => ch is >= ' ' and <= '~');

    private static IEnumerable<string> TitleVariants(string title, GameCode code)
    {
        var trimmed = title.Trim();
        var noSymbols = string.Join(' ', new string(trimmed.Where(ch => Array.IndexOf(Symbols, ch) < 0).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var bases = new[]
        {
            GameFileName.ForUl(title, code),
            Cut(trimmed, 32),
            Cut(GameFileName.UlAscii(title), 32),
            Cut(noSymbols, 32),
            Cut(AsciiOnly(noSymbols), 32),
        };
        var cut31 = new[] { Cut(GameFileName.ForUl(title, code), 31), Cut(trimmed, 31), Cut(GameFileName.UlAscii(title), 31), Cut(noSymbols, 31), Cut(AsciiOnly(noSymbols), 31) };
        var all = bases.Concat(cut31).ToList();
        return all.Concat(all.Select(s => s.ToUpperInvariant()));
    }

    private static IEnumerable<string> CodeVariants(GameCode code) =>
        [code.Value, code.Dashed, code.Value.Replace("_", "").Replace(".", "")];

    private static IReadOnlyList<string> Collect(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var n in names)
            if (IsUlName(n) && seen.Add(n)) list.Add(n);
        return list;
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

    /// <summary>Without accents, without what is not printable ASCII; spaces untouched.</summary>
    private static string AsciiOnly(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
            if (ch is >= ' ' and <= '~') sb.Append(ch);
        return sb.ToString();
    }
}
