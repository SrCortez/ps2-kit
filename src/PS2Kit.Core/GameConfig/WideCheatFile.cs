using System.Globalization;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.GameConfig;

/// <summary>One file of the widescreen base, already split.</summary>
/// <param name="Hooks">The codes that start with 9 (what OPL needs to run cheats); may be empty.</param>
/// <param name="Cheats">The widescreen cheats, each with a name, never empty; their comments are kept in <see cref="Cheat.Body"/>.</param>
/// <param name="LeftOut">Headings of the sections that were not used ("480p Mode").</param>
/// <param name="ElfCrc">The disc edition the author worked on; null when the file does not say.</param>
/// <param name="HookLines">The same hooks as written in the file, when there is a comment beside one; null otherwise.</param>
/// <param name="Authors">The comment lines that say who made it, as written in the file.</param>
public sealed record WideCheat(IReadOnlyList<string> Hooks, IReadOnlyList<Cheat> Cheats, IReadOnlyList<string> LeftOut, uint? ElfCrc,
    IReadOnlyList<string> Authors, IReadOnlyList<string>? HookLines = null);

/// <summary>
/// Reads a file of the widescreen collection. Nearly all of them keep the widescreen codes right under the Mastercode,
/// told apart only by a comment that OPL does not read: used as they are, the cheat could never be switched off on the PS2.
/// </summary>
public static partial class WideCheatFile
{
    public const string DefaultName = "Tela larga (16:9)";
    public const int MaxHooks = 5;
    private const int MaxAuthors = 3;

    /// <summary>Null when the text has no usable widescreen code.</summary>
    public static WideCheat? Read(string text)
    {
        var hooks = new List<string>();
        var hookLines = new List<string>();
        var groups = new List<Group>();
        var notes = new List<string>(); // comments waiting for the cheat they belong to
        var leftOut = new List<string>();
        string? name = null, section = null;
        Group? current = null;

        foreach (var raw in text.TrimStart('﻿').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (SectionLine().Match(line) is { Success: true } heading)
            {
                var title = heading.Groups["n"].Value.Trim();
                section = IsWideSection(title) ? null : title;
            }
            var code = CheatFile.CodeOf(line);
            if (section is not null)
            {
                // A section whose codes are all commented out does nothing today, so there is nothing to mention.
                if (code is { Length: > 0 } && !leftOut.Contains(section)) leftOut.Add(section);
                continue;
            }

            if (code is null)
            {
                var found = CheatFile.Cut(line).Trim();
                name = NameFrom(found);
                current = null;
                // Loose text that is no name ("* Widescreen hack by …", "gametitle=…") is still the author's: kept as a comment.
                if (name == DefaultName && !CheatFile.IsMaster(found) && found[0] != '"') notes.Add("//" + line);
                else if (CheatFile.CommentOf(line) is { Length: > 0 } beside) notes.Add(beside);
            }
            else if (code.Length == 0) notes.Add(line);
            else if (name is null) continue; // OPL skips a code that comes before any name
            else if (code[0] == '9')
            {
                if (hooks.Contains(code) || hooks.Count == MaxHooks) continue;
                hooks.Add(code);
                hookLines.Add(line);
            }
            else
            {
                if (name == DefaultName) current ??= groups.Find(g => g.Name == DefaultName);
                if (current is null) groups.Add(current = new Group(name));
                current.Body.AddRange(notes);
                notes.Clear();
                current.Codes.Add(code);
                current.Body.Add(line);
            }
        }
        if (groups.Count == 0) return null;
        groups[^1].Body.AddRange(notes);

        var crc = CrcText().Match(text) is { Success: true } m
            ? uint.Parse(m.Groups["c"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : (uint?)null;
        return new WideCheat(hooks,
            [.. groups.Select(g => new Cheat(g.Name, g.Codes, g.Body.Any(CheatFile.HasComment) ? g.Body : null))], leftOut, crc,
            [.. groups.SelectMany(g => g.Body).Concat(hookLines).Select(AuthorOf).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxAuthors)],
            hookLines.Any(CheatFile.HasComment) ? hookLines : null);
    }

    /// <summary>True when the text talks about widescreen and its Mastercode carries codes that are not hooks.</summary>
    public static bool HasGluedMaster(string text, CheatParse parsed) =>
        (text.Contains("widescreen", StringComparison.OrdinalIgnoreCase) || text.Contains("16:9", StringComparison.Ordinal))
        && parsed.Cheats.Any(IsGlued);

    /// <summary>Moves those codes out of the Mastercode into a cheat called <see cref="DefaultName"/>; the rest stays as it is.</summary>
    public static CheatParse SplitMaster(CheatParse parsed)
    {
        var result = new List<Cheat>();
        foreach (var c in parsed.Cheats)
        {
            if (!IsGlued(c))
            {
                result.Add(c);
                continue;
            }
            result.Add(new Cheat(c.Name, [.. c.Codes.Where(k => k[0] == '9')],
                c.Body?.Where(l => CheatFile.HasComment(l) && CheatFile.CodeOf(l) is ['9', ..]).ToList() is { Count: > 0 } own ? own : null));
            result.Add(new Cheat(CheatMerge.FreeName(DefaultName, parsed.Cheats.Concat(result)), [.. c.Codes.Where(k => k[0] != '9')],
                c.Body?.Where(l => CheatFile.CodeOf(l) is not ['9', ..]).ToList()));
        }
        return parsed with { Cheats = result };
    }

    private static bool IsGlued(Cheat c) =>
        CheatFile.IsMaster(c.Name) && c.Codes.Any(k => k[0] == '9') && c.Codes.Any(k => k[0] != '9');

    private sealed class Group(string name)
    {
        public string Name { get; } = name;
        public List<string> Codes { get; } = [];
        public List<string> Body { get; } = [];
    }

    // "patches = CRC" is what is left of a PCSX2 file that became this one; the widescreen codes are inside it.
    private static bool IsWideSection(string title) =>
        title.Contains("wide", StringComparison.OrdinalIgnoreCase) || title.Contains("16:9", StringComparison.Ordinal)
        || title.TrimStart('/').StartsWith("patches", StringComparison.OrdinalIgnoreCase);

    private static string NameFrom(string line) =>
        !CheatFile.IsMaster(line) && line.Length <= CheatFile.MaxName && RealName().IsMatch(line) ? line : DefaultName;

    private static string? AuthorOf(string line)
    {
        var note = line[CheatFile.Cut(line).Length..].TrimStart('/', '#', '*', ' ', '\t').Trim();
        if (!AuthorText().IsMatch(note)) return null;
        return note.Length <= 120 ? note : note[..119] + "…";
    }

    [GeneratedRegex(@"^//\s*\[(?<n>[^\]]+)\]\s*$")]
    private static partial Regex SectionLine();

    [GeneratedRegex(@"ELF[\s_]*CRC\s*[=: ]\s*(?<c>[0-9A-F]{8})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CrcText();

    // At least four characters, starting with a letter, and not a "key=value" line of another program.
    [GeneratedRegex(@"^\p{L}[^=]{3,}$")]
    private static partial Regex RealName();

    [GeneratedRegex(@"\b(?:author\s*[=:]|by\s+\S|credits?\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorText();
}
