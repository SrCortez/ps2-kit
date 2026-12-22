using PS2Kit.Core.Client;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary>A step of writing the repair, for the tests to fail right after it.</summary>
public enum UlRepairStep { BackupWritten, PartRenamed, CfgWritten, StateWritten }

/// <param name="GamesInList">Records in the new ul.cfg.</param>
/// <param name="BackupFolder">Full path of the folder with the old ul.cfg and the record of the repair.</param>
public sealed record UlRepairResult(int GamesInList, string BackupFolder);

public static partial class UlRepair
{
    public static string ChangedText => Texts.UlRepair_Apply_ChangedText;
    public static string BackupFailedText => Texts.UlRepair_Apply_BackupFailedText;
    public static string RolledBackText => Texts.UlRepair_Apply_RolledBackText;
    public static string StoppedText => Texts.UlRepair_Apply_StoppedText;

    /// <summary>
    /// Writes the chosen lines: examines the drive again and refuses when it changed, keeps a copy of ul.cfg in
    /// <c>PS2KIT\ul\…</c>, renames the parts (never over another file), writes ul.cfg and reads it back. A failure puts
    /// everything back. Refusals and failures are <see cref="StickEditException"/> with the text to show.
    /// </summary>
    public static UlRepairResult Apply(UlRepairPlan plan, IReadOnlyList<UlChoice> choices, ITitleLookup? titles, UlLimits? limits = null) =>
        Apply(plan, choices, titles, limits, DateTime.Now, null, rollBack: true);

    /// <param name="onStep">Test seam: may throw, to fail right after a step.</param>
    /// <param name="rollBack">False simulates a killed program: nothing is put back.</param>
    internal static UlRepairResult Apply(UlRepairPlan plan, IReadOnlyList<UlChoice> choices, ITitleLookup? titles, UlLimits? limits,
        DateTime nowLocal, Action<UlRepairStep>? onStep, bool rollBack)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(choices);
        if (plan.Interrupted) throw new StickEditException(InterruptedText);
        var root = plan.Root;

        // 1. The drive must be what the window showed.
        var fresh = Examine(root, titles, limits);   // a repair stopped since the plan is refused by Preview below
        if (!SameBytes(plan.Cfg, fresh.Cfg) || !SameSets(plan.Sets, fresh.Sets)) throw new StickEditException(ChangedText);
        var matched = new List<UlChoice>();
        foreach (var c in choices)
        {
            var row = fresh.Rows.FirstOrDefault(r => SameRow(r, c.Row)) ?? throw new StickEditException(ChangedText);
            matched.Add(c with { Row = row });
        }
        var preview = Preview(fresh, matched);
        if (preview.Refusal is { } refusal) throw new StickEditException(refusal);

        // 2. No new name is taken: Preview checked it, and each move below never overwrites (a name taken since is put back).

        // 3. The kept copy and the record, read back.
        var folder = UlRepairUndo.NewFolder(root, nowLocal);
        var rec = new UlRepairRecord(1, UlRepairRecord.Writing, nowLocal.ToUniversalTime(), fresh.Cfg is not null,
            fresh.Cfg is null ? null : UlRepairUndo.Sha(fresh.Cfg), UlRepairUndo.Sha(preview.NewCfg), preview.Renames);
        try
        {
            Directory.CreateDirectory(folder);
            if (fresh.Cfg is not null)
            {
                var copy = Path.Combine(folder, UlCfgFile.FileName);
                using (var fs = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(fresh.Cfg);
                    fs.Flush(true);
                }
                if (!File.ReadAllBytes(copy).AsSpan().SequenceEqual(fresh.Cfg)) throw new IOException(Texts.UlRepair_Apply_Apply);
            }
            UlRepairUndo.WriteRecord(folder, rec);
            if (UlRepairUndo.ReadRecord(folder) is null) throw new IOException(Texts.UlRepair_Apply_Apply2);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { /* an old record stays; undo still works */ }
            throw new StickEditException(BackupFailedText, e);
        }

