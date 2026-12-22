using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary>Sizes the rules of a game in parts use; tests pass small ones.</summary>
/// <param name="PartBytes">Size of every part but the last (1 GiB on a real drive).</param>
/// <param name="CdMaxBytes">Largest game counted as a CD.</param>
public sealed record UlLimits(long PartBytes = UlSplitter.DefaultPartSize, long CdMaxBytes = DiscInspector.CdMaxBytes);

/// <summary>One part file: its number (from the name, zero-based), full path and size when it was listed.</summary>
public sealed record UlPart(int Index, string Path, long Length);

/// <summary>The part files with the same name sum and code: one game, whole or not. <see cref="Parts"/> is sorted by number.</summary>
public sealed record UlPartSet(uint NameCrc, GameCode Code, IReadOnlyList<UlPart> Parts)
{
    public long TotalBytes { get; } = Parts.Sum(p => p.Length);
}

/// <summary>Lists the part files at the root of a drive and groups them into games. Reads only.</summary>
public static class UlPartScanner
{
    /// <summary>
    /// Root only; only names <see cref="UlCfgFile.TryParsePartName"/> accepts (so <c>ul.cfg</c>, <c>.tmp</c> and <c>.part</c>
    /// are left out). Grouped by sum + code: two games with the same code and different names are two sets. Sorted by
    /// code, then sum. Throws IOException/UnauthorizedAccessException when the root cannot be listed.
    /// </summary>
    public static IReadOnlyList<UlPartSet> Scan(string root)
    {
        var groups = new Dictionary<(uint, string), List<UlPart>>();
        foreach (var file in Directory.EnumerateFiles(root, "ul.*"))
        {
            var name = System.IO.Path.GetFileName(file);
            if (!UlCfgFile.TryParsePartName(name, out var crc, out var code, out var index)) continue;
            long length;
            try { length = new FileInfo(file).Length; }
            catch (FileNotFoundException) { continue; }   // gone between the listing and now
            var key = (crc, code.Value);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
            list.Add(new UlPart(index, file, length));
        }
        return groups
            .Select(g => new UlPartSet(g.Key.Item1, new GameCode(g.Key.Item2),
                g.Value.OrderBy(p => p.Index).ThenBy(p => p.Path, StringComparer.Ordinal).ToList()))
            .OrderBy(s => s.Code.Value, StringComparer.Ordinal).ThenBy(s => s.NameCrc)
            .ToList();
    }
}
