using System.Text.RegularExpressions;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary><c>ul.cfg</c> at the root of the drive: a flat array of 64-byte records.</summary>
public static partial class UlCfgFile
{
    public const string FileName = "ul.cfg";

    [GeneratedRegex(@"^ul\.(?<crc>[0-9A-F]{8})\.(?<code>[A-Z]{4}_\d{3}\.\d{2})\.(?<n>[0-9A-F]{2})\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PartName();

    /// <summary>
    /// Reads a part file name (<c>ul.XXXXXXXX.CODE.nn</c>, any letter case, no folder). Every name that comes from the drive
    /// passes here before it becomes a path.
    /// </summary>
    public static bool TryParsePartName(string fileName, out uint nameCrc, out GameCode code, out int index)
    {
        nameCrc = 0;
        code = default;
        index = 0;
        if (string.IsNullOrEmpty(fileName)) return false;
        var m = PartName().Match(fileName);
        if (!m.Success || !GameCode.TryParse(m.Groups["code"].Value, out code)) return false;
        nameCrc = uint.Parse(m.Groups["crc"].Value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        index = int.Parse(m.Groups["n"].Value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>
    /// Part files (<c>ul.XXXXXXXX.CODE.nn</c>) in the drive root whose code has no record in ul.cfg: a whole game whose
    /// record was lost, or leftovers of a copy that was killed between renaming its parts and writing ul.cfg. Nothing here
    /// tells one from the other. OPL never shows them, and they block adding the game again. With <paramref name="onlyCode"/>, only that game's leftovers. Throws when ul.cfg cannot be read.
    /// </summary>
    public static IReadOnlyList<string> FindOrphanParts(string driveRoot, GameCode? onlyCode = null)
    {
        if (!Directory.Exists(driveRoot)) return [];
        var records = ReadRaw(driveRoot);
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(driveRoot, "ul.*"))
        {
            var m = PartName().Match(Path.GetFileName(file));
            if (!m.Success || !GameCode.TryParse(m.Groups["code"].Value, out var code)) continue;
            if (onlyCode is { } only && only.Value != code.Value) continue;
            if (records.Any(r => HasCode(r, code))) continue;
            found.Add(file);
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    /// <summary>
    /// True when there are part files but ul.cfg is missing, empty or has no usable record. Every ul game of the drive then
    /// looks like an orphan while its parts are probably whole, so nothing may be deleted. Throws when ul.cfg cannot be read.
    /// </summary>
    public static bool IsListLost(string driveRoot) => Read(driveRoot).Count == 0 && FindOrphanParts(driveRoot).Count > 0;

    /// <summary>"SLUS_203.12 (2 arquivos), SLES_500.01 (1 arquivo)": the games these part files belong to, at most five.</summary>
    public static string DescribeParts(IReadOnlyList<string> parts)
    {
        var games = CodesOf(parts).GroupBy(c => c, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Count() == 1 ? TextFormat.With(Texts.UlCfgFile_PartFilesOne, g.Key) : TextFormat.With(Texts.UlCfgFile_PartFilesMany, g.Key, g.Count())).ToList();
        return string.Join(", ", games.Take(5)) + (games.Count > 5 ? "…" : "");
    }

    /// <summary>The game code in the name of each part file (one per file, so a code repeats).</summary>
    public static IEnumerable<string> CodesOf(IEnumerable<string> parts) =>
        parts.Select(p => PartName().Match(Path.GetFileName(p))).Where(m => m.Success).Select(m => m.Groups["code"].Value.ToUpperInvariant());

    /// <summary>
    /// What "Apagar sobras…" may delete, found again now: only parts out of the list that do not form a whole game. A set
    /// that <see cref="UlSetInspector"/> finds whole stays (it can be brought back with "Recuperar jogos…"), and so does one
    /// whose disc could not be read (a read failure looks the same as a disc that is not a game). Nothing while a repair
    /// stopped in the middle, nor when the list was lost. Reads only.
    /// </summary>
    public static UlOrphanPlan PlanOrphanDelete(string driveRoot, UlLimits? limits = null)
    {
        if (UlRepairUndo.HasInterrupted(driveRoot)) return new([], [], [], Interrupted: true);
        var orphans = FindOrphanParts(driveRoot).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (orphans.Count == 0 || IsListLost(driveRoot)) return new([], [], [], Interrupted: false);
        var deletable = new List<string>();
        var whole = new SortedSet<string>(StringComparer.Ordinal);
        var unchecked_ = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var set in UlPartScanner.Scan(driveRoot))
        {
            if (!set.Parts.All(p => orphans.Contains(p.Path))) continue;
            UlSetProblem problem;
            try { problem = UlSetInspector.Inspect(set, limits).Problem; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = UlSetProblem.Unreadable; }
            switch (problem)
            {
                case UlSetProblem.None: whole.Add(set.Code.Value); break;
                case UlSetProblem.Unreadable: unchecked_.Add(set.Code.Value); break;
                default: deletable.AddRange(set.Parts.Select(p => p.Path)); break;
            }
        }
        deletable.Sort(StringComparer.OrdinalIgnoreCase);
        return new(deletable, [.. whole], [.. unchecked_], Interrupted: false);
    }

    /// <summary>Deletes what <see cref="PlanOrphanDelete"/> allows, found again now (never a list from outside). Returns how many.</summary>
    public static int DeleteOrphanParts(string driveRoot, UlLimits? limits = null)
    {
        var n = 0;
        foreach (var part in PlanOrphanDelete(driveRoot, limits).Deletable)
        {
            File.Delete(part);
            n++;
        }
        return n;
    }

    /// <summary>
    /// Why a game cannot be written in parts while parts of it are on the drive without a record. With a repair stopped in the
    /// middle, the only way out is to undo it (nothing may be recovered or deleted before).
    /// </summary>
    public static string UnlistedPartsTextFor(string driveRoot) =>
        UlRepairUndo.HasInterrupted(driveRoot)
            ? Texts.UlCfgFile_UnlistedPartsTextFor
            : UnlistedPartsText;

    /// <summary>Why a game cannot be written in parts while parts of it are on the drive without a record.</summary>
    public static string UnlistedPartsText => Texts.UlCfgFile_UnlistedPartsText;

    /// <summary>Entries of the drive; empty when there is no ul.cfg. A partial trailing record is ignored.</summary>
    public static IReadOnlyList<UlEntry> Read(string driveRoot)
    {
        var list = new List<UlEntry>();
        foreach (var raw in ReadRaw(driveRoot))
        {
            try { list.Add(UlEntry.FromBytes(raw)); }
            catch (ArgumentException) { /* unparsable record: not listed, but kept untouched on rewrite */ }
        }
        return list;
    }

    /// <summary>True when ul.cfg has a record whose startup field is this code (even if the rest is odd).</summary>
    public static bool Contains(string driveRoot, GameCode code) =>
        ReadRaw(driveRoot).Any(r => HasCode(r, code));

    /// <summary>Adds the entry, replacing any existing record with the same game code. Other records are kept byte for byte.</summary>
    public static void Add(string driveRoot, UlEntry entry)
    {
        var raw = ReadRaw(driveRoot).Where(r => !HasCode(r, entry.Code)).ToList();
        raw.Add(entry.ToBytes());
        Write(driveRoot, raw);
    }

    /// <summary>Removes the record(s) for the code and deletes their part files. Other records are kept byte for byte.</summary>
    public static void Remove(string driveRoot, GameCode code)
    {
        var all = ReadRaw(driveRoot);
        var targets = all.Where(r => HasCode(r, code)).ToList();
        if (targets.Count == 0) return;
        // ul.cfg first: a leftover part is harmless, an entry without parts is not.
        Write(driveRoot, all.Where(r => !HasCode(r, code)).ToList());
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in targets)
        {
            UlEntry target;
            try { target = UlEntry.FromBytes(t); }
            catch (ArgumentException) { continue; }
            for (int i = 0; i < target.Parts; i++) names.Add(target.PartFileName(i));
        }
        foreach (var n in names)
        {
            var part = Path.Combine(driveRoot, n);
            if (File.Exists(part)) File.Delete(part);
        }
    }

    /// <summary>
    /// Gives the game with this code a new name: moves each part still under the old name to the new one, then rewrites
    /// the record (in the same position). Running it again after an interruption finishes the job; a no-op when the
    /// name is already the new one. Throws <see cref="InvalidOperationException"/> when the code has no usable record.
    /// </summary>
    public static void Rename(string driveRoot, GameCode code, string newName)
    {
        var all = ReadRaw(driveRoot);
        int index = all.FindIndex(r => HasCode(r, code));
        UlEntry? old = null;
        if (index >= 0)
        {
            try { old = UlEntry.FromBytes(all[index]); }
            catch (ArgumentException) { /* handled below */ }
        }
        if (old is null)
            throw new InvalidOperationException(Texts.UlCfgFile_Rename);
        var renamed = new UlEntry(newName, old.Code, old.Parts, old.Media);
        for (int i = 0; i < old.Parts; i++)
        {
            var from = Path.Combine(driveRoot, old.PartFileName(i));
            var to = Path.Combine(driveRoot, renamed.PartFileName(i));
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(from)) File.Move(from, to);   // throws when `to` exists too: never overwrite another file
        }
        all[index] = renamed.ToBytes();
        Write(driveRoot, all);
    }

    /// <summary>
    /// Every whole record of ul.cfg as it is on the drive (position and the 64 bytes), broken ones included; empty when
    /// there is no ul.cfg. <paramref name="trailingBytes"/>: loose bytes after the last whole record. Throws when it cannot be read.
    /// </summary>
    public static IReadOnlyList<UlRawRecord> ReadRecords(string driveRoot, out int trailingBytes)
    {
        var path = Path.Combine(driveRoot, FileName);
        if (!File.Exists(path))
        {
            trailingBytes = 0;
            return [];
        }
        return ParseRecords(File.ReadAllBytes(path), out trailingBytes);
    }

    /// <summary>The records of a ul.cfg already read (the live one or a kept copy).</summary>
    public static IReadOnlyList<UlRawRecord> ParseRecords(byte[] content, out int trailingBytes)
    {
        ArgumentNullException.ThrowIfNull(content);
        var list = new List<UlRawRecord>();
        int i = 0;
        for (int off = 0; off + UlEntry.RecordSize <= content.Length; off += UlEntry.RecordSize)
            list.Add(new UlRawRecord(i++, content.AsSpan(off, UlEntry.RecordSize).ToArray()));
        trailingBytes = content.Length % UlEntry.RecordSize;
        return list;
    }

    /// <summary>
    /// Replaces the whole file through ul.cfg.tmp, then reads it back and compares. Throws <see cref="IOException"/> when
    /// what is on the drive is not what was written.
    /// </summary>
    internal static void WriteAll(string driveRoot, byte[] content)
    {
        WriteBytes(driveRoot, content);
        var back = File.ReadAllBytes(Path.Combine(driveRoot, FileName));
        if (!back.AsSpan().SequenceEqual(content))
            throw new IOException(Texts.UlCfgFile_WriteAll);
    }

    /// <summary>
    /// Takes out the records with exactly this name and code (another copy of the same code under another name stays);
    /// the part files are not touched. Other records are kept byte for byte.
    /// </summary>
    public static void RemoveRecord(string driveRoot, UlEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var all = ReadRaw(driveRoot);
        var kept = all.Where(r => !(HasCode(r, entry.Code) && new UlRawRecord(0, r).Name == entry.Name)).ToList();
        if (kept.Count == all.Count) return;
        Write(driveRoot, kept);
    }

    private static bool HasCode(byte[] record, GameCode code)
    {
        var field = record.AsSpan(35, 12);
        int nul = field.IndexOf((byte)0);
        if (nul >= 0) field = field[..nul];
        return System.Text.Encoding.Latin1.GetString(field) == code.Value;
    }

    private static List<byte[]> ReadRaw(string driveRoot)
    {
        var path = Path.Combine(driveRoot, FileName);
        var list = new List<byte[]>();
        if (!File.Exists(path)) return list;
        var all = File.ReadAllBytes(path);
        for (int off = 0; off + UlEntry.RecordSize <= all.Length; off += UlEntry.RecordSize)
            list.Add(all.AsSpan(off, UlEntry.RecordSize).ToArray());
        return list;
    }

    private static void Write(string driveRoot, List<byte[]> records)
    {
        var all = new byte[records.Count * UlEntry.RecordSize];
        for (int i = 0; i < records.Count; i++) records[i].CopyTo(all, i * UlEntry.RecordSize);
        WriteBytes(driveRoot, all);
    }

    private static void WriteBytes(string driveRoot, byte[] content)
    {
        var path = Path.Combine(driveRoot, FileName);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(content);
            fs.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>What "Apagar sobras…" would delete of the split games.</summary>
/// <param name="Deletable">Full paths of the parts that do not form a whole game.</param>
/// <param name="WholeGames">Codes of the whole games out of the list: they stay.</param>
/// <param name="Unchecked">Codes whose disc could not be read: they stay too.</param>
/// <param name="Interrupted">A repair of the list stopped in the middle: nothing is deleted until it is undone.</param>
public sealed record UlOrphanPlan(IReadOnlyList<string> Deletable, IReadOnlyList<string> WholeGames, IReadOnlyList<string> Unchecked,
    bool Interrupted);
