using System.Globalization;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ps1;

/// <summary>How a folder of the pack was found for the game: by its code (in a name, or in our table), by its title, or not at all.</summary>
public enum Ps1FixHow { Code, Title, None }

/// <summary>A folder of the pack for one game, with the warnings that go with it.</summary>
/// <param name="OtherRegion">The folder says a region and the game is of another one.</param>
public sealed record Ps1FixMatch(Ps1FixFolder Folder, Ps1FixHow How, bool OtherRegion, IReadOnlyList<string> Warnings);

/// <summary>The folders of the pack for one game.</summary>
/// <param name="Suggested">Found by code or title, of the same region (or of none); refused ones too, to say why.</param>
/// <param name="All">Every folder of the pack, the suggested ones first.</param>
/// <param name="Chosen">The one that comes marked: only when exactly one usable folder was found by the code.</param>
public sealed record Ps1FixMatches(IReadOnlyList<Ps1FixMatch> Suggested, IReadOnlyList<Ps1FixMatch> All, Ps1FixMatch? Chosen);

/// <summary>
/// Finds the folders of a fix pack for a PS1 game (stage 16): (a) the code of disc 1 written in the name of the folder or
/// of one of its files; (b) our table; (c) the title of the game compared with the folder's, only for a folder whose names
/// carry no code (our table may not have every release of a game). A folder that names a disc version never comes marked. A folder of another region is not suggested; it shows in "all", with a
/// warning. The person always confirms.
/// </summary>
public static class Ps1FixMatcher
{
    private static string OtherRegionText => Texts.Ps1FixMatcher_OtherRegionText;
    private static string UnknownRegionText => Texts.Ps1FixMatcher_UnknownRegionText;
    private static string SameCodeTwiceText => Texts.Ps1FixMatcher_SameCodeTwiceText;
    private static string VersionText => Texts.Ps1FixMatcher_VersionText;
    private static string ByTitleText => Texts.Ps1FixMatcher_ByTitleText;
    private static string NotFoundText => Texts.Ps1FixMatcher_NotFoundText;

    public static Ps1FixMatches Match(Ps1FixPack pack, GameCode? code, string title, Ps1FixTable table)
    {
        var gameRegion = Ps1FixNames.RegionOf(code);
        var gameTitle = Ps1FixNames.CoreKey(title);
        var raw = new List<(Ps1FixFolder Folder, Ps1FixHow How, bool Other)>();
        foreach (var folder in pack.Folders)
        {
            var tableCodes = table.CodesFor(folder.Path);
            var how = code is { } c && (folder.Codes.Contains(c) || tableCodes?.Contains(c) == true) ? Ps1FixHow.Code
                : folder.Codes.Count == 0 && gameTitle.Length > 0 && gameTitle == folder.TitleKey ? Ps1FixHow.Title
                : Ps1FixHow.None;
            // Also for a folder found by the code: the code may be written on a folder above, with one folder per region under it.
            var other = folder.Region != Ps1Region.Unknown && gameRegion != Ps1Region.Unknown && (folder.Region & gameRegion) == 0;
            raw.Add((folder, how, other));
        }
        var byCode = raw.Count(r => r.How == Ps1FixHow.Code && !r.Other);

        var all = new List<Ps1FixMatch>();
        foreach (var (folder, how, other) in raw)
        {
            var warnings = new List<string>();
            if (other)
                warnings.Add(string.Format(CultureInfo.InvariantCulture, OtherRegionText, RegionText(folder.Region), RegionText(gameRegion)));
            else if (how != Ps1FixHow.Code && gameRegion == Ps1Region.Unknown && folder.Region is not (Ps1Region.Unknown or Ps1Region.All))
                warnings.Add(UnknownRegionText);
            if (how == Ps1FixHow.Code && !other && byCode > 1) warnings.Add(SameCodeTwiceText);
            if (how == Ps1FixHow.Title) warnings.Add(ByTitleText);
            if (how != Ps1FixHow.None && byCode <= 1 && Ps1FixNames.Versions(folder.Name) is { Length: > 0 } versions)
                warnings.Add(string.Format(CultureInfo.InvariantCulture, VersionText, versions));
            if (how == Ps1FixHow.None) warnings.Add(NotFoundText);
            all.Add(new Ps1FixMatch(folder, how, other, warnings));
        }
        var suggested = all.Where(m => m.How != Ps1FixHow.None && !m.OtherRegion)
            .OrderBy(m => m.How).ThenBy(m => m.Folder.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var ordered = suggested.Concat(all.Where(m => !suggested.Contains(m))).ToList();
        var usableByCode = suggested.Where(m => m.How == Ps1FixHow.Code).ToList();
        var chosen = byCode == 1 && usableByCode.Count == 1 && usableByCode[0].Folder.Refused is null
                     && Ps1FixNames.Versions(usableByCode[0].Folder.Name).Length == 0 ? usableByCode[0] : null;
        return new Ps1FixMatches(suggested, ordered, chosen);
    }

    /// <summary>"EUA", "Europa", "Japão" (or several, joined), in the language of the screen.</summary>
    public static string RegionText(Ps1Region region)
    {
        var parts = new List<string>();
        if (region.HasFlag(Ps1Region.Usa)) parts.Add(Texts.Ps1FixMatcher_Usa);
        if (region.HasFlag(Ps1Region.Europe)) parts.Add(Texts.Ps1FixMatcher_Europe);
        if (region.HasFlag(Ps1Region.Japan)) parts.Add(Texts.Ps1FixMatcher_Japan);
        return string.Join(", ", parts);
    }
}