        // 4 to 6. Parts, ul.cfg, state. Anything that fails is put back.
        var cfgWritten = false;
        try
        {
            onStep?.Invoke(UlRepairStep.BackupWritten);
            foreach (var r in preview.Renames)
            {
                File.Move(Path.Combine(root, r.From), Path.Combine(root, r.To), overwrite: false);
                onStep?.Invoke(UlRepairStep.PartRenamed);
            }
            cfgWritten = true;   // from here, ul.cfg may be half written: put back counts on the kept copy
            UlCfgFile.WriteAll(root, preview.NewCfg);
            onStep?.Invoke(UlRepairStep.CfgWritten);
            UlRepairUndo.WriteRecord(folder, rec with { State = UlRepairRecord.Done });
            onStep?.Invoke(UlRepairStep.StateWritten);
        }
        catch (Exception e) when (rollBack)
        {
            throw new StickEditException(PutBack(root, folder, rec, fresh.Cfg, cfgWritten) ? RolledBackText : StoppedText, e);
        }
        return new UlRepairResult(preview.Lines.Count, folder);
    }

    /// <summary>
    /// Undoes a write that failed, looking at the disk for every rename of the record (a move may have gone through and
    /// still failed). True only when the disk was checked to be as before.
    /// </summary>
    private static bool PutBack(string root, string folder, UlRepairRecord rec, byte[]? oldCfg, bool cfgWritten)
    {
        try
        {
            if (cfgWritten)
            {
                if (oldCfg is not null) UlCfgFile.WriteAll(root, oldCfg);
                else
                {
                    var cfg = Path.Combine(root, UlCfgFile.FileName);
                    if (File.Exists(cfg)) File.Delete(cfg);
                    var tmp = cfg + ".tmp";
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
            }
            var allBack = true;
            foreach (var r in rec.Renames.Reverse())
            {
                string to = Path.Combine(root, r.To), from = Path.Combine(root, r.From);
                if (IsOurs(from, r)) continue;   // never moved (a file someone put at the new name is not ours and stays)
                if (!File.Exists(from) && IsOurs(to, r))
                {
                    try { File.Move(to, from, overwrite: false); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { allBack = false; }
                }
                else allBack = false;
            }
            // Checked again on the disk before saying that all is as it was.
            if (!allBack || !rec.Renames.All(r => IsOurs(Path.Combine(root, r.From), r))) return false;
            var cfgNow = Path.Combine(root, UlCfgFile.FileName);
            if (!SameBytes(File.Exists(cfgNow) ? File.ReadAllBytes(cfgNow) : null, oldCfg)) return false;
            UlRepairUndo.WriteRecord(folder, rec with { State = UlRepairRecord.Undone });
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;   // the record says "gravando": the check offers to undo it
        }
    }

    private static bool IsOurs(string path, UlRename r) => File.Exists(path) && new FileInfo(path).Length == r.Length;

    private static bool SameBytes(byte[]? a, byte[]? b) =>
        a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);

    private static bool SameSets(IReadOnlyList<UlPartSet> a, IReadOnlyList<UlPartSet> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.NameCrc == p.Second.NameCrc && p.First.Code == p.Second.Code
            && p.First.Parts.Count == p.Second.Parts.Count
            && p.First.Parts.Zip(p.Second.Parts).All(q => q.First.Index == q.Second.Index && q.First.Length == q.Second.Length
                && string.Equals(Path.GetFileName(q.First.Path), Path.GetFileName(q.Second.Path), StringComparison.Ordinal)));

    /// <summary>The same line in another examination: kind, record, and the sum and code of its parts.</summary>
    private static bool SameRow(UlRepairRow a, UlRepairRow b) =>
        a.Kind == b.Kind && a.RecordIndex == b.RecordIndex && a.Code == b.Code
        && a.Set?.Set.NameCrc == b.Set?.Set.NameCrc && a.Set?.Set.Code == b.Set?.Set.Code;
}
