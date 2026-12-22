using System.Globalization;
using PS2Kit.Core.Client;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary>What a line of the repair does.</summary>
public enum UlFixKind
{
    /// <summary>Whole parts without a record: the game enters the list.</summary>
    Add,
    /// <summary>A record whose name does not match its parts: rewritten in the same place (and the parts renamed when needed).</summary>
    MatchName,
    /// <summary>Count of parts (byte 47) and/or media (byte 48) corrected in the original bytes.</summary>
    FixRecord,
    /// <summary>A record with no part on the drive leaves the list.</summary>
    DropNoParts,
    /// <summary>A second record of the same game leaves the list.</summary>
    DropRepeated,
    /// <summary>A broken record with no file of its own leaves the list.</summary>
    DropBroken,
    /// <summary>Only a message: nothing can be done here (see <see cref="UlRepairRow.Blocked"/>).</summary>
    None,
}

/// <summary>One line of the repair window and of the check.</summary>
/// <param name="Title">What the line is called: the name of the record, the suggested name or the code.</param>
/// <param name="Code">The game code the line writes (the disc's when it differs from the parts'); the record's for the others.</param>
/// <param name="Set">The parts of this line; null for a record without parts.</param>
/// <param name="RecordIndex">Position in ul.cfg of the record it changes or removes; null for Add.</param>
/// <param name="Name">Suggestion and whether its sum matches; null for Drop* and for None without a name.</param>
/// <param name="NewParts">FixRecord: the right count, or null.</param>
/// <param name="NewMedia">FixRecord: the right media, or null.</param>
/// <param name="Checked">Whether it comes chosen.</param>
/// <param name="Blocked">Why this line cannot be chosen (pt-BR); null when it can.</param>
public sealed record UlRepairRow(UlFixKind Kind, string Title, GameCode? Code, UlSetInspection? Set, int? RecordIndex,
    UlName? Name, byte? NewParts, DiscMedia? NewMedia, bool Checked, string? Blocked)
{
    public bool CanChoose => Blocked is null && Kind != UlFixKind.None;
    public bool NameIsEditable => Kind is UlFixKind.Add or UlFixKind.MatchName && CanChoose;

    /// <summary>The disc says another code than the names of the parts: they are renamed to the disc's.</summary>
    public bool CodeChanges => Set?.DiscCode is { } disc && disc.Value != Set.Set.Code.Value && Kind is UlFixKind.Add or UlFixKind.MatchName;
}

/// <summary>Everything read from the drive and the lines of the repair. Built by <see cref="UlRepair.Examine"/>; never changes the drive.</summary>
/// <param name="Cfg">The bytes of ul.cfg; null when there is none.</param>
/// <param name="Interrupted">An earlier repair stopped in the middle: nothing may be written before it is undone.</param>
public sealed record UlRepairPlan(string Root, byte[]? Cfg, IReadOnlyList<UlRawRecord> Records, int TrailingBytes,
    IReadOnlyList<UlPartSet> Sets, IReadOnlyList<UlRepairRow> Rows, bool Interrupted)
{
    /// <summary>Something to write: a row that can be chosen, or loose bytes at the end of ul.cfg.</summary>
    public bool HasWork => !Interrupted && (Rows.Any(r => r.CanChoose) || TrailingBytes > 0);
}

/// <param name="TypedName">Only for rows with <see cref="UlRepairRow.NameIsEditable"/>; null keeps the suggestion.</param>
public sealed record UlChoice(UlRepairRow Row, string? TypedName = null);

/// <summary>A part that gets a new name: plain file names (no folder) and the size it must still have.</summary>
public sealed record UlRename(string From, string To, long Length);

/// <summary>One line of "Como a lista vai ficar".</summary>
public sealed record UlListLine(string Name, string Code, int Parts, byte Media);

/// <summary>What writing the chosen lines would do.</summary>
/// <param name="Refusal">Not null: nothing may be written (pt-BR).</param>
/// <param name="RowRefusals">Per index in the choices: why that line cannot be written as it is.</param>
/// <param name="Names">Per index in the choices: the name that line writes (Add and MatchName only).</param>
public sealed record UlRepairPreview(byte[] NewCfg, IReadOnlyList<UlRename> Renames, IReadOnlyList<UlListLine> Lines,
    int Added, int Fixed, int Dropped, int Unchanged, string? Refusal, IReadOnlyDictionary<int, string> RowRefusals)
{
    public IReadOnlyDictionary<int, UlName> Names { get; init; } = new Dictionary<int, UlName>();
}

