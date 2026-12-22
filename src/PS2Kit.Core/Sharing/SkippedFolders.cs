namespace PS2Kit.Core.Sharing;

/// <summary>
/// The folders of the games folder (acervo) that its listings, renames and conversions leave alone: the network library,
/// when an old settings file left it inside (or around) the games folder. Compared by text and by real place; the folders
/// come back in the spelling of the games folder, so a file listed there can be compared by text.
/// </summary>
public static class SkippedFolders
{
    /// <param name="gamesFolder">The games folder as the settings keep it.</param>
    /// <param name="library">The network library kept in the settings (switch on or off), or null.</param>
    /// <param name="realPath">The real place of a folder (null when it cannot be read).</param>
    public static IReadOnlyList<string> In(string gamesFolder, string? library, Func<string, string?> realPath)
    {
        if (string.IsNullOrWhiteSpace(library) || string.IsNullOrWhiteSpace(gamesFolder)) return [];
        string games;
        try { games = NetworkLibrary.Norm(gamesFolder); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return []; }
        var result = new List<string>();
        foreach (var g in Forms(games, realPath))
            foreach (var l in Forms(library, realPath))
            {
                if (NetworkLibrary.Within(g, l)) return [games];   // all of it
                if (NetworkLibrary.Within(l, g)) result.Add(games.TrimEnd('\\') + l[g.TrimEnd('\\').Length..]);
            }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>True when <paramref name="path"/> is one of <paramref name="skipped"/> or inside one (by text).</summary>
    public static bool Covers(IReadOnlyList<string> skipped, string path) =>
        skipped.Any(s => string.Equals(path.TrimEnd('\\'), s, StringComparison.OrdinalIgnoreCase)
                         || path.StartsWith(s.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Forms(string path, Func<string, string?> realPath)
    {
        string written;
        try { written = NetworkLibrary.Norm(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { yield break; }
        yield return written;
        string? real = null;
        try { real = realPath(written); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        if (real is not null)
        {
            string? n = null;
            try { n = NetworkLibrary.Norm(real); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
            if (n is not null) yield return n;
        }
    }
}
