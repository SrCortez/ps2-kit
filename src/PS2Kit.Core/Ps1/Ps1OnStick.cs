using System.Globalization;
using System.Text.RegularExpressions;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ps1;

/// <summary>Reads the PS1 games already on the stick (<c>POPS\*.VCD</c>). Writes nothing.</summary>
public static partial class Ps1OnStick
{
    [GeneratedRegex(@"^D(?<n>\d+)_(?<stem>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiscPrefix();

    [GeneratedRegex(@"^(?<key>.+)_(?<type>[A-Z0-9]+)\.(jpg|png)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtName();

    private sealed record Disc(string Path, string Stem, bool IsMulti, int Number)
    {
        /// <summary>Discs with the same group key are one game. One-disc files never join a "D&lt;n&gt;_" group.</summary>
        public string GroupKey => (IsMulti ? "M:" : "S:") + Stem.ToUpperInvariant();
    }

    public static IReadOnlyList<InstalledGame> Scan(string root)
    {
        var discs = ReadDiscs(root);
        if (discs.Count == 0) return [];
        var art = ReadArt(root);
        var games = new List<InstalledGame>();

        foreach (var group in discs.GroupBy(d => d.GroupKey).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var ordered = group.OrderBy(d => d.Number).ThenBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var first = ordered[0];
            long size = 0;
            foreach (var d in ordered) size += SafeLength(d.Path);

            GameCode? code = null;
            try { code = Ps1Code.FromVcd(first.Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

            var key = ArtKeyOf(first.Path);
            var types = art.TryGetValue(key, out var set) ? set.ToList() : [];
            // Config: a CHEATS.TXT in the folder of a disc (the modes of "Configurar…"); POPS\CHEATS.TXT does not count.
            var hasConfig = Ps1CheatsStore.HasFile(root, ordered.Select(d => d.Path));
            games.Add(new InstalledGame(code, first.Stem, GameStorage.Ps1, first.Path, size, types, HasConfig: hasConfig));
        }
        return games;
    }

    /// <summary>The name of the launcher ELF and the prefix of its art files, as <see cref="Ps1Names.ElfName"/> writes it.</summary>
    public static string ArtKey(InstalledGame game) => ArtKeyOf(game.Path);

    /// <summary>The VCDs of the game that are on the stick now, sorted by disc number.</summary>
    public static IReadOnlyList<string> DiscPaths(string root, InstalledGame game)
    {
        var mine = Parse(game.Path);
        return ReadDiscs(root)
            .Where(d => d.GroupKey == mine.GroupKey)
            .OrderBy(d => d.Number).ThenBy(d => d.Path, StringComparer.OrdinalIgnoreCase)
            .Select(d => d.Path)
            .ToList();
    }

    /// <summary>The <c>APPS\&lt;folder&gt;</c> holding the launcher of the game, or null when there is none.</summary>
    public static string? AppsFolder(string root, InstalledGame game)
    {
        var apps = Path.Combine(root, "APPS");
        var name = ArtKey(game);
        try
        {
            if (!Directory.Exists(apps)) return null;
            foreach (var dir in Directory.EnumerateDirectories(apps).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                if (File.Exists(Path.Combine(dir, name))) return dir;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static string ArtKeyOf(string vcdPath) => "XX." + Path.GetFileNameWithoutExtension(vcdPath) + ".ELF";

    private static Disc Parse(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var m = DiscPrefix().Match(name);
        return m.Success && int.TryParse(m.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? new Disc(path, m.Groups["stem"].Value, true, n)
            : new Disc(path, name, false, 1);
    }

    private static List<Disc> ReadDiscs(string root)
    {
        var result = new List<Disc>();
        if (string.IsNullOrWhiteSpace(root)) return result;
        var dir = Path.Combine(root, "POPS");
        try
        {
            if (!Directory.Exists(dir)) return result;
            foreach (var f in Directory.EnumerateFiles(dir))
                if (Path.GetExtension(f).Equals(".vcd", StringComparison.OrdinalIgnoreCase))
                    result.Add(Parse(f));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        return result;
    }

    private static Dictionary<string, SortedSet<string>> ReadArt(string root)
    {
        var map = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(root, "ART");
        try
        {
            if (!Directory.Exists(dir)) return map;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var m = ArtName().Match(Path.GetFileName(f));
                if (!m.Success) continue;
                var key = m.Groups["key"].Value;
                if (!map.TryGetValue(key, out var set)) map[key] = set = new SortedSet<string>(StringComparer.Ordinal);
                set.Add(m.Groups["type"].Value.ToUpperInvariant());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return map;
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
}