/// <summary>
/// Rebuilds ul.cfg from the parts on the drive: <see cref="Examine"/> reads and lists, <see cref="Preview"/> computes what
/// would be written (no disk access), <c>Apply</c> writes with a kept copy. See
/// the project's internal design notes.
/// </summary>
public static partial class UlRepair
{
    public static string CfgUnreadableText => Texts.UlRepair_CfgUnreadableText;
    public static string NameEmptyText => Texts.UlRepair_NameEmptyText;
    public static string NameTakenText => Texts.UlRepair_NameTakenText;
    public static string PartTakenText => Texts.UlRepair_PartTakenText;
    public static string InterruptedText => Texts.UlRepair_InterruptedText;
    /// <summary>Why "Atualizar pendrive" does not start: without the record, the two halves of a game look like leftovers.</summary>
    public static string UpdateInterruptedText => Texts.UlRepair_UpdateInterruptedText;
    public static string FixRowsText => Texts.UlRepair_FixRowsText;

    private static string OtherCopyText(GameCode code, uint crc) =>
        TextFormat.With(Texts.UlRepair_OtherCopyText, code.Value, crc);

    private static string OtherLooseCopyText(GameCode code, uint winnerCrc) =>
        TextFormat.With(Texts.UlRepair_OtherLooseCopyText, code.Value, winnerCrc);

    private static string BrokenWithFilesText(string codeText) =>
        TextFormat.With(Texts.UlRepair_BrokenWithFilesText, codeText);

