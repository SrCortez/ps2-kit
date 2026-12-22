using PS2Kit.Core.Games;

namespace PS2Kit.Core.Art;

/// <param name="Lookup">The art found: of the game's own code, of <paramref name="BorrowedFrom"/>, or made for the mod
/// (<see cref="MadeFor"/>), mixed with that of <paramref name="BorrowedFrom"/> type by type.</param>
/// <param name="BorrowedFrom">The other code of the same game whose art this is (all of it, or with <see cref="MadeFor"/> the types
/// the art made for the mod does not have); null when none of it is.</param>
/// <param name="BorrowedTitle">The title list's name for <paramref name="BorrowedFrom"/>.</param>
public sealed record ArtFound(ArtCatalog.Lookup Lookup, GameCode? BorrowedFrom = null, string? BorrowedTitle = null)
{
    /// <summary>
    /// The line of our list whose art (made for the mod, or the cover of a game of another console) is in <see cref="Lookup"/>; null
    /// when there is none of it.
    /// </summary>
    public ModArtEntry? MadeFor { get; init; }

    /// <summary>The cover of a game of another console that is the COV of <see cref="Lookup"/>; null when there is none.</summary>
    public OtherConsoleCover? OtherConsole { get; init; }

    /// <summary>
    /// Where the art came from, for the user ("capas de Battle Stadium D.O.N. (SLPS_256.75)", "capas feitas para Mod, por Fulano",
    /// "capa do jogo de Nintendo - Nintendo 64 (Super Mario 64 (USA)), da base libretro-thumbnails"); null when it is the game's own.
    /// </summary>
    public string? Origin => MadeFor is { } made
        ? ArtByTitle.DescribeListed(made.Art is { } art ? (made.Name, art.Author) : null, OtherConsole, BorrowedFrom, BorrowedTitle)
        : BorrowedFrom is { } code ? ArtByTitle.Describe(code, BorrowedTitle) : null;

    /// <summary>
    /// <see cref="Origin"/> for what was really written: without the cover of the other console when no COV went in (the base did not
    /// have the file, or the download failed), so the text never names a cover that is not on the drive.
    /// </summary>
    public string? OriginOf(IReadOnlyCollection<ArtType> installed) =>
        OtherConsole is not null && !installed.Contains(ArtType.COV) ? (this with { OtherConsole = null }).Origin : Origin;
}

/// <summary>
/// Translations and hacks often change the disc code (the Brazilian "Battle Stadium D.O.N" boots as <c>MALL_026.04</c>), and
/// the art source only knows the original code. When the source has no art at all for the game's code, the art of the
/// same game under another code, or the art made for the mod in our repository, is used. It is looked for in this order, stopping at
/// the first that gives art: our list of mods by code and name, with art made for the mod or the cover of a game of another console
/// (type by type: art made for the mod, the cover of the other console, and the types still missing from the original
/// game, when the line has one); the same, with only the original game; the title list by name; our list of mods by code alone (see
/// <see cref="ModArtList"/>), which is what finds a mod with a name of its own, for art made for it too. In the title list:
/// <list type="bullet">
/// <item>never when the own code has any art, or when the check of the own code failed (no internet): that is not "no art";</item>
/// <item>only a code whose title is the same after <see cref="TitleKey.Normalize"/> (no "close enough": a wrong cover is worse
/// than none);</item>
/// <item>with several such codes (one per region), the first that has art, in the order USA (SLUS, SCUS), Europe (SLES, SCES),
/// Japan (SLPS, SLPM, SCPS, SCAJ), then any other, and by code within a region; at most <see cref="MaxCandidates"/> are asked.</item>
/// </list>
/// The art is written with the game's own code (<c>ART\MALL_026.04_COV.png</c>): OPL looks it up by the code it boots.
/// </summary>
public static class ArtByTitle
{
    /// <summary>Most other codes asked for art: each one is a round of requests to the art source.</summary>
    public const int MaxCandidates = 4;

    private static string OriginText => Texts.ArtByTitle_OriginText;
    private static string MadeForText => Texts.ArtByTitle_MadeForText;
    private static string MadeForAndOriginalText => Texts.ArtByTitle_MadeForAndOriginalText;
    private static string OtherConsoleText => Texts.ArtByTitle_OtherConsoleText;
    private static string MissingFromText => Texts.ArtByTitle_MissingFromText;
    private static string AndText => Texts.ArtByTitle_AndText;

    private static readonly string[][] RegionOrder =
    [
        ["SLUS", "SCUS"],
        ["SLES", "SCES"],
        ["SLPS", "SLPM", "SCPS", "SCAJ"],
    ];

    public static string Describe(GameCode code, string? title) =>
        TextFormat.With(OriginText, string.IsNullOrWhiteSpace(title) ? code.Value : title.Trim(), code.Value);

    /// <summary>"capas feitas para Mod, por Fulano", with "e as que faltavam de Original (código)" when the original gave some.</summary>
    public static string DescribeMadeFor(string name, string author, GameCode? original, string? originalTitle) =>
        original is { } code
            ? TextFormat.With(MadeForAndOriginalText, name, author, string.IsNullOrWhiteSpace(originalTitle) ? code.Value : originalTitle.Trim(), code.Value)
            : TextFormat.With(MadeForText, name, author);

