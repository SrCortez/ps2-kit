using System.Text.RegularExpressions;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary><c>ul.cfg</c> at the root of the drive: a flat array of 64-byte records.</summary>
public static partial class UlCfgFile
{
    public const string FileName = "ul.cfg";

    [GeneratedRegex(@"^ul\.[0-9A-F]{8}\.(?<code>[A-Z]{4}_\d{3}\.\d{2})\.[0-9A-F]{2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PartName();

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
            .Select(g => $"{g.Key} ({g.Count()} {(g.Count() == 1 ? "arquivo" : "arquivos")})").ToList();
        return string.Join(", ", games.Take(5)) + (games.Count > 5 ? "…" : "");
    }

    /// <summary>The game code in the name of each part file (one per file, so a code repeats).</summary>
    public static IEnumerable<string> CodesOf(IEnumerable<string> parts) =>
        parts.Select(p => PartName().Match(Path.GetFileName(p))).Where(m => m.Success).Select(m => m.Groups["code"].Value.ToUpperInvariant());

    /// <summary>
    /// Deletes the files <see cref="FindOrphanParts"/> reports (found again now, never a list from outside). Returns how
    /// many: always 0 when <see cref="IsListLost"/>.
    /// </summary>
    public static int DeleteOrphanParts(string driveRoot)
    {
        if (IsListLost(driveRoot)) return 0;
        var n = 0;
        foreach (var part in FindOrphanParts(driveRoot))
        {
            File.Delete(part);
            n++;
        }
        return n;
    }

    /// <summary>Why a game cannot be written in parts while parts of it are on the drive without a record.</summary>
    public const string UnlistedPartsText =
        "Já há no pendrive arquivos deste jogo em partes que não estão na lista do OPL (ul.cfg). Pode ser o jogo completo. " +
        "Clique em Atualizar e leia o aviso amarelo da tela Jogos antes de gravar de novo.";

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
            throw new InvalidOperationException("Este jogo não está no ul.cfg do pendrive, então não dá para trocar o nome. Clique em Atualizar e tente de novo.");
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
        var path = Path.Combine(driveRoot, FileName);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            foreach (var r in records) fs.Write(r);
            fs.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }
}