    /// <summary>
    /// Reads ul.cfg and the parts and builds the lines. Reads only. Throws <see cref="StickEditException"/> when ul.cfg or
    /// the root cannot be read.
    /// </summary>
    public static UlRepairPlan Examine(string root, ITitleLookup? titles, UlLimits? limits = null, CancellationToken ct = default)
    {
        var l = limits ?? new UlLimits();
        byte[]? cfg;
        IReadOnlyList<UlPartSet> sets;
        List<string> rootFiles;
        try
        {
            var path = Path.Combine(root, UlCfgFile.FileName);
            cfg = File.Exists(path) ? File.ReadAllBytes(path) : null;
            sets = UlPartScanner.Scan(root);
            rootFiles = Directory.EnumerateFiles(root, "ul.*").Select(f => Path.GetFileName(f)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(CfgUnreadableText, e);
        }
        var records = cfg is null ? [] : UlCfgFile.ParseRecords(cfg, out _);
        var trailing = cfg is null ? 0 : cfg.Length % UlEntry.RecordSize;

        var inspections = new Dictionary<UlPartSet, UlSetInspection>(ReferenceEqualityComparer.Instance);
        foreach (var s in sets)
        {
            ct.ThrowIfCancellationRequested();
            inspections[s] = UlSetInspector.Inspect(s, l);
        }

        var known = records.Select(r => r.Name).Concat(UlRepairUndo.KeptNames(root)).ToList();
        string? TitleOf(UlSetInspection i) =>
            (i.DiscCode is { } d ? titles?.Find(d) : null) ?? titles?.Find(i.Set.Code);

        var rows = new List<UlRepairRow>();
        var used = new HashSet<UlPartSet>(ReferenceEqualityComparer.Instance);
        var firstOf = new HashSet<(uint, string)>();
        var exact = new Dictionary<int, UlPartSet>();
        var rowOfRecord = new Dictionary<int, UlRepairRow?>();

        // Pass 1: broken, repeated and records whose parts are exactly theirs.
        foreach (var r in records)
        {
            if (r.Code is not { } code)
            {
                var prefix = $"ul.{UsbaCrc32.Compute(r.Name):X8}.{r.CodeText}.";
                var hasFiles = rootFiles.Any(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                rowOfRecord[r.Index] = hasFiles
                    ? new UlRepairRow(UlFixKind.None, Display(r), null, null, r.Index, null, null, null, false, BrokenWithFilesText(r.CodeText))
                    : new UlRepairRow(UlFixKind.DropBroken, Display(r), null, null, r.Index, null, null, null, true, null);
                continue;
            }
            var key = (UsbaCrc32.Compute(r.Name), code.Value);
            if (!firstOf.Add(key))
            {
                rowOfRecord[r.Index] = new UlRepairRow(UlFixKind.DropRepeated, Display(r), code, null, r.Index, null, null, null, true, null);
                continue;
            }
            var set = sets.FirstOrDefault(s => s.NameCrc == key.Item1 && s.Code.Value == code.Value);
            if (set is null) continue;
            used.Add(set);
            exact[r.Index] = set;
            rowOfRecord[r.Index] = FixOf(r, code, inspections[set], l);
        }

        // Pass 2: records without their parts. Exactly one loose set of the same code: the name does not match.
        foreach (var r in records)
        {
            if (rowOfRecord.ContainsKey(r.Index) || exact.ContainsKey(r.Index) || r.Code is not { } code) continue;
            var loose = sets.Where(s => !used.Contains(s) && s.Code.Value == code.Value).ToList();
            if (loose.Count == 1)
            {
                var set = loose[0];
                used.Add(set);
                var ins = inspections[set];
                if (ins.Problem != UlSetProblem.None)
                {
                    rowOfRecord[r.Index] = new UlRepairRow(UlFixKind.None, Display(r), code, ins, r.Index, null, null, null, false, ins.Text);
                    continue;
                }
                var finalCode = ins.DiscCode ?? code;
                var found = UlNameFinder.Find(set.NameCrc, finalCode, known, TitleOf(ins));
                // Nothing matches: keep the name the person sees in OPL today, and rename the parts to it.
                var name = Shown(set, finalCode, found.Matches || !UlNameFinder.IsUlName(r.Name) ? found : new UlName(r.Name, false));
                var codeChanges = finalCode.Value != set.Code.Value;
                rowOfRecord[r.Index] = new UlRepairRow(UlFixKind.MatchName, Display(r), finalCode, ins, r.Index, name, null, null,
                    !codeChanges, null);
                continue;
            }
            rowOfRecord[r.Index] = loose.Count > 1
                // Several loose copies: one of them may be this game, so the record is not "without parts". Nothing is guessed.
                ? new UlRepairRow(UlFixKind.None, Display(r), code, null, r.Index, null, null, null, false, SeveralCopiesText(code, loose.Count))
                : new UlRepairRow(UlFixKind.DropNoParts, Display(r), code, null, r.Index, null, null, null, true, null);
        }
        // Codes that stay in the list (a record that comes marked to leave does not count; Preview refuses if it is kept).
        var keptCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in records)
        {
            rowOfRecord.TryGetValue(r.Index, out var row);
            if (row is not null) rows.Add(row);
            if (row is { Kind: UlFixKind.DropNoParts or UlFixKind.DropRepeated or UlFixKind.DropBroken }) continue;
            if (r.Code is { } c) keptCodes.Add(c.Value);
            if (row?.Code is { } rc) keptCodes.Add(rc.Value);
        }

        // Pass 3: loose sets enter the list. One per code: the one whose name matches, then the bigger.
        var adds = new List<UlRepairRow>();
        foreach (var set in sets.Where(s => !used.Contains(s)))
        {
            var ins = inspections[set];
            if (ins.Problem != UlSetProblem.None)
            {
                adds.Add(new UlRepairRow(UlFixKind.None, set.Code.Value, set.Code, ins, null, null, null, null, false, ins.Text));
                continue;
            }
            var finalCode = ins.DiscCode ?? set.Code;
            var name = Shown(set, finalCode, UlNameFinder.Find(set.NameCrc, finalCode, known, TitleOf(ins)));
            adds.Add(new UlRepairRow(UlFixKind.Add, name.Text, finalCode, ins, null, name, null, null,
                finalCode.Value == set.Code.Value, null));
        }
        foreach (var group in adds.Where(a => a.Kind == UlFixKind.Add).GroupBy(a => a.Code!.Value.Value).ToList())
        {
            var ordered = group.OrderByDescending(a => a.Name!.Matches).ThenByDescending(a => a.Set!.Set.TotalBytes).ToList();
            var winner = keptCodes.Contains(group.Key) ? null : ordered[0];
            foreach (var a in ordered.Where(a => !ReferenceEquals(a, winner)))
            {
                var i = adds.IndexOf(a);
                adds[i] = a with
                {
                    Checked = false,
                    Blocked = winner is null ? OtherCopyText(a.Code!.Value, a.Set!.Set.NameCrc) : OtherLooseCopyText(a.Code!.Value, winner.Set!.Set.NameCrc),
                };
            }
        }
        rows.AddRange(adds.OrderBy(a => a.Code?.Value ?? "", StringComparer.Ordinal));

        return new UlRepairPlan(root, cfg, records, trailing, sets, rows, Interrupted: UlRepairUndo.HasInterrupted(root));
    }

    private static string SeveralCopiesText(GameCode code, int n) =>
        TextFormat.With(Texts.UlRepair_SeveralCopiesText, n, code.Value);

    private static string MissingLastText(int have, int listed) =>
        TextFormat.With(Texts.UlRepair_MissingLastText, UlSetInspector.PartList(Enumerable.Range(have, listed - have)));

    /// <summary>
    /// The suggestion as it will be written: the window sends the box back as typed, so the box must already hold the
    /// written form (<see cref="UlNameFinder.FromTyped"/> of it gives it back unchanged).
    /// </summary>
    private static UlName Shown(UlPartSet set, GameCode code, UlName name) =>
        name.Matches ? name : UlNameFinder.FromTyped(set.NameCrc, code, name.Text) ?? name;

    private static string Display(UlRawRecord r) =>
        r.Name.Length > 0 ? r.Name : r.CodeText.Length > 0 ? r.CodeText : Texts.UlRepair_Display;

    /// <summary>A record with its own parts: right, or count and media to correct. Null when nothing is wrong.</summary>
    private static UlRepairRow? FixOf(UlRawRecord r, GameCode code, UlSetInspection ins, UlLimits l)
    {
        if (ins.Problem != UlSetProblem.None)
            return new UlRepairRow(UlFixKind.None, r.Name, code, ins, r.Index, null, null, null, false, ins.Text);
        // The list says more parts and the last one is whole: the next ones are missing (a second layer is not declared by the
        // first one, so the disc alone does not tell). Never lower the count then.
        if (r.Parts > ins.Set.Parts.Count && ins.Set.Parts[^1].Length == l.PartBytes)
            return new UlRepairRow(UlFixKind.None, r.Name, code, ins, r.Index, null, null, null, false, MissingLastText(ins.Set.Parts.Count, r.Parts));
        byte? parts = r.Parts != ins.Set.Parts.Count ? (byte)ins.Set.Parts.Count : null;
        DiscMedia? sure = r.Media switch
        {
            (byte)DiscMedia.CD when ins.Media == DiscMedia.DVD => DiscMedia.DVD,
            (byte)DiscMedia.CD or (byte)DiscMedia.DVD => null,
            _ => ins.Media,
        };
        if (parts is not null || sure is not null)
            return new UlRepairRow(UlFixKind.FixRecord, r.Name, code, ins, r.Index, null, parts, sure, true, null);
        // DVD with the size of a CD: there are small DVDs, so only a tip, unchecked.
        if (r.Media == (byte)DiscMedia.DVD && ins.Media == DiscMedia.CD)
            return new UlRepairRow(UlFixKind.FixRecord, r.Name, code, ins, r.Index, null, null, DiscMedia.CD, false, null);
        return null;
    }

    /// <summary>What writing these choices would do. Pure, except <see cref="File.Exists(string)"/> for the new part names.</summary>
    public static UlRepairPreview Preview(UlRepairPlan plan, IReadOnlyList<UlChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(choices);
        var slots = plan.Records.Select(r => (Bytes: (byte[]?)r.Bytes, Changed: false)).ToArray();
        var added = new List<(int Choice, UlEntry Entry)>();
        var renames = new List<UlRename>();
        var refusals = new Dictionary<int, string>();
        var names = new Dictionary<int, UlName>();
        int nAdded = 0, nFixed = 0, nDropped = 0;
        var newNames = new List<(int Choice, string Name, int? Index)>();

        for (int i = 0; i < choices.Count; i++)
        {
            var row = choices[i].Row;
            if (!row.CanChoose) continue;
            switch (row.Kind)
            {
                case UlFixKind.DropNoParts or UlFixKind.DropRepeated or UlFixKind.DropBroken:
                    slots[row.RecordIndex!.Value] = (null, true);
                    nDropped++;
                    break;

                case UlFixKind.FixRecord:
                {
                    var b = (byte[])plan.Records[row.RecordIndex!.Value].Bytes.Clone();
                    if (row.NewParts is { } p) b[47] = p;
                    if (row.NewMedia is { } m) b[48] = (byte)m;
                    slots[row.RecordIndex.Value] = (b, true);
                    nFixed++;
                    break;
                }

                case UlFixKind.Add or UlFixKind.MatchName:
                {
                    var set = row.Set!.Set;
                    var code = row.Code!.Value;
                    UlName? name = row.Name;
                    if (choices[i].TypedName is { } typed)
                        name = UlNameFinder.FromTyped(set.NameCrc, code, typed);
                    if (name is null)
                    {
                        refusals[i] = NameEmptyText;
                        continue;
                    }
                    names[i] = name;
                    var entry = new UlEntry(name.Text, code, (byte)set.Parts.Count, row.Set.Media);
                    newNames.Add((i, name.Text, row.RecordIndex));
                    for (int k = 0; k < set.Parts.Count; k++)
                    {
                        var from = Path.GetFileName(set.Parts[k].Path);
                        var to = entry.PartFileName(k);
                        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) continue;
                        if (File.Exists(Path.Combine(plan.Root, to)))
                        {
                            refusals.TryAdd(i, string.Format(CultureInfo.InvariantCulture, PartTakenText, to));
                            continue;
                        }
                        renames.Add(new UlRename(from, to, set.Parts[k].Length));
                    }
                    if (row.Kind == UlFixKind.MatchName)
                    {
                        slots[row.RecordIndex!.Value] = (entry.ToBytes(), true);
                        nFixed++;
                    }
                    else
                    {
                        added.Add((i, entry));
                        nAdded++;
                    }
                    break;
                }
            }
        }

        // The same name twice in the new list: OPL would show two games with one name, and the parts may collide.
        var kept = new List<string>();
        for (int k = 0; k < slots.Length; k++)
            if (slots[k].Bytes is { } b && !newNames.Any(n => n.Index == k)) kept.Add(new UlRawRecord(k, b).Name);
        var taken = new HashSet<string>(kept, StringComparer.OrdinalIgnoreCase);
        foreach (var n in newNames)
            if (!taken.Add(n.Name)) refusals.TryAdd(n.Choice, NameTakenText);

        // A game that enters must not share its code with one that stays (remove, rename and check work by code).
        var keptCodes = new HashSet<string>(StringComparer.Ordinal);
        for (int k = 0; k < slots.Length; k++)
            if (slots[k].Bytes is { } b && new UlRawRecord(k, b).Code is { } c) keptCodes.Add(c.Value);
        foreach (var a in added)
            if (!keptCodes.Add(a.Entry.Code.Value))
                refusals.TryAdd(a.Choice, OtherCopyText(a.Entry.Code, choices[a.Choice].Row.Set!.Set.NameCrc));

        var ordered = new List<byte[]>();
        foreach (var s in slots)
            if (s.Bytes is { } b) ordered.Add(b);
        foreach (var a in added.OrderBy(a => a.Entry.Code.Value, StringComparer.Ordinal))
            ordered.Add(a.Entry.ToBytes());

        var cfg = new byte[ordered.Count * UlEntry.RecordSize];
        for (int k = 0; k < ordered.Count; k++) ordered[k].CopyTo(cfg, k * UlEntry.RecordSize);
        var lines = ordered.Select((o, k) => new UlRawRecord(k, o)).Select(r => new UlListLine(r.Name, r.CodeText, r.Parts, r.Media)).ToList();
        var unchanged = slots.Count(s => s.Bytes is not null && !s.Changed);

        string? refusal = plan.Interrupted ? InterruptedText
            : refusals.Count > 0 ? (refusals.Count == 1 ? refusals.Values.First() : FixRowsText)
            : null;
        return new UlRepairPreview(cfg, renames, lines, nAdded, nFixed, nDropped, unchanged, refusal, refusals) { Names = names };
    }
}
