using System.Text;
using System.Text.RegularExpressions;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Themes;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Client;

public sealed record NameFix(string Key, InstalledGame Game, string CurrentName, string ProposedTitle, string ProposedName, string Reason);
public sealed record ArtGap(string Key, InstalledGame Game, bool NoFront, IReadOnlyList<ArtType> Missing);
public sealed record DuplicateGroup(GameCode Code, IReadOnlyList<InstalledGame> Copies, bool CanChoose);
public sealed record StrayEntry(string RelativePath, long SizeBytes, bool IsFolder, string Why, int FileCount = 1)
{
    /// <summary>A ul part without a ul.cfg record: it may belong to a whole game, so "Manter alguns" keeps it unless unmarked.</summary>
    public bool MaybeGame { get; init; }

    /// <summary>Comes marked to stay in "Manter alguns": a ul part out of the list, or the folder of the kit (PS2KIT).</summary>
    public bool KeepByDefault { get; init; }
}
public sealed record OplFolder(string Name, long SizeBytes, int FileCount);

public sealed record ExamResult(
    IReadOnlyList<NameFix> Names,
    IReadOnlyList<ArtGap> Art,
    IReadOnlyList<DuplicateGroup> Duplicates,
    IReadOnlyList<StrayEntry> Strays,
    IReadOnlyList<OplFolder> OplFolders,
    IReadOnlyList<InstalledGame> NoCode)
{
    /// <summary>
    /// Loose <c>.elf</c> and <c>.cfg</c> files at the root (never <c>ul.cfg</c>). They are not strays and cannot be
    /// marked; "Manter alguns" erases them with the formatting, so the review lists them in SAI.
    /// </summary>
    public IReadOnlyList<StrayEntry> RootFiles { get; init; } = [];

    /// <summary>Lines of "Encontrei N coisas para arrumar": names, art, repeated games and stray files, one each when present.</summary>
    public int Count =>
        (Names.Count > 0 ? 1 : 0) + (Art.Count > 0 ? 1 : 0) + (Duplicates.Count > 0 ? 1 : 0) + (Strays.Count > 0 ? 1 : 0);
}

/// <summary>The light exam of step 2. Only reads; proposes, never changes anything.</summary>
public static partial class StickExam
{
    // BOOT (the OPL the console starts from the stick), OPL (its settings) and POPSTARTER (the PS1 exFAT drivers) are the
    // owner.s too: they are listed, and kept, like the others.
    private static readonly string[] OtherOplFolders = ["VMC", "CFG", "CHT", "POPS", "APPS", "THM", "LNG", "BOOT", "OPL", "POPSTARTER", ArtRepair.FolderName, StickThemes.KeptFolder];

    /// <summary>The list of apps of the OPL, at the root: it belongs to the <c>APPS</c> folder and is kept with it.</summary>
    public const string AppsListFile = "conf_apps.cfg";
    private static readonly string[] HiddenSystemNames = ["System Volume Information", "$RECYCLE.BIN"];

