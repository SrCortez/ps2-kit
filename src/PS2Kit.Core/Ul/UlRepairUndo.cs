using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using PS2Kit.Core.Client;

namespace PS2Kit.Core.Ul;

/// <summary>A repair that can be undone.</summary>
/// <param name="Folder">Full path of its folder (<c>PS2KIT\ul\yyyyMMdd-HHmmss</c>).</param>
/// <param name="Interrupted">It stopped in the middle (the program died while writing).</param>
public sealed record UlUndoInfo(string Folder, DateTime WhenLocal, bool Interrupted);

/// <summary>What putting a repair back did.</summary>
/// <param name="CfgKept">Only the part names went back: ul.cfg changed after a repair that stopped, and it stays as it is now.</param>
/// <param name="Note">What to tell when <paramref name="CfgKept"/> (pt-BR); null otherwise.</param>
public sealed record UlUndoResult(bool CfgKept, string? Note);

/// <summary>What a repair writes in its folder, next to the copy of the old ul.cfg.</summary>
internal sealed record UlRepairRecord(int Version, string State, DateTime CreatedUtc, bool HadCfg, string? OldSha256, string NewSha256,
    IReadOnlyList<UlRename> Renames)
{
    public const string Writing = "gravando";
    public const string Done = "pronto";
    public const string Undone = "desfeito";
}

/// <summary>The copies of ul.cfg kept by each repair, and putting one back.</summary>
public static class UlRepairUndo
{
    /// <summary>Folder of the program on the drive: <c>&lt;root&gt;\PS2KIT\ul\yyyyMMdd-HHmmss\{ul.cfg, conserto.json}</c>.</summary>
    public const string RootFolder = "PS2KIT";
    internal const string RecordFile = "conserto.json";
    private const string StampFormat = "yyyyMMdd-HHmmss";

    /// <summary>Most bytes read from a <c>conserto.json</c> or a kept ul.cfg (they come from a drive): 16 384 records.</summary>
    public const int MaxFileBytes = 1024 * 1024;

    public static string UndoFailedText => Texts.UlRepairUndo_UndoFailedText;

    private static string ListChangedText(string folder) =>
        TextFormat.With(Texts.UlRepairUndo_ListChangedText, folder);

    /// <summary>Told when a stopped repair was finished for the games the list of now already counts on.</summary>
    public static string FinishedText => Texts.UlRepairUndo_FinishedText;

    /// <summary>Told after a stopped repair was undone with ul.cfg kept as it is.</summary>
    public static string CfgKeptText => Texts.UlRepairUndo_CfgKeptText;

    private static string PartsChangedText(string folder) =>
        TextFormat.With(Texts.UlRepairUndo_PartsChangedText, folder);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static string UlFolder(string root) => Path.Combine(root, RootFolder, "ul");

