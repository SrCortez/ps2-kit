using System.Text.RegularExpressions;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Library;

/// <summary>One file to rename. <c>Folder</c> is the subfolder relative to the library folder ("" at the root).</summary>
public sealed record LibraryRename(string FromPath, string ToPath, string Folder, string Reason)
{
    public string FromName => Path.GetFileName(FromPath);
    public string ToName => Path.GetFileName(ToPath);
}

/// <summary>A file the renaming leaves alone, and why (in Portuguese, for the user).</summary>
public sealed record LibrarySkip(string Path, string Reason);

public sealed record LibraryNamePlan(IReadOnlyList<LibraryRename> Renames, IReadOnlyList<LibrarySkip> Skipped);

/// <summary>Works out the standard file name of every ISO in the library: <c>CODE.Title (BR) (DUB).iso</c>. Touches no disk.</summary>
public static class LibraryNames
{
    private const int MaxPathLength = 259;

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Tried in this order against the end of the title; each says whether it means BR and/or DUB.
    private static readonly (Regex Pattern, bool Br, bool Dub)[] Marks =
    [
        (new Regex(@"(?<![A-Za-z0-9])(?:\(\s*Dublado\s*\)|Dublado)$", Opts), true, true),
        (new Regex(@"(?<![A-Za-z0-9])(?:DUB[ _-]+(?:PT[ -]?)?BR|BR[ _-]+DUB)$", Opts), true, true),
        (new Regex(@"(?<![A-Za-z0-9])\(\s*DUB\s*\)$", Opts), false, true),
        (new Regex(@"(?<![A-Za-z0-9])(?:\(\s*(?:PT[ -]?)?BR\s*\)|\[\s*BR\s*\]|(?:PT[ -]?)?BR)$", Opts), true, false),
    ];

    /// <summary>Writes the trailing BR / DUB marks the standard way: <c>Title (BR) (DUB)</c>. Any other ending is left alone.</summary>
    public static string StandardMarks(string title)
    {
        title = title.TrimEnd();
        var rest = title;
        bool br = false, dub = false, found = false;
        while (true)
        {
            var hit = false;
            foreach (var (pattern, isBr, isDub) in Marks)
            {
                var m = pattern.Match(rest);
                if (!m.Success) continue;
                var before = rest[..m.Index].TrimEnd(' ', '-', '_');
                if (before.Length == 0) continue;
                rest = before;
                br |= isBr;
                dub |= isDub;
                found = hit = true;
                break;
            }
            if (!hit) break;
        }
        if (!found) return title;
        return rest + (br ? " (BR)" : "") + (dub ? " (DUB)" : "");
    }

    public static LibraryNamePlan Plan(string libraryFolder, IReadOnlyList<LibraryGame> games,
        ITitleLookup? titles, Func<string, bool> fileExists)
    {
        var skipped = new List<LibrarySkip>();
        var candidates = new List<(LibraryGame Game, string NewPath, string Reason)>();

        foreach (var game in games)
        {
            if (game.Code is not { } code || game.Problem is not null)
            {
                skipped.Add(new LibrarySkip(game.Path, Texts.LibraryNames_Plan));
                continue;
            }

            var currentName = Path.GetFileName(game.Path);
            var title = GameTitle.FromFileName(currentName);
            var fromDatabase = false;
            if (title is null && titles?.Find(code) is { } known)
            {
                title = GameFileName.SanitizeTitle(known);
                fromDatabase = true;
            }
            if (string.IsNullOrEmpty(title))
            {
                skipped.Add(new LibrarySkip(game.Path, Texts.LibraryNames_Plan2));
                continue;
            }
            var standard = StandardMarks(title);

            var newName = $"{code.Value}.{standard}.iso";
            if (string.Equals(newName, currentName, StringComparison.Ordinal)) continue;

            var newPath = Path.Combine(Path.GetDirectoryName(game.Path) ?? "", newName);
            if (newPath.Length > MaxPathLength)
            {
                skipped.Add(new LibrarySkip(game.Path, Texts.LibraryNames_Plan3));
                continue;
            }

            candidates.Add((game, newPath, ReasonFor(currentName, code, title, standard, fromDatabase)));
        }

        var collisions = candidates
            .GroupBy(c => c.NewPath, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .Select(c => c.Game.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var renames = new List<LibraryRename>();
        foreach (var (game, newPath, reason) in candidates)
        {
            if (collisions.Contains(game.Path))
            {
                skipped.Add(new LibrarySkip(game.Path, Texts.LibraryNames_Plan4));
                continue;
            }
            if (fileExists(newPath) && !string.Equals(newPath, game.Path, StringComparison.OrdinalIgnoreCase))
            {
                skipped.Add(new LibrarySkip(game.Path, Texts.LibraryNames_Plan5));
                continue;
            }
            var folder = Path.GetRelativePath(libraryFolder, Path.GetDirectoryName(game.Path) ?? "");
            renames.Add(new LibraryRename(game.Path, newPath, folder == "." ? "" : folder, reason));
        }

        return new LibraryNamePlan(
            renames.OrderBy(r => r.FromPath, StringComparer.OrdinalIgnoreCase).ToList(),
            skipped.OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static string ReasonFor(string currentName, GameCode code, string title, string standard, bool fromDatabase)
    {
        var parts = new List<string>();
        var leading = GameTitle.LeadingCodeOf(currentName);
        if (leading is null) parts.Add(Texts.LibraryNames_ReasonFor);
        else if (!string.Equals(Alnum(leading), Alnum(code.Value), StringComparison.OrdinalIgnoreCase))
            parts.Add(Texts.LibraryNames_ReasonFor2);
        if (fromDatabase) parts.Add(Texts.LibraryNames_ReasonFor3);
        if (!string.Equals(standard, title, StringComparison.Ordinal)) parts.Add(Texts.LibraryNames_ReasonFor4);
        if (parts.Count == 0) parts.Add(Texts.LibraryNames_ReasonFor5);
        return string.Join("; ", parts);
    }

    private static string Alnum(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
}