    [GeneratedRegex(@"^[A-Z]{4}_\d{3}\.\d{2}(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StartsWithCode();

    // Root files named like a ul part are known ones: the orphans are reported separately.
    [GeneratedRegex(@"^ul\.[0-9A-F]{8}\.[A-Z]{4}_\d{3}\.\d{2}\.[0-9A-F]{2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UlPartPattern();

    /// <summary>One key per game: <c>ul:CODE</c> for ul games (one record per code), the full path otherwise.</summary>
    public static string KeyOf(InstalledGame g) =>
        g.Storage == GameStorage.Ul ? "ul:" + (g.Code?.Value ?? "") : g.Path;

    /// <summary>Name the game should have: <c>CODE.Title.ext</c> or <c>Title.ext</c> by <paramref name="naming"/> (same extension as today, so .zso stays .zso) or the ul.cfg name.</summary>
    public static string FinalName(InstalledGame g, string title, IsoNaming naming)
    {
        var code = g.Code ?? throw new InvalidOperationException(Texts.StickExam_FinalName);
        if (g.Storage == GameStorage.Ul) return GameFileName.ForUl(title, code);
        var iso = GameFileName.ForIso(code, title, naming);
        return iso[..^".iso".Length] + Path.GetExtension(g.Path);
    }

    public static ExamResult Examine(string root, IReadOnlyList<InstalledGame> games, IReadOnlyList<string> orphanUlParts, ITitleLookup titles)
    {
        var noCode = games.Where(g => g.Code is null).ToList();
        var coded = games.Where(g => g.Code is not null).ToList();

        var names = new List<NameFix>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in coded)
        {
            var key = KeyOf(g);
            if (!seenKeys.Add(key)) continue; // two ul copies of one code are one game
            var current = g.Storage == GameStorage.Ul ? g.Title : Path.GetFileName(g.Path);
            // The title in the stick's own file name wins over the database (ul records keep their title).
            var fromName = g.Storage == GameStorage.Ul ? null : GameTitle.FromFileName(current);
            var isUl = g.Storage == GameStorage.Ul;
            // A ul game keeps its own title; only a title that is just the code asks the database.
            var db = fromName is null && (!isUl || g.Title == g.Code!.Value.Value) ? titles.Find(g.Code!.Value) : null;
            if (fromName is null && db is null && (!isUl || g.Title == g.Code!.Value.Value)) continue; // nothing better to propose
            var proposedTitle = GameFileName.SanitizeTitle(fromName ?? db ?? g.Title);
            var proposed = FinalName(g, proposedTitle, GameNaming.Default);
            if (proposed == current) continue;
            names.Add(new NameFix(key, g, current, proposedTitle, proposed, ReasonFor(g)));
        }

        var all = Enum.GetValues<ArtType>();
        var art = new List<ArtGap>();
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in coded)
        {
            if (!seenCodes.Add(g.Code!.Value.Value)) continue; // art belongs to the code, not to a copy
            var present = g.ArtTypesPresent
                .Select(s => Enum.TryParse<ArtType>(s, true, out var t) ? (ArtType?)t : null)
                .Where(t => t is not null).Select(t => t!.Value).ToHashSet();
            var missing = all.Where(t => !present.Contains(t)).ToList();
            if (missing.Count == 0) continue;
            art.Add(new ArtGap(KeyOf(g), g, !present.Contains(ArtType.COV), missing));
        }

        var duplicates = DriveScanner.DuplicateCodes(coded)
            .Select(c =>
            {
                var copies = coded.Where(g => string.Equals(g.Code!.Value.Value, c.Value, StringComparison.OrdinalIgnoreCase)).ToList();
                return new DuplicateGroup(c, copies, copies.Count(x => x.Storage == GameStorage.Ul) < 2);
            }).ToList();

        return new ExamResult(names, art, duplicates, FindStrays(root, orphanUlParts), FindOplFolders(root), noCode) { RootFiles = FindRootFiles(root) };
    }

    private static string ReasonFor(InstalledGame g)
    {
        if (g.Storage == GameStorage.Ul)
        {
            if (g.Title.Any(c => c > 0x7F)) return Texts.StickExam_ReasonFor;
            if (g.Title.Length > GameFileName.UlNameMax) return Texts.StickExam_ReasonFor2;
            return Texts.StickExam_ReasonFor3;
        }
        var stem = Path.GetFileNameWithoutExtension(g.Path);
        var hasCode = StartsWithCode().IsMatch(stem);
        if (g.Title != GameFileName.SanitizeTitle(g.Title)) return Texts.StickExam_ReasonFor4;
        if (Encoding.UTF8.GetByteCount(g.Title) > GameFileName.IsoTitleMaxBytes) return Texts.StickExam_ReasonFor5;
        return hasCode
            ? Texts.StickExam_ReasonFor6
            : Texts.StickExam_ReasonFor7;
    }

    private static List<StrayEntry> FindStrays(string root, IReadOnlyList<string> orphanUlParts)
    {
        var strays = new List<StrayEntry>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return strays;
        var known = new HashSet<string>(OplLayout.Folders.Concat(OtherOplFolders), StringComparer.OrdinalIgnoreCase);
        var orphans = new HashSet<string>(orphanUlParts.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);

        foreach (var e in Entries(root))
        {
            var name = Path.GetFileName(e.Path);
            if (HiddenSystemNames.Contains(name, StringComparer.OrdinalIgnoreCase) || e.IsHiddenSystem) continue;
            if (e.IsFolder)
            {
                if (known.Contains(name)) continue;
                if (name.Equals(OplKit.FolderName, StringComparison.OrdinalIgnoreCase) && OplKit.IsKit(root)) continue;
                var why = name.Equals(UlRepairUndo.RootFolder, StringComparison.OrdinalIgnoreCase)
                    ? Texts.StickExam_FindStrays : Texts.StickExam_FindStrays2;
                {
                    var (fb, fc) = FolderSize(e.Path);
                    strays.Add(new StrayEntry(name, fb, true, why, fc) { KeepByDefault = name.Equals(UlRepairUndo.RootFolder, StringComparison.OrdinalIgnoreCase) });
                }
                continue;
            }
            if (orphans.Contains(Path.GetFullPath(e.Path)))
            {
                strays.Add(new StrayEntry(name, Length(e.Path), false, Texts.StickExam_FindStrays3) { MaybeGame = true, KeepByDefault = true });
                continue;
            }
            var ext = Path.GetExtension(name);
            if (name.Equals(UlCfgFile.FileName, StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".elf", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)
                || UlPartPattern().IsMatch(name)) continue;
            strays.Add(new StrayEntry(name, Length(e.Path), false, Texts.StickExam_FindStrays4));
        }

        foreach (var sub in new[] { "DVD", "CD" })
        {
            var dir = Path.Combine(root, sub);
            if (!Directory.Exists(dir)) continue;
            foreach (var e in Entries(dir))
            {
                if (e.IsHiddenSystem) continue;
                var name = Path.GetFileName(e.Path);
                var rel = Path.Combine(sub, name);
                if (e.IsFolder)
                {
                    { var (fb, fc) = FolderSize(e.Path); strays.Add(new StrayEntry(rel, fb, true, Texts.StickExam_FindStrays5 + sub + Texts.StickExam_FindStrays6, fc)); }
                    continue;
                }
                var ext = Path.GetExtension(name);
                if (ext.Equals(".iso", StringComparison.OrdinalIgnoreCase) || ext.Equals(".zso", StringComparison.OrdinalIgnoreCase)) continue;
                strays.Add(new StrayEntry(rel, Length(e.Path), false, Texts.StickExam_FindStrays7 + sub + "."));
            }
        }
        return strays.OrderBy(s => s.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<StrayEntry> FindRootFiles(string root)
    {
        var list = new List<StrayEntry>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return list;
        foreach (var e in Entries(root))
        {
            if (e.IsFolder || e.IsHiddenSystem) continue;
            var name = Path.GetFileName(e.Path);
            var ext = Path.GetExtension(name);
            if (name.Equals(UlCfgFile.FileName, StringComparison.OrdinalIgnoreCase)) continue;
            if (!ext.Equals(".elf", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new StrayEntry(name, Length(e.Path), false, Texts.StickExam_FindRootFiles));
        }
        return list.OrderBy(s => s.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<OplFolder> FindOplFolders(string root)
    {
        var list = new List<OplFolder>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return list;
        var names = OplKit.IsKit(root) ? [.. OtherOplFolders, OplKit.FolderName] : OtherOplFolders;
        foreach (var name in names)
        {
            var dir = Path.Combine(root, name);
            if (!Directory.Exists(dir)) continue;
            var (bytes, count) = FolderSize(dir);
            if (count > 0) list.Add(new OplFolder(name, bytes, count));
        }
        return list;
    }

    private readonly record struct Entry(string Path, bool IsFolder, bool IsHiddenSystem);

    private static List<Entry> Entries(string dir)
    {
        var list = new List<Entry>();
        try
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(dir))
            {
                try
                {
                    var attr = File.GetAttributes(path);
                    var hidden = attr.HasFlag(FileAttributes.Hidden) && attr.HasFlag(FileAttributes.System);
                    list.Add(new Entry(path, attr.HasFlag(FileAttributes.Directory), hidden));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    private static long Length(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static (long Bytes, int Count) FolderSize(string dir)
    {
        long bytes = 0;
        int count = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                bytes += Length(f);
                count++;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return (bytes, count);
    }
}
