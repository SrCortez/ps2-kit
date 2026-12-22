using System.Text.RegularExpressions;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Drive;

public enum GameStorage { IsoDvd, IsoCd, Ul, Ps1 }

public sealed record InstalledGame(
    GameCode? Code, string Title, GameStorage Storage, string Path, long SizeBytes, IReadOnlyList<string> ArtTypesPresent,
    bool HasConfig = false, bool HasCheats = false);

/// <param name="OrphanUlParts">Full paths of ul part files with no ul.cfg record (see <see cref="UlCfgFile.FindOrphanParts"/>); never deleted by the scan.</param>
public sealed record ScanResult(IReadOnlyList<InstalledGame> Games, int PartialsRemoved, IReadOnlyList<string> OrphanUlParts)
{
    /// <summary>There are ul parts but ul.cfg is missing or has no usable record: they are probably whole games (see <see cref="UlCfgFile.IsListLost"/>).</summary>
    public bool UlListLost { get; init; }

    /// <summary>A repair of the list stopped in the middle (see <see cref="UlRepairUndo.Latest"/>): nothing may be recovered or deleted before it is undone.</summary>
    public bool UlRepairInterrupted { get; init; }
}

/// <summary>Reads what is already on an OPL drive. Writes nothing except cleaning leftover <c>.part</c> files.</summary>
public static partial class DriveScanner
{
    [GeneratedRegex(@"^(?<code>[A-Z]{4}_\d{3}\.\d{2})(?:\.(?<rest>.+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameWithCode();

    [GeneratedRegex(@"^(?<code>[A-Z]{4}_\d{3}\.\d{2})_(?<type>[A-Z0-9]+)\.(jpg|png)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtName();

    /// <param name="files">The door of the target for the <c>.part</c> cleanup; plain deletes when null (a pendrive).</param>
    public static IReadOnlyList<InstalledGame> Scan(string root, Sharing.ITargetFiles? files = null) => ScanWithCleanup(root, files).Games;

    /// <param name="files">The door of the target for the <c>.part</c> cleanup; plain deletes when null (a pendrive).</param>
    public static ScanResult ScanWithCleanup(string root, Sharing.ITargetFiles? files = null)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return new ScanResult([], 0, []);

        int removed;
        try { removed = GameCopier.CleanupPartials(root, files); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { removed = 0; }
        var art = ReadArt(root);
        var games = new List<InstalledGame>();

        AddFiles(games, root, Path.Combine(root, "DVD"), GameStorage.IsoDvd, art);
        AddFiles(games, root, Path.Combine(root, "CD"), GameStorage.IsoCd, art);

        IReadOnlyList<UlEntry> ulEntries;
        try { ulEntries = UlCfgFile.Read(root); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ulEntries = []; }

        foreach (var e in ulEntries)
        {
            long size = 0;
            for (int i = 0; i < e.Parts; i++)
                size += SafeLength(Path.Combine(root, e.PartFileName(i)));
            games.Add(new InstalledGame(e.Code, e.Name, GameStorage.Ul, Path.Combine(root, UlCfgFile.FileName), size, ArtFor(art, e.Code),
                ConfigExists(root, e.Code), CheatsExist(root, e.Code)));
        }
        IReadOnlyList<string> orphans;
        var listLost = false;
        try
        {
            orphans = UlCfgFile.FindOrphanParts(root);
            listLost = UlCfgFile.IsListLost(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { orphans = []; }
        return new ScanResult(games, removed, orphans) { UlListLost = listLost, UlRepairInterrupted = UlRepairUndo.HasInterrupted(root) };
    }

    /// <summary>Codes present in two or more installed games (any storage), sorted.</summary>
    public static IReadOnlyList<GameCode> DuplicateCodes(IReadOnlyList<InstalledGame> games) =>
        games.Where(g => g.Code is not null)
             .GroupBy(g => g.Code!.Value.Value, StringComparer.OrdinalIgnoreCase)
             .Where(g => g.Count() >= 2)
             .Select(g => new GameCode(g.Key))
             .OrderBy(c => c.Value, StringComparer.Ordinal)
             .ToList();

    /// <summary>
    /// What <see cref="CodeInside"/> found in a file without code in the name, by path, size and date: the list of the stick is
    /// read again after each action, and opening every such ISO each time is slow on USB 2.0. Only for this run.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Path, long Bytes, long Ticks), GameCode?> KnownCodes = new();

    private const int MaxKnownCodes = 5000;

    /// <summary>The code written inside the disc image; null when it has none or cannot be read now (then it is asked again).</summary>
    private static GameCode? CodeInside(string file)
    {
        (string, long, long) key;
        try
        {
            var info = new FileInfo(file);
            key = (file.ToUpperInvariant(), info.Length, info.LastWriteTimeUtc.Ticks);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        if (KnownCodes.TryGetValue(key, out var known)) return known;

        GameCode? code = null;
        try { code = DiscInspector.Inspect(file).Code; }
        catch (Exception e) when (e is NotPs2GameException or InvalidIsoException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }   // not kept: the next reading tries again
        if (KnownCodes.Count >= MaxKnownCodes) KnownCodes.Clear();
        KnownCodes[key] = code;
        return code;
    }

    private static void AddFiles(List<InstalledGame> games, string root, string dir, GameStorage storage, Dictionary<string, SortedSet<string>> art)
    {
        if (!Directory.Exists(dir)) return;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(dir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }

        foreach (var file in files)
        {
            var ext = Path.GetExtension(file);
            if (!ext.Equals(".zso", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".iso", StringComparison.OrdinalIgnoreCase)) continue;

            var stem = Path.GetFileNameWithoutExtension(file);
            GameCode? code = null;
            string title = stem;
            var m = NameWithCode().Match(stem);
            if (m.Success && GameCode.TryParse(m.Groups["code"].Value, out var parsed))
            {
                code = parsed;
                title = m.Groups["rest"].Success ? m.Groups["rest"].Value : parsed.Value;
            }
            else
            {
                code = CodeInside(file);
            }

            long size = SafeLength(file);
            games.Add(new InstalledGame(code, title, storage, file, size, ArtFor(art, code),
                ConfigExists(root, code), CheatsExist(root, code)));
        }
    }

    private static bool ConfigExists(string root, GameCode? code) => FileNamed(root, "CFG", code, ".cfg");

    private static bool CheatsExist(string root, GameCode? code) => FileNamed(root, "CHT", code, ".cht");

    /// <summary>Only checks that the file name exists; the file is never opened.</summary>
    private static bool FileNamed(string root, string folder, GameCode? code, string ext)
    {
        if (code is not { } c) return false;
        try { return File.Exists(Path.Combine(root, folder, c.Value + ext)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>File size, or 0 when the file is missing or unreadable (vanished, locked, no access).</summary>
    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static Dictionary<string, SortedSet<string>> ReadArt(string root)
    {
        var map = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(root, "ART");
        if (!Directory.Exists(dir)) return map;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var m = ArtName().Match(Path.GetFileName(f));
                if (!m.Success || !GameCode.TryParse(m.Groups["code"].Value, out var c)) continue;
                if (!map.TryGetValue(c.Value, out var set)) map[c.Value] = set = new SortedSet<string>(StringComparer.Ordinal);
                set.Add(m.Groups["type"].Value.ToUpperInvariant());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return map;
    }

    private static IReadOnlyList<string> ArtFor(Dictionary<string, SortedSet<string>> art, GameCode? code) =>
        code is { } c && art.TryGetValue(c.Value, out var set) ? set.ToList() : [];
}