    /// <summary>
    /// Where the art of a line of our list came from, part by part: the art made for the mod (name, author), the cover of a game of
    /// another console, and what was missing taken from the original game. Null when none of them is there.
    /// </summary>
    public static string? DescribeListed((string Name, string Author)? madeFor, OtherConsoleCover? otherConsole, GameCode? original,
        string? originalTitle)
    {
        if (madeFor is { } made && otherConsole is null) return DescribeMadeFor(made.Name, made.Author, original, originalTitle);
        var parts = new List<string>();
        if (madeFor is { } own) parts.Add(TextFormat.With(MadeForText, own.Name, own.Author));
        if (otherConsole is { } cover) parts.Add(TextFormat.With(OtherConsoleText, cover.Console, cover.File));
        if (original is { } code)
        {
            var title = string.IsNullOrWhiteSpace(originalTitle) ? code.Value : originalTitle.Trim();
            parts.Add(parts.Count == 0 ? Describe(code, originalTitle) : TextFormat.With(MissingFromText, title, code.Value));
        }
        return parts.Count == 0 ? null : string.Join(AndText, parts);
    }

    /// <summary>The other codes with the same title, in the order they are tried; empty without a usable title.</summary>
    public static IReadOnlyList<GameCode> Candidates(GameCode code, string? title, ITitleSearch titles)
    {
        if (TitleKey.Normalize(title).Length == 0) return [];
        return titles.CodesWithTitle(title!)
            .Where(c => !string.Equals(c.Value, code.Value, StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .OrderBy(RegionRank).ThenBy(c => c.Value, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The art of <paramref name="code"/>, or of the same game under another code when the source has none for it (see the
    /// class). Without <paramref name="titles"/> or a title it is just <see cref="ArtCatalog.LookupAsync"/>. Only the user's
    /// cancellation throws.
    /// </summary>
    public static async Task<ArtFound> LookupAsync(ArtCatalog catalog, GameCode code, string? title, ITitleSearch? titles,
        CancellationToken ct)
    {
        var own = await catalog.LookupAsync(code, ct).ConfigureAwait(false);
        if (own.Options.Count > 0 || own.Unreachable.Count > 0 || titles is null) return new ArtFound(own);

        var mods = await titles.ModsAsync(ct).ConfigureAwait(false);
        if (mods.FindByName(code, title) is { HasListedArt: true } named) return await MadeForAsync(catalog, code, named, titles, ct).ConfigureAwait(false);
        foreach (var (other, name) in Sources(code, title, titles, mods))
        {
            var lookup = await catalog.LookupAsync(other, ct).ConfigureAwait(false);
            if (lookup.Options.Count > 0) return new ArtFound(lookup, other, titles.Find(other) ?? name);
        }
        if (mods.FindByCode(code) is { HasListedArt: true } listed) return await MadeForAsync(catalog, code, listed, titles, ct).ConfigureAwait(false);
        return new ArtFound(own);
    }

    /// <summary>
    /// The art of a line of our list, as options of <paramref name="code"/>, type by type: the art made for the mod, then the cover of
    /// a game of another console (COV only), then, with an original game in the line, what it has of the types still missing (and what
    /// could not be checked of those counts as unreachable).
    /// </summary>
    private static async Task<ArtFound> MadeForAsync(ArtCatalog catalog, GameCode code, ModArtEntry entry, ITitleSearch titles,
        CancellationToken ct)
    {
        var options = new Dictionary<ArtType, IReadOnlyList<ArtOption>>();
        if (entry.Art is { } art)
            foreach (var (type, list) in catalog.OwnArt(code, art).Options) options[type] = list;
        OtherConsoleCover? used = null;
        if (entry.OtherConsole is { } cover && !options.ContainsKey(ArtType.COV)
            && catalog.OtherConsoleArt(cover).Options.TryGetValue(ArtType.COV, out var front))
        {
            options[ArtType.COV] = front;
            used = cover;
        }
        var listed = options.Keys.ToHashSet();
        if (entry.Original is not { } original)
            return new ArtFound(new ArtCatalog.Lookup(options, new HashSet<ArtType>())) { MadeFor = entry, OtherConsole = used };

        var other = await catalog.LookupAsync(original, ct).ConfigureAwait(false);
        foreach (var (type, list) in other.Options) options.TryAdd(type, list);
        var unreachable = other.Unreachable.Where(t => !listed.Contains(t)).ToHashSet();
        var mixed = new ArtCatalog.Lookup(options, unreachable);
        return options.Count > listed.Count
            ? new ArtFound(mixed, original, titles.Find(original) ?? entry.OriginalName) { MadeFor = entry, OtherConsole = used }
            : new ArtFound(mixed) { MadeFor = entry, OtherConsole = used };
    }

    /// <summary>
    /// The other codes to ask for art, in order. The name says more than the code, because unrelated mods reuse the same code: the
    /// list entry found by code alone is the last resort. A line with art made for the mod or the cover of another console is not here (see <see cref="LookupAsync"/>).
    /// </summary>
    internal static IReadOnlyList<(GameCode Code, string? Name)> Sources(GameCode code, string? title, ITitleSearch titles, ModArtList mods)
    {
        var sources = new List<(GameCode Code, string? Name)>();
        if (mods.FindByName(code, title) is { HasListedArt: false, Original: { } named } byName) sources.Add((named, byName.OriginalName));
        sources.AddRange(Candidates(code, title, titles).Take(MaxCandidates).Select(c => (c, (string?)null)));
        if (mods.FindByCode(code) is { HasListedArt: false, Original: { } listed } entry) sources.Add((listed, entry.OriginalName));
        return sources.DistinctBy(s => s.Code).ToList();
    }

    private static int RegionRank(GameCode code)
    {
        var prefix = code.Value.Length >= 4 ? code.Value[..4].ToUpperInvariant() : "";
        for (var i = 0; i < RegionOrder.Length; i++)
            if (RegionOrder[i].Contains(prefix)) return i;
        return RegionOrder.Length;
    }
}
