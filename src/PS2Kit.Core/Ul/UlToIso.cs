using System.Globalization;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary>
/// Joins a game in parts into one ISO on the same drive. The ISO is written as <c>.part</c>, read back and compared by MD5
/// with what came out of the parts, and renamed without overwriting; only then does that one record leave ul.cfg and are
/// those parts deleted. Any failure before that leaves the parts, ul.cfg and the folders as they were, with no <c>.part</c>.
/// </summary>
public static class UlToIso
{
    private static CultureInfo PtBr => TextFormat.Culture;

    public static string NoPartsText => Texts.UlToIso_NoPartsText;
    public static string TwoRecordsText => Texts.UlToIso_TwoRecordsText;
    public static string MismatchText => Texts.UlToIso_MismatchText;
    public static string RecordKeptText => Texts.UlToIso_RecordKeptText;
    // The parts left may still be a whole game, which "Apagar sobras…" keeps: the files are named.
    private static string PartsKeptText(UlPartSet set) =>
        TextFormat.With(Texts.UlToIso_PartsKeptText, set.NameCrc, set.Code.Value);
    public static string JoiningStage => Texts.UlToIso_JoiningStage;

    private sealed record Resolved(UlEntry Entry, UlSetInspection Set, string Destination);

    /// <summary>What joining this game needs: <c>ToZso</c> false and <c>IsoBytes</c> the sum of the parts. Reads only.</summary>
    public static StickConversion Plan(DriveTarget target, InstalledGame game, UlLimits? limits = null)
    {
        var problem = Resolve(target, game, limits, out var r);
        long bytes = r?.Set.Set.TotalBytes ?? game.SizeBytes;
        if (problem is not null) return new StickConversion(game, false, bytes, problem, null);
        var needed = bytes + CopyPlanner.SpareBytes;
        return new StickConversion(game, false, bytes, null, target.FreeBytes >= needed ? null
            : TextFormat.With(Texts.UlToIso_Plan, Gb(needed), Gb(target.FreeBytes)));
    }

    /// <summary>The size rule of the file system: null when one file of this size fits.</summary>
    internal static string? WhyNotOn(TargetFileSystem fs, long bytes) =>
        fs == TargetFileSystem.Fat32 && bytes > CopyPlanner.Fat32MaxFileBytes
            ? TextFormat.With(Texts.UlToIso_WhyNotOn, Gb(bytes))
            : null;

    private static string? Resolve(DriveTarget target, InstalledGame game, UlLimits? limits, out Resolved? resolved)
    {
        resolved = null;
        if (game.Storage != GameStorage.Ul || game.Code is not { } code) return NoPartsText;
        var root = target.Root;
        // Joining changes ul.cfg: never on top of a repair that stopped in the middle (it could not be undone after).
        if (UlRepairUndo.HasInterrupted(root)) return UlRepair.InterruptedText;
        IReadOnlyList<UlRawRecord> records;
        IReadOnlyList<UlPartSet> sets;
        try
        {
            records = UlCfgFile.ReadRecords(root, out _);
            sets = UlPartScanner.Scan(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Texts.UlToIso_Resolve;
        }

        var ofCode = records.Where(r => r.Code == code).ToList();
        if (ofCode.Count > 1) return TwoRecordsText;
        var record = ofCode.FirstOrDefault(r => r.Name == game.Title);
        if (record is null) return NoPartsText;
        var entry = UlEntry.FromBytes(record.Bytes);
        var set = sets.FirstOrDefault(s => s.Code == code && s.NameCrc == UsbaCrc32.Compute(entry.Name));
        if (set is null) return NoPartsText;
        var ins = UlSetInspector.Inspect(set, limits);
        if (ins.Problem != UlSetProblem.None || ins.DiscCode is null) return NoPartsText;
        if (entry.Parts != set.Parts.Count)
            return TextFormat.With(Texts.UlToIso_Resolve2, entry.Parts, set.Parts.Count);
        if (WhyNotOn(target.FileSystem, set.TotalBytes) is { } tooBig) return tooBig;

        // The code always goes in the name, on any file system: an ISO named by title only is not listed by the newest OPL.
        var disc = new DiscInfo(ins.DiscCode.Value, ins.Media, set.TotalBytes, true, "");
        var dest = (target with { Naming = IsoNaming.Old }).IsoPath(disc, entry.Name);
        if (File.Exists(dest) || Directory.Exists(dest))
            return TextFormat.With(Texts.UlToIso_Resolve3, Path.GetFileName(dest));
        resolved = new Resolved(entry, ins, dest);
        return null;
    }

    public static Task<ConvertResult> ConvertAsync(DriveTarget target, InstalledGame game, IProgress<CopyProgress>? progress, CancellationToken ct) =>
        ConvertAsync(target, game, progress, ct, null, null, null);

    /// <param name="alterReadBackMd5">Test seam, as in <see cref="StickConverter"/>.</param>
    /// <param name="deleteFile">Test seam for a part that cannot be deleted.</param>
    internal static async Task<ConvertResult> ConvertAsync(DriveTarget target, InstalledGame game, IProgress<CopyProgress>? progress,
        CancellationToken ct, UlLimits? limits, Func<string, string>? alterReadBackMd5, Action<string>? deleteFile)
    {
        var plan = Plan(target, game, limits);
        if ((plan.Problem ?? plan.NoSpace) is { } why) throw new InvalidOperationException(why);
        Resolve(target, game, limits, out var r);
        var (entry, set, dest) = r!;
        var tmp = dest + ".part";
        var dir = Path.GetDirectoryName(dest)!;
        var dirCreated = !Directory.Exists(dir);

        try
        {
            Directory.CreateDirectory(dir);
            string expected;
            await using (var parts = new UlPartsStream(set.Set.Parts))
                expected = await StickConverter.WriteIsoAsync(parts, tmp, progress, ct, stage: JoiningStage);
            ct.ThrowIfCancellationRequested();
            var actual = await StickConverter.Md5OfIsoAsync(tmp, asZso: false, progress, ct);
            if (alterReadBackMd5 is not null) actual = alterReadBackMd5(actual);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(MismatchText);
            ct.ThrowIfCancellationRequested();
            File.Move(tmp, dest, overwrite: false);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ }
            try { if (dirCreated && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch { /* best effort */ }
            throw;
        }

        // The ISO is in place and checked. From here nothing throws: a problem becomes a warning.
        string? warning = null;
        try { UlCfgFile.RemoveRecord(target.Root, entry); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warning = RecordKeptText; }
        if (warning is null)
        {
            var delete = deleteFile ?? File.Delete;
            foreach (var part in set.Set.Parts)
            {
                try { delete(part.Path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warning = PartsKeptText(set.Set); }
            }
        }
        if (target.FileSystem == TargetFileSystem.Fat32 && GameCopier.SafeCountExtents(dest) > 1)
        {
            var fragmented = GameCopier.FragmentedWarningFor(dest);
            warning = warning is null ? fragmented : warning + " " + fragmented;
        }
        return new ConvertResult(dest, warning);
    }

    private static string Gb(long bytes) => (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", PtBr);
}
