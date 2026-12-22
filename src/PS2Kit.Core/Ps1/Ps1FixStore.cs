using System.Globalization;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Ps1;

/// <summary>The steps of applying a fix, named for the tests that stop it midway.</summary>
public enum Ps1FixStep { Record, SetAside, Copy, Cheats }

/// <summary>What the window says about the game now.</summary>
/// <param name="Applied">The fix the program applied (from its record); null when none.</param>
/// <param name="ByHand">There are <c>PATCH_n</c>/<c>TROJAN_n</c> files the program did not put there.</param>
/// <param name="BrokenRecord">A record is there but is not in the form the program writes.</param>
public sealed record Ps1FixStatus(string? Applied, bool ByHand, bool BrokenRecord);

/// <summary>
/// Applies a fix of a pack to the folder of every disc of a PS1 game on the stick, and undoes it (stage 16). The record
/// <c>correcao-ps2kit.json</c> goes in each folder before the first change, so a fix stopped by a crash can still be
/// undone. Each file goes through a <c>.part</c>, read again and compared before it takes its name. A failure or a
/// cancel midway puts everything back; what does not come back is named. Never reads, changes or copies a <c>.VCD</c>
/// or <c>.VMC</c>; never writes in the pack.
/// </summary>
/// <param name="freeBytes">Free space of the drive of a root; the drive's own when null.</param>
/// <param name="before">Called before each step (tests stop the work there).</param>
/// <param name="readBack">Reads a written file again to compare it; <see cref="File.ReadAllBytes(string)"/> when null.</param>
/// <param name="clock">The date of the record; the computer clock when null.</param>
public sealed class Ps1FixStore(
    Func<string, long>? freeBytes = null, Action<Ps1FixStep, int, string>? before = null,
    Func<string, byte[]>? readBack = null, Func<DateTimeOffset>? clock = null)
{
    private static string ChangedText => Texts.Ps1FixStore_ChangedText;
    private static string NoSpaceText => Texts.Ps1FixStore_NoSpaceText;
    private static string FailedText => Texts.Ps1FixStore_FailedText;
    private static string CanceledText => Texts.Ps1FixStore_CanceledText;
    private static string LeftText => Texts.Ps1FixStore_LeftText;
    private static string NoRecordText => Texts.Ps1FixStore_NoRecordText;
    private static string UndoFailedText => Texts.Ps1FixStore_UndoFailedText;
    private static string ReplaceLeftText => Texts.Ps1FixStore_ReplaceLeftText;
    private static string FileChangedText => Texts.Ps1FixStore_FileChangedText;
    private static string NotBackText => Texts.Ps1FixStore_NotBackText;
    private static string CheatsChangedText => Texts.Ps1FixStore_CheatsChangedText;
    private static string ReplaceNotWholeText => Texts.Ps1FixStore_ReplaceNotWholeText;
    private static string ReplaceUndoneText => Texts.Ps1FixStore_ReplaceUndoneText;
    private static string KeptText => Texts.Ps1FixStore_KeptText;
    private static string FolderText => Texts.Ps1FixStore_FolderText;

    private readonly Func<string, byte[]> _readBack = readBack ?? File.ReadAllBytes;

    /// <summary>Throws <see cref="StickEditException"/> (message ready to show).</summary>
    public Ps1FixStatus Status(string root, InstalledGame game)
    {
        var states = Ps1FixPlanner.Read(root, game);
        var applied = states.Select(s => s.Record?.Name).FirstOrDefault(n => n is not null);
        var byHand = states.Any(s => s.Fixes.Any(f => s.Record?.Entered.Any(e => e.Name.Equals(f, StringComparison.OrdinalIgnoreCase)) != true)
                                     || s.Asides.Any(a => s.Record?.SetAside.Any(x => Ps1FixRecord.AsideOf(x).Equals(a, StringComparison.OrdinalIgnoreCase)) != true));
        return new Ps1FixStatus(applied, byHand, states.Any(s => s.RecordFound && s.Record is null));
    }

    /// <summary>What applying <paramref name="match"/> would do now. Reads the stick only.</summary>
    public Ps1FixPlan Plan(string root, InstalledGame game, Ps1FixMatch match) =>
        Planned(Ps1FixPlanner.Read(root, game), match, Ps1FixNames.RegionOf(game.Code));

    /// <summary>
    /// The plan, refused when the fix of the program that is there would not come out whole (something changed after it):
    /// replacing it would undo part of it and then stop, so the person undoes it first and sees what stayed.
    /// </summary>
    private static Ps1FixPlan Planned(List<Ps1FixDiscState> states, Ps1FixMatch match, Ps1Region region)
    {
        var plan = Ps1FixPlanner.Plan(states, match, region);
        if (plan.Refused is not null) return plan;
        foreach (var s in states)
            if (s.Record is { } r && !UndoesWhole(s, r))
                return plan with { Refused = string.Format(CultureInfo.InvariantCulture, ReplaceNotWholeText, r.Name) };
        return plan;
    }

    /// <summary>True when <see cref="UndoDisc"/> would leave nothing behind. Reads only.</summary>
    private static bool UndoesWhole(Ps1FixDiscState s, Ps1FixRecord r)
    {
        try
        {
            var folder = s.Disc.Folder;
            var going = new List<string>();
            foreach (var e in r.Entered)
            {
                var path = Path.Combine(folder, e.Name);
                if (!File.Exists(path)) continue;
                var ours = ReadStick(path) is { } now && Ps1FixPackReader.Sha(now) == e.Sha256;
                var personsInPlace = r.SetAside.Any(a => a.Equals(e.Name, StringComparison.OrdinalIgnoreCase))
                                     && !File.Exists(Path.Combine(folder, Ps1FixRecord.AsideOf(e.Name)));
                if (personsInPlace) { if (ours) return false; }   // ours with the person's copy gone: it would stay
                else if (!ours) return false;
                else going.Add(e.Name);
            }
            foreach (var name in r.SetAside)
                if (File.Exists(Path.Combine(folder, Ps1FixRecord.AsideOf(name))) && File.Exists(Path.Combine(folder, name))
                    && !going.Contains(name, StringComparer.OrdinalIgnoreCase)) return false;
            if (!Ps1FixDisc.Same(r.CheatsBefore, r.CheatsAfter))
            {
                var current = File.Exists(s.Disc.File) ? File.ReadAllBytes(s.Disc.File) : null;
                if (!Ps1FixDisc.Same(current, r.CheatsAfter) && !Ps1FixDisc.Same(current, r.CheatsBefore)) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A fix file of the stick, or null when it is bigger than any fix file can be. I/O errors go up as they are.</summary>
    private static byte[]? ReadStick(string path) =>
        new FileInfo(path).Length <= Ps1FixPackReader.MaxFileBytes ? File.ReadAllBytes(path) : null;

    /// <summary>The name kept in the record: text that can be written and read back (no half characters), up to the size the reader takes.</summary>
    private static string RecordName(string name)
    {
        var clean = System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(name));
        return clean.Length <= Ps1FixRecord.MaxNameLength ? clean : "…" + clean[^(Ps1FixRecord.MaxNameLength - 1)..];
    }

    /// <summary>
    /// Applies <paramref name="shown"/>, the plan the person saw. A fix of the program already there is undone first. The
    /// stick and the pack are read again: if what would be copied is not what was shown, nothing is done. Throws
    /// <see cref="StickEditException"/> (message ready to show) for a refusal, a failure or a cancel; in the last two,
    /// everything came back unless the message names what did not.
    /// </summary>
    public void Apply(string root, InstalledGame game, Ps1FixPlan shown, CancellationToken ct = default)
    {
        if (shown.Refused is { } refused) throw new StickEditException(refused);
        var region = Ps1FixNames.RegionOf(game.Code);
        var states = Ps1FixPlanner.Read(root, game);
        var plan = Planned(states, shown.Match, region);
        if (plan.Refused is { } now) throw new StickEditException(now);
        if (!plan.SameChanges(shown)) throw new StickEditException(ChangedText);

        // What is copied must be what was shown: the pack is read again now and these bytes are the ones written.
        var bytes = new List<byte[]>();
        foreach (var f in shown.Entering)
        {
            var b = Ps1FixPackReader.ReadBytes(f.Path, Ps1FixPackReader.MaxFileBytes);
            if (b is null || Ps1FixPackReader.Sha(b) != f.Sha256) throw new StickEditException(ChangedText);
            bytes.Add(b);
        }
        if (shown.Cheats is { } c)
        {
            var b = Ps1FixPackReader.ReadBytes(c.Path, Ps1CheatsFile.MaxBytes);
            if (b is null || Ps1FixPackReader.Sha(b) != c.Sha256) throw new StickEditException(ChangedText);
        }
        ct.ThrowIfCancellationRequested();

        // A fix of the program already there goes first; then the stick must be what the plan expected.
        var need = plan.Bytes + plan.Discs.Count * (64L * 1024 * (plan.Entering.Count + 2) + 2L * Ps1CheatsFile.MaxBytes);
        if (Free(root) is { } free && free < need)
            throw new StickEditException(string.Format(CultureInfo.InvariantCulture, NoSpaceText, Megabytes(need)));

        // A fix of the program already there goes first (it was checked above to come out whole); then the stick must be
        // what the plan expected. From here on something did change, and the messages say so.
        if (states.Any(s => s.Record is not null))
        {
            List<string> left;
            try { left = UndoAll(root, states); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new StickEditException(Directory.Exists(root) ? UndoFailedText : StickGameEdits.StickMissingText, e);
            }
            if (left.Count > 0) throw new StickEditException(string.Format(CultureInfo.InvariantCulture, ReplaceLeftText, string.Join(" ", left)));
            states = Ps1FixPlanner.Read(root, game);
            plan = Planned(states, shown.Match, region);
            if (plan.Refused is not null || !plan.SameChanges(shown)) throw new StickEditException(ReplaceUndoneText);
        }

        var written = new List<(Ps1FixDiscState State, Ps1FixRecord Record)>();
        try
        {
            var date = clock?.Invoke() ?? DateTimeOffset.UtcNow;
            for (var i = 0; i < states.Count; i++)
            {
                var d = plan.Discs[i];
                var record = new Ps1FixRecord(RecordName(plan.Name), date, plan.Entering.Select(f => new Ps1FixEntered(f.Name, f.Sha256)).ToList(),
                    d.SetAside, d.CheatsChange ? d.CheatsBefore : null, d.CheatsChange ? d.CheatsAfter : null, d.NewFolder);
                Step(Ps1FixStep.Record, d.Number, Ps1FixRecord.FileName, ct);
                written.Add((states[i], record));
                if (!states[i].Exists)
                {
                    // Only inside a POPS that is there: a stick taken out is never made again on the computer.
                    if (!Directory.Exists(Path.GetDirectoryName(states[i].Disc.Folder))) throw new DirectoryNotFoundException();
                    Directory.CreateDirectory(states[i].Disc.Folder);
                }
                Ps1CheatsStore.WriteAtomic(states[i].RecordPath, record.ToJson(), makeFolder: false);
            }
            for (var i = 0; i < states.Count; i++)
            {
                var d = plan.Discs[i];
                var folder = states[i].Disc.Folder;
                foreach (var name in d.SetAside)
                {
                    Step(Ps1FixStep.SetAside, d.Number, name, ct);
                    File.Move(Path.Combine(folder, name), Path.Combine(folder, Ps1FixRecord.AsideOf(name)), overwrite: false);
                }
                for (var k = 0; k < plan.Entering.Count; k++)
                {
                    Step(Ps1FixStep.Copy, d.Number, plan.Entering[k].Name, ct);
                    Ps1CheatsStore.WriteAtomic(Path.Combine(folder, plan.Entering[k].Name), bytes[k], _readBack, overwrite: false, makeFolder: false);
                }
                if (d.CheatsChange)
                {
                    Step(Ps1FixStep.Cheats, d.Number, Ps1CheatsStore.FileName, ct);
                    if (d.CheatsAfter is null) File.Delete(states[i].Disc.File);
                    else Ps1CheatsStore.WriteAtomic(states[i].Disc.File, d.CheatsAfter, _readBack, makeFolder: false);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            var left = new List<string>();
            foreach (var (state, record) in Enumerable.Reverse(written))
            {
                try { left.AddRange(UndoDisc(state, record)); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException)
                {
                    left.Add(string.Format(CultureInfo.InvariantCulture, FolderText, Where(state)));
                }
            }
            if (left.Count > 0) throw new StickEditException(string.Format(CultureInfo.InvariantCulture, LeftText, string.Join(" ", left)), e);
            if (e is OperationCanceledException) throw new StickEditException(CanceledText, e);
            throw new StickEditException(FailedText, e);
        }
    }

    /// <summary>
    /// Undoes the fix the program applied, on every disc that has its record. Returns one line per thing that stayed as it
    /// is (changed after the fix). Throws <see cref="StickEditException"/> when there is no record, it is not readable, or
    /// the stick fails midway (then the record stays and Undo can be tried again).
    /// </summary>
    public IReadOnlyList<string> Undo(string root, InstalledGame game)
    {
        var states = Ps1FixPlanner.Read(root, game);
        if (states.FirstOrDefault(s => s.RecordFound && s.Record is null) is { } broken)
            throw new StickEditException(string.Format(CultureInfo.InvariantCulture, Texts.Ps1FixPlan_BadRecordText, Where(broken)));
        if (!states.Any(s => s.Record is not null)) throw new StickEditException(NoRecordText);
        try
        {
            return UndoAll(root, states);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(Directory.Exists(root) ? UndoFailedText : StickGameEdits.StickMissingText, e);
        }
    }

    private List<string> UndoAll(string root, List<Ps1FixDiscState> states)
    {
        var left = new List<string>();
        foreach (var s in states)
            if (s.Record is { } r) left.AddRange(UndoDisc(s, r));
        return left;
    }

    /// <summary>
    /// Puts one folder back as the record says, step by step, each step checking first (so it can run again after a
    /// crash or a failure): a file is deleted only while its SHA-256 is still the one written; a set-aside file comes back
    /// only when its name is free; the <c>CHEATS.TXT</c> goes back only while it is the one written. The record goes last.
    /// </summary>
    private static List<string> UndoDisc(Ps1FixDiscState s, Ps1FixRecord r)
    {
        var folder = s.Disc.Folder;
        var where = Where(s);
        var left = new List<string>();
        foreach (var e in r.Entered)
        {
            var path = Path.Combine(folder, e.Name);
            if (File.Exists(path + ".part")) File.Delete(path + ".part");
            if (!File.Exists(path)) continue;
            // A file of the same name that was to be set aside and is still in its place is the person's: never deleted.
            var now = ReadStick(path);
            var ours = now is not null && Ps1FixPackReader.Sha(now) == e.Sha256;
            if (r.SetAside.Any(a => a.Equals(e.Name, StringComparison.OrdinalIgnoreCase))
                && !File.Exists(Path.Combine(folder, Ps1FixRecord.AsideOf(e.Name))))
            {
                // Equal to the fix's and the person's copy is gone: it may be either one, so it stays and is named.
                if (ours) left.Add(string.Format(CultureInfo.InvariantCulture, KeptText, e.Name, where));
                continue;
            }
            if (ours) File.Delete(path);
            else left.Add(string.Format(CultureInfo.InvariantCulture, FileChangedText, e.Name, where));
        }
        foreach (var name in r.SetAside)
        {
            var aside = Path.Combine(folder, Ps1FixRecord.AsideOf(name));
            if (!File.Exists(aside)) continue;
            var back = Path.Combine(folder, name);
            if (File.Exists(back)) left.Add(string.Format(CultureInfo.InvariantCulture, NotBackText, name, where));
            else File.Move(aside, back, overwrite: false);
        }
        if (!Ps1FixDisc.Same(r.CheatsBefore, r.CheatsAfter))
        {
            var cheats = s.Disc.File;
            var current = File.Exists(cheats) ? File.ReadAllBytes(cheats) : null;
            if (Ps1FixDisc.Same(current, r.CheatsAfter))
            {
                if (r.CheatsBefore is null) File.Delete(cheats);
                else Ps1CheatsStore.WriteAtomic(cheats, r.CheatsBefore, makeFolder: false);
            }
            else if (!Ps1FixDisc.Same(current, r.CheatsBefore)) left.Add(string.Format(CultureInfo.InvariantCulture, CheatsChangedText, where));
        }
        if (File.Exists(s.RecordPath + ".part")) File.Delete(s.RecordPath + ".part");
        if (File.Exists(s.RecordPath)) File.Delete(s.RecordPath);
        if (r.NewFolder && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        return left;
    }

    private void Step(Ps1FixStep step, int disc, string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        before?.Invoke(step, disc, name);
        ct.ThrowIfCancellationRequested();
    }

    private long? Free(string root)
    {
        try
        {
            return freeBytes is not null ? freeBytes(root) : new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string Megabytes(long bytes) =>
        (Math.Ceiling(bytes / (1024.0 * 1024.0) * 10) / 10).ToString("0.#", CultureInfo.CurrentCulture) + " MB";

    private static string Where(Ps1FixDiscState s) => Path.Combine("POPS", s.Stem);
}