    /// <summary>
    /// The repair to offer for undoing: any one that stopped in the middle (the newest of those, even if older than a finished
    /// one), else the newest finished one not undone yet. A folder whose record is not trustworthy is skipped. Reads only.
    /// </summary>
    public static UlUndoInfo? Latest(string root)
    {
        var dir = UlFolder(root);
        if (!Directory.Exists(dir)) return null;
        List<string> folders;
        try { folders = Directory.EnumerateDirectories(dir).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        UlUndoInfo? done = null;
        foreach (var folder in folders.Select(f => (Path: f, Key: SortKey(Path.GetFileName(f)))).Where(f => f.Key is not null)
                     .OrderByDescending(f => f.Key!.Value.Stamp).ThenByDescending(f => f.Key!.Value.N).Select(f => f.Path))
        {
            var rec = ReadRecord(folder);
            if (rec is null || rec.State == UlRepairRecord.Undone) continue;
            var info = new UlUndoInfo(folder, rec.CreatedUtc.ToLocalTime(), rec.State == UlRepairRecord.Writing);
            if (info.Interrupted) return info;
            done ??= info;
        }
        return done;
    }

    /// <summary>
    /// Puts the old list and the old part names back. Everything is checked before the first file moves. Throws
    /// <see cref="StickEditException"/>; safe to run again after an interruption. A repair that stopped in the middle can
    /// always be undone: with ul.cfg missing (its swap was cut), the old one comes back; with ul.cfg changed after it, only
    /// the part names go back and ul.cfg stays (refused when the list of now uses the new part names).
    /// </summary>
    public static UlUndoResult Undo(string root, UlUndoInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var folder = Path.GetFullPath(info.Folder);
        var expectedParent = Path.GetFullPath(UlFolder(root));
        if (!string.Equals(Path.GetDirectoryName(folder), expectedParent, StringComparison.OrdinalIgnoreCase))
            throw new StickEditException(UndoFailedText);
        var shown = Path.GetRelativePath(root, folder);
        var rec = ReadRecord(folder) ?? throw new StickEditException(PartsChangedText(shown));
        if (rec.State == UlRepairRecord.Undone) return new UlUndoResult(false, null);

        // The list of now must be the one the repair wrote, or already the old one (it stopped before writing it).
        var cfg = Path.Combine(root, UlCfgFile.FileName);
        var tmp = cfg + ".tmp";
        byte[]? now;
        byte[]? old = null;
        string? tmpSha = null;
        try
        {
            now = File.Exists(cfg) ? File.ReadAllBytes(cfg) : null;
            if (rec.HadCfg) old = ReadSmall(Path.Combine(folder, UlCfgFile.FileName)) ?? throw new StickEditException(PartsChangedText(shown));
            if (File.Exists(tmp) && new FileInfo(tmp).Length <= MaxFileBytes) tmpSha = Sha(File.ReadAllBytes(tmp));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(UlRepair.CfgUnreadableText, e);
        }
        var interrupted = rec.State == UlRepairRecord.Writing;
        var nowSha = now is null ? null : Sha(now);
        var isNew = nowSha == rec.NewSha256;
        var isOld = rec.HadCfg ? nowSha == rec.OldSha256 : now is null;
        // Stopped while ul.cfg was being swapped: no ul.cfg, the new one maybe only in ul.cfg.tmp. The old one comes back.
        var swapCut = interrupted && now is null && !isOld;
        var keepCfg = false;
        var forward = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!isNew && !isOld && !swapCut)
        {
            if (!interrupted) throw new StickEditException(ListChangedText(shown));
            // Changed after a stop: ul.cfg stays. The parts go back to the old names, except those the list of now counts on
            // and the old list did not (a game the repair brought in, kept by a later change): the repair is finished for them.
            // Either way each game ends with all its parts under one name.
            var usedNow = PartNamesOf(now!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var usedOld = old is null ? [] : PartNamesOf(old).ToHashSet(StringComparer.OrdinalIgnoreCase);
            forward.UnionWith(rec.Renames.Where(r => usedNow.Contains(r.To) && !usedOld.Contains(r.To)).Select(r => r.To));
            keepCfg = true;
        }

        // Each part: where it must end must be free, and it must be in one place with its size. Checked before any move.
        var moves = new List<(string From, string To)>();
        foreach (var r in rec.Renames)
        {
            var (src, dst) = forward.Contains(r.To) ? (r.From, r.To) : (r.To, r.From);
            var srcPath = Path.Combine(root, src);
            var dstPath = Path.Combine(root, dst);
            bool srcExists = File.Exists(srcPath), dstExists = File.Exists(dstPath);
            if (srcExists && !dstExists && new FileInfo(srcPath).Length == r.Length) moves.Add((srcPath, dstPath));
            else if (dstExists && !srcExists) { /* already there */ }
            else throw new StickEditException(PartsChangedText(shown));
        }

        try
        {
            foreach (var (src, dst) in Enumerable.Reverse(moves))
                File.Move(src, dst, overwrite: false);
            if (!keepCfg)
            {
                if (rec.HadCfg)
                {
                    if (!isOld) UlCfgFile.WriteAll(root, old!);
                }
                else if (now is not null && isNew)
                {
                    File.Delete(cfg);
                }
                // A ul.cfg.tmp left by the cut swap goes only when it is the one this repair wrote.
                if (tmpSha == rec.NewSha256 && File.Exists(tmp)) File.Delete(tmp);
            }
            WriteRecord(folder, rec with { State = UlRepairRecord.Undone });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(UndoFailedText, e);
        }
        return !keepCfg ? new UlUndoResult(false, null) : new UlUndoResult(true, forward.Count > 0 ? FinishedText : CfgKeptText);
    }

    /// <summary>Names of all part files the records of this list point to.</summary>
    private static IEnumerable<string> PartNamesOf(byte[] cfg)
    {
        foreach (var r in UlCfgFile.ParseRecords(cfg, out _))
        {
            if (r.Code is not { } code) continue;
            var crc = UsbaCrc32.Compute(r.Name);
            for (int i = 0; i < r.Parts; i++)
                yield return string.Create(CultureInfo.InvariantCulture, $"ul.{crc:X8}.{code.Value}.{i:x2}");
        }
    }

    /// <summary>The bytes of a file kept on the drive; null when bigger than <see cref="MaxFileBytes"/>.</summary>
    private static byte[]? ReadSmall(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (fs.Length > MaxFileBytes) return null;
        var bytes = new byte[fs.Length];
        fs.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Names in the ul.cfg copies kept by earlier repairs; a copy that cannot be read is skipped.</summary>
    internal static IEnumerable<string> KeptNames(string root)
    {
        var dir = UlFolder(root);
        if (!Directory.Exists(dir)) return [];
        var names = new List<string>();
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                try
                {
                    var cfg = Path.Combine(sub, UlCfgFile.FileName);
                    if (File.Exists(cfg) && ReadSmall(cfg) is { } bytes) names.AddRange(UlCfgFile.ParseRecords(bytes, out _).Select(r => r.Name));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* skip it */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* no names from copies */ }
        return names;
    }

    public static bool HasInterrupted(string root) => Latest(root)?.Interrupted == true;

    /// <summary>A new folder for this repair: the time, then <c>-2</c>, <c>-3</c>… when it exists. Not created here.</summary>
    internal static string NewFolder(string root, DateTime nowLocal)
    {
        var stamp = nowLocal.ToString(StampFormat, CultureInfo.InvariantCulture);
        var dir = UlFolder(root);
        var path = Path.Combine(dir, stamp);
        for (int n = 2; Directory.Exists(path) || File.Exists(path); n++)
            path = Path.Combine(dir, stamp + "-" + n.ToString(CultureInfo.InvariantCulture));
        return path;
    }

    private static (string Stamp, int N)? SortKey(string name)
    {
        var stamp = name.Length >= StampFormat.Length ? name[..StampFormat.Length] : name;
        if (!DateTime.TryParseExact(stamp, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return null;
        var rest = name[stamp.Length..];
        if (rest.Length == 0) return (stamp, 1);
        return rest[0] == '-' && int.TryParse(rest[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? (stamp, n) : null;
    }

    internal static void WriteRecord(string folder, UlRepairRecord rec)
    {
        var path = Path.Combine(folder, RecordFile);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, rec, Json);
            fs.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// The record of a repair, only when it can be trusted: it comes from a drive, so every name must be a part name with no
    /// folder, the sums must look like sums, and the kept copy must have the sum written in the record.
    /// </summary>
    internal static UlRepairRecord? ReadRecord(string folder)
    {
        try
        {
            if (ReadSmall(Path.Combine(folder, RecordFile)) is not { } json) return null;
            var rec = JsonSerializer.Deserialize<UlRepairRecord>(json);
            if (rec is null || rec.Version != 1 || rec.Renames is null) return null;
            if (rec.State is not (UlRepairRecord.Writing or UlRepairRecord.Done or UlRepairRecord.Undone)) return null;
            if (!IsSha(rec.NewSha256) || (rec.HadCfg ? !IsSha(rec.OldSha256) : rec.OldSha256 is not null)) return null;
            foreach (var r in rec.Renames)
            {
                if (r is null || r.Length < 0) return null;
                if (!UlCfgFile.TryParsePartName(r.From, out _, out _, out _) || !UlCfgFile.TryParsePartName(r.To, out _, out _, out _)) return null;
                if (string.Equals(r.From, r.To, StringComparison.OrdinalIgnoreCase)) return null;
            }
            // Each file moves once: no name repeated, and no new name that is also an old one.
            var names = rec.Renames.SelectMany(r => new[] { r.From, r.To }).ToList();
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count) return null;
            if (rec.HadCfg && (ReadSmall(Path.Combine(folder, UlCfgFile.FileName)) is not { } kept || Sha(kept) != rec.OldSha256)) return null;
            return rec;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static bool IsSha(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);

    internal static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
