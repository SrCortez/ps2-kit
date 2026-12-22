using System.Text;

namespace PS2Kit.Core.Art;

/// <summary>
/// How a game finds its cover among the names of the base of other consoles (No-Intro names, which cannot be guessed:
/// <c>Donkey Kong Country 2 - Diddy's Kong Quest (Europe) (En,Fr) (Rev 1)</c>). Only an equal title key counts, never "close enough":
/// a wrong cover is worse than none.
/// </summary>
public static class OtherConsoleNames
{
    /// <summary>The characters the base writes as "_" in its names.</summary>
    private const string Replaced = "&*/:`<>?\\|\"";

    /// <summary>Tags of a version that is not the game as sold: such a name comes after the others.</summary>
    private static readonly string[] NotTheGame = ["Beta", "Proto", "Sample", "Demo", "Pirate", "Unl"];

    /// <summary>The regions tried after the one of the ROM, in this order; any other comes after.</summary>
    private static readonly string[] RegionOrder = ["USA", "World", "Europe", "Japan"];

    /// <summary>A name as the base writes it: each of <c>&amp; * / : ` &lt; &gt; ? \ | "</c> becomes "_".</summary>
    public static string AsBaseName(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (var c in name) text.Append(Replaced.Contains(c) ? '_' : c);
        return text.ToString();
    }

    /// <summary>
    /// The title key: the text before the first " (" or " [", with a ", The" at its end (or at the end of the part before the first
    /// " - ") moved to the front; small letters; only letters and digits. Empty without a usable title.
    /// </summary>
    public static string Key(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var text = title.Trim();
        var cut = new[] { text.IndexOf(" (", StringComparison.Ordinal), text.IndexOf(" [", StringComparison.Ordinal) }.Where(i => i >= 0)
            .DefaultIfEmpty(text.Length).Min();
        text = text[..cut].Trim();
        const string the = ", The";
        if (text.EndsWith(the, StringComparison.OrdinalIgnoreCase)) text = "The " + text[..^the.Length];
        else if (text.IndexOf(" - ", StringComparison.Ordinal) is var dash and > 0
                 && text[..dash].EndsWith(the, StringComparison.OrdinalIgnoreCase))
            text = "The " + text[..(dash - the.Length)] + text[dash..];
        var key = new StringBuilder(text.Length);
        foreach (var c in text)
            if (char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
        return key.ToString();
    }

    /// <summary>The text of the first "(...)" of a name (the region in No-Intro); null when there is none.</summary>
    public static string? Region(string? name)
    {
        if (name is null) return null;
        var open = name.IndexOf('(');
        var close = open < 0 ? -1 : name.IndexOf(')', open + 1);
        return close > open + 1 ? name[(open + 1)..close].Trim() : null;
    }

    /// <summary>
    /// The best of the names with the title key <paramref name="key"/>: without Beta, Proto, Sample, Demo, Pirate or Unl before the ones
    /// with; then the region of the ROM, USA, World, Europe, Japan, then the rest; then the shortest; then by ordinal order. Null when
    /// none has the key.
    /// </summary>
    public static string? Best(IEnumerable<string> names, string key, string? romRegion) =>
        key.Length == 0 ? null : names.Where(n => Key(n) == key)
            .OrderBy(n => IsNotTheGame(n) ? 1 : 0)
            .ThenBy(n => RegionRank(n, romRegion))
            .ThenBy(n => n.Length)
            .ThenBy(n => n, StringComparer.Ordinal)
            .FirstOrDefault();

    private static bool IsNotTheGame(string name)
    {
        foreach (var group in Groups(name))
            if (NotTheGame.Any(tag => group.Equals(tag, StringComparison.OrdinalIgnoreCase)
                                      || group.StartsWith(tag + " ", StringComparison.OrdinalIgnoreCase)))
                return true;
        return false;
    }

    private static int RegionRank(string name, string? romRegion)
    {
        if (Region(name) is not { } region) return RegionOrder.Length + 1;
        if (romRegion is { Length: > 0 } && region.Equals(romRegion, StringComparison.OrdinalIgnoreCase)) return 0;
        var best = RegionOrder.Length + 1;
        foreach (var part in region.Split(',', StringSplitOptions.TrimEntries))
            if (Array.FindIndex(RegionOrder, r => r.Equals(part, StringComparison.OrdinalIgnoreCase)) is var i and >= 0) best = Math.Min(best, i + 1);
        return best;
    }

    /// <summary>The texts between "(" and ")" of a name.</summary>
    private static IEnumerable<string> Groups(string name)
    {
        var at = 0;
        while (name.IndexOf('(', at) is var open and >= 0 && name.IndexOf(')', open + 1) is var close and >= 0)
        {
            yield return name[(open + 1)..close].Trim();
            at = close + 1;
        }
    }
}

/// <summary>The cover found for a game: what became of it, where it is in the cache and the name of the file in the base.</summary>
public sealed record CoverFind(CoverFetch Outcome, string? CachePath = null, string? File = null);

/// <summary>
/// Finds the covers of the games of one console during one operation (one writing, one click of "Baixar capas que faltam"). For each
/// game, in this order, stopping at the first that gives a cover: the name of the ROM as the base writes it, asked straight away; then,
/// by an equal title key, in the list of names of the console, the name of the ROM, the name the person gave the game and the title
/// inside the ROM. The list is asked only when the first step did not find it, and once in the operation.
/// </summary>
public sealed class OtherConsoleCoverFinder(OtherConsoleCovers covers, string console)
{
    private Task<IReadOnlyList<string>?>? _names;

    /// <summary>
    /// The cover of one game. <see cref="CoverFetch.Failed"/> when it was not found and something could not be checked (then trying again
    /// later may find it). Only the person's cancellation throws.
    /// </summary>
    /// <param name="romFileName">The file name of the ROM (the one inside the <c>.zip</c>), with or without extension.</param>
    /// <param name="title">The name the person gave the game.</param>
    /// <param name="headerTitle">The title written inside the ROM.</param>
    public async Task<CoverFind> FindAsync(string? romFileName, string? title, string? headerTitle, CancellationToken ct)
    {
        var failed = false;
        var tried = new HashSet<string>(StringComparer.Ordinal);
        var romName = string.IsNullOrWhiteSpace(romFileName) ? null : Path.GetFileNameWithoutExtension(romFileName.Trim());

        async Task<CoverFind?> TryAsync(string file)
        {
            if (!tried.Add(file)) return null;
            var (outcome, path) = await covers.FetchAsync(console, file, ct).ConfigureAwait(false);
            if (outcome == CoverFetch.Ok) return new CoverFind(CoverFetch.Ok, path, file);
            if (outcome == CoverFetch.Failed) failed = true;
            return null;
        }

        if (romName is { Length: > 0 } && OtherConsoleNames.AsBaseName(romName) is var direct && OtherConsoleCovers.IsFileName(direct)
            && await TryAsync(direct).ConfigureAwait(false) is { } first)
            return first;

        var keys = new[] { romName, title, headerTitle }.Select(OtherConsoleNames.Key).Where(k => k.Length > 0).Distinct().ToList();
        if (keys.Count > 0)
        {
            var names = await (_names ??= covers.NamesAsync(console, ct)).ConfigureAwait(false);
            if (names is null) failed = true;
            else
            {
                var region = OtherConsoleNames.Region(romName);
                foreach (var key in keys)
                    if (OtherConsoleNames.Best(names, key, region) is { } best && await TryAsync(best).ConfigureAwait(false) is { } found)
                        return found;
            }
        }
        return new CoverFind(failed ? CoverFetch.Failed : CoverFetch.NotFound);
    }
}
