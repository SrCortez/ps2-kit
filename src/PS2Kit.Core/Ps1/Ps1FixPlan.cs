using System.Globalization;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Ps1;

/// <summary>What the fix changes in the folder of one disc.</summary>
/// <param name="Folder">The name of the folder in <c>POPS</c> (the VCD name without <c>.VCD</c>).</param>
/// <param name="SetAside">The <c>PATCH_n</c>/<c>TROJAN_n</c> already there that move out of the way.</param>
/// <param name="CheatsBefore">The <c>CHEATS.TXT</c> now (null: none); with <paramref name="CheatsAfter"/> equal, it does not change.</param>
/// <param name="NewFolder">The folder is not there yet: it is made, and goes again on undo when empty.</param>
public sealed record Ps1FixDisc(string Folder, int Number, IReadOnlyList<string> SetAside, byte[]? CheatsBefore, byte[]? CheatsAfter, bool NewFolder)
{
    public bool CheatsChange => !Same(CheatsBefore, CheatsAfter);

    internal static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
}

/// <summary>
/// What applying a folder of the pack to a game of the stick would do (stage 16): the files that go in (to the folder of
/// every disc), the ones set aside, the lines that enter the <c>CHEATS.TXT</c>, the discs and the warnings. With
/// <paramref name="Refused"/> it cannot be applied.
/// </summary>
/// <param name="CheatsLines">Lines that enter the <c>CHEATS.TXT</c> of some disc.</param>
/// <param name="SoundFrom">The sound mode of the stick that gives way to the pack's (with <paramref name="SoundTo"/>).</param>
/// <param name="Replaces">The fix the program applied before, which is undone first.</param>
/// <param name="Cheats">The cheats file of the pack that is used; null when none.</param>
public sealed record Ps1FixPlan(
    string Name, Ps1FixMatch Match, IReadOnlyList<Ps1FixFile> Entering, IReadOnlyList<Ps1FixDisc> Discs,
    IReadOnlyList<string> CheatsLines, string? SoundFrom, string? SoundTo, IReadOnlyList<string> Warnings, string? Refused,
    string? Replaces, long Bytes, Ps1FixCheats? Cheats)
{
    /// <summary>The same changes (what the person saw): files and their SHA-256, discs, what is set aside, the cheats before and after.</summary>
    internal bool SameChanges(Ps1FixPlan other) =>
        Refused == other.Refused
        && Entering.Select(f => (f.Name, f.Sha256)).SequenceEqual(other.Entering.Select(f => (f.Name, f.Sha256)))
        && Cheats?.Sha256 == other.Cheats?.Sha256
        && Discs.Count == other.Discs.Count
        && Discs.Zip(other.Discs).All(p => p.First.Folder == p.Second.Folder
                                           && p.First.SetAside.SequenceEqual(p.Second.SetAside, StringComparer.OrdinalIgnoreCase)
                                           && Ps1FixDisc.Same(p.First.CheatsBefore, p.Second.CheatsBefore)
                                           && Ps1FixDisc.Same(p.First.CheatsAfter, p.Second.CheatsAfter));
}

/// <summary>The folder of one disc as it is now, for the fix.</summary>
/// <param name="Link">The folder, or a fix file in it, is a link: nothing is written there.</param>
/// <param name="Fixes">The <c>PATCH_n</c>/<c>TROJAN_n</c> in it (names as they are).</param>
/// <param name="Asides">The <c>…antes-da-correcao</c> in it.</param>
/// <param name="RecordFound">There is a record file, read or not.</param>
internal sealed record Ps1FixDiscState(
    Ps1CheatsStore.Disc Disc, bool Exists, bool Link, IReadOnlyList<string> Fixes, IReadOnlyList<string> Asides,
    Ps1CheatsStore.Read? Cheats, bool RecordFound, Ps1FixRecord? Record)
{
    public string Stem => Path.GetFileName(Disc.Folder);
    public string RecordPath => Path.Combine(Disc.Folder, Ps1FixRecord.FileName);
}

/// <summary>Builds the plan from the stick as it is now. Reads the stick (never a .VCD or .VMC) and nothing of the pack.</summary>
internal static class Ps1FixPlanner
{
    private static string LinkText => Texts.Ps1FixPlan_LinkText;
    private static string BadRecordText => Texts.Ps1FixPlan_BadRecordText;
    private static string AsideExistsText => Texts.Ps1FixPlan_AsideExistsText;
    private static string StickTwoModesText => Texts.Ps1FixPlan_StickTwoModesText;
    private static string NothingText => Texts.Ps1FixPlan_NothingText;
    private static string CheatsTooBigText => Texts.Ps1FixPlan_CheatsTooBigText;
    private static string SpeedText => Texts.Ps1FixPlan_SpeedText;
    private static string LeftText => Texts.Ps1FixPlan_LeftText;
    private static string TwoCheatsText => Texts.Ps1FixPlan_TwoCheatsText;
    private static string PackTwoModesText => Texts.Ps1FixPlan_PackTwoModesText;
    private static string ReplacesText => Texts.Ps1FixPlan_ReplacesText;

    /// <summary>The discs of the game on the stick now. Throws <see cref="StickEditException"/> (message ready to show).</summary>
    public static List<Ps1FixDiscState> Read(string root, InstalledGame game)
    {
        Ps1CheatsStore.RequireStick(root);
        var discs = Ps1CheatsStore.Discs(root, game);
        var cheats = Ps1CheatsStore.ReadAll(root, discs);
        var list = new List<Ps1FixDiscState>(discs.Count);
        try
        {
            foreach (var d in discs)
            {
                var dir = new DirectoryInfo(d.Folder);
                if (!dir.Exists)
                {
                    list.Add(new Ps1FixDiscState(d, false, false, [], [], null, false, null));
                    continue;
                }
                var link = (dir.Attributes & FileAttributes.ReparsePoint) != 0;
                var fixes = new List<string>();
                var asides = new List<string>();
                var recordFound = false;
                Ps1FixRecord? record = null;
                if (!link)
                {
                    foreach (var f in dir.EnumerateFiles())
                    {
                        var isFix = Ps1FixRecord.IsFixName(f.Name);
                        var isAside = f.Name.EndsWith(Ps1FixRecord.AsideSuffix, StringComparison.OrdinalIgnoreCase)
                                      && Ps1FixRecord.IsFixName(f.Name[..^Ps1FixRecord.AsideSuffix.Length]);
                        var isRecord = f.Name.Equals(Ps1FixRecord.FileName, StringComparison.OrdinalIgnoreCase);
                        // Any link among the files: a write could follow one (a ".part", the CHEATS.TXT) out of the folder.
                        if ((f.Attributes & FileAttributes.ReparsePoint) != 0) link = true;
                        if (isFix) fixes.Add(f.Name);
                        else if (isAside) asides.Add(f.Name);
                        else if (isRecord)
                        {
                            recordFound = true;
                            record = f.Length <= Ps1FixRecord.MaxBytes ? Ps1FixRecord.Parse(File.ReadAllBytes(f.FullName)) : null;
                        }
                    }
                }
                fixes.Sort(StringComparer.OrdinalIgnoreCase);
                asides.Sort(StringComparer.OrdinalIgnoreCase);
                list.Add(new Ps1FixDiscState(d, true, link, fixes, asides, cheats[d], recordFound, record));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(Directory.Exists(root) ? Texts.Ps1CheatsStore_ReadFailedText : StickGameEdits.StickMissingText, e);
        }
        return list;
    }

    /// <summary>
    /// The plan of <paramref name="match"/> on these discs. When a fix of the program is there, the plan is made on the
    /// folder as it will be once that fix is undone (it goes first).
    /// </summary>
    public static Ps1FixPlan Plan(IReadOnlyList<Ps1FixDiscState> states, Ps1FixMatch match, Ps1Region gameRegion)
    {
        var folder = match.Folder;
        var warnings = new List<string>(match.Warnings);
        string? refused = folder.Refused;
        var replaces = states.Select(s => s.Record?.Name).FirstOrDefault(n => n is not null);
        if (replaces is not null) warnings.Add(string.Format(CultureInfo.InvariantCulture, ReplacesText, replaces));

        // The cheats file of the pack: the nearest level with one that serves this game; two that serve: none.
        Ps1FixCheats? cheats = null;
        foreach (var level in folder.CheatsLevels)
        {
            var serving = level.Where(c => c.Region == Ps1Region.Unknown || (gameRegion != Ps1Region.Unknown && (c.Region & gameRegion) != 0)).ToList();
            if (serving.Count == 0) continue;
            if (serving.Count > 1)
                warnings.Add(string.Format(CultureInfo.InvariantCulture, TwoCheatsText, string.Join(", ", serving.Select(c => c.Name))));
            else if (serving[0].Problem is { } problem) warnings.Add(problem);
            else cheats = serving[0];
            break;
        }
        Ps1Settings? pack = null;
        List<string> packLines = [];
        var packSafe = false;
        if (cheats?.Text is { } text)
        {
            var parsed = Ps1CheatsFile.Parse(text);
            packLines = Ps1CheatsFile.Lines(text).Select(l => l.Trim()).Where(l => l.StartsWith('$')).ToList();
            if (parsed.Sound is null) { warnings.Add(PackTwoModesText); cheats = null; packLines = []; }
            else if (packLines.Count > 0)
            {
                pack = parsed with { Other = string.Join("\n", Ps1CheatsFile.Lines(parsed.Other).Select(l => l.Trim()).Where(l => l.StartsWith('$'))) };
                packSafe = Ps1CheatsFile.HasSafeMode(text, on: true);
            }
            else cheats = null;
        }

        if (folder.Files.Any(f => f.Number is 2 or 3)) warnings.Add(SpeedText);
        if (folder.Left.Count > 0) warnings.Add(string.Format(CultureInfo.InvariantCulture, LeftText, string.Join(", ", folder.Left)));

        var discs = new List<Ps1FixDisc>();
        var lines = new List<string>();
        string? soundFrom = null, soundTo = null;
        foreach (var s in states)
        {
            if (s.Link) refused ??= string.Format(CultureInfo.InvariantCulture, LinkText, Where(s));
            if (s.RecordFound && s.Record is null) refused ??= string.Format(CultureInfo.InvariantCulture, BadRecordText, Where(s));
            var record = s.Record;

            // The folder as it will be once the fix of the program that is there is undone.
            var fixes = s.Fixes.Where(f => record?.Entered.Any(e => e.Name.Equals(f, StringComparison.OrdinalIgnoreCase)) != true).ToList();
            if (record is not null) fixes.AddRange(record.SetAside.Where(a => !fixes.Contains(a, StringComparer.OrdinalIgnoreCase)));
            fixes.Sort(StringComparer.OrdinalIgnoreCase);
            var asides = s.Asides.Where(a => record?.SetAside.Any(x => Ps1FixRecord.AsideOf(x).Equals(a, StringComparison.OrdinalIgnoreCase)) != true).ToList();
            if (asides.Count > 0) refused ??= string.Format(CultureInfo.InvariantCulture, AsideExistsText, asides[0], Where(s));
            var before = s.Cheats?.Bytes;
            Ps1CheatsStore.Read? old = s.Cheats;
            if (record is not null && Ps1FixDisc.Same(before, record.CheatsAfter))
            {
                before = record.CheatsBefore;
                old = before is null ? null : Ps1CheatsStore.Decode(before);
            }

            var after = before;
            if (pack is not null)
            {
                var oldSettings = old is null ? Ps1Settings.Empty : Ps1CheatsFile.Parse(old.Text);
                if (oldSettings.Sound is null) refused ??= string.Format(CultureInfo.InvariantCulture, StickTwoModesText, Where(s));
                else
                {
                    var oldLines = old is null ? [] : Ps1CheatsFile.Lines(old.Text).Select(l => l.Trim()).ToList();
                    var missing = Ps1CheatsFile.Lines(pack.Other).Where(l => !oldLines.Contains(l, StringComparer.OrdinalIgnoreCase)).ToList();
                    var merged = oldSettings with
                    {
                        Sound = pack.Sound is { } m && m != Ps1SoundMode.None ? m : oldSettings.Sound,
                        FixImage = oldSettings.FixImage || pack.FixImage,
                        FixStart = oldSettings.FixStart || pack.FixStart,
                        HdTvFix = oldSettings.HdTvFix || pack.HdTvFix,
                        Smooth = oldSettings.Smooth || pack.Smooth,
                        Other = missing.Count == 0 ? oldSettings.Other
                            : oldSettings.Other.Length == 0 ? string.Join("\n", missing) : oldSettings.Other + "\n" + string.Join("\n", missing),
                    };
                    if (oldSettings.Sound is not Ps1SoundMode.None && merged.Sound != oldSettings.Sound)
                    {
                        soundFrom ??= Ps1CheatsFile.SoundCommand(oldSettings.Sound.Value);
                        soundTo ??= Ps1CheatsFile.SoundCommand(merged.Sound!.Value);
                    }
                    var newText = Ps1CheatsFile.Edit(old?.Text, merged, addSafeMode: packSafe);
                    after = newText.Length == 0 ? null : Ps1CheatsStore.Encode(newText, old);
                    if (after is not null && after.Length > Ps1CheatsFile.MaxBytes)
                        refused ??= string.Format(CultureInfo.InvariantCulture, CheatsTooBigText, Where(s));
                    var was = old is null ? [] : Ps1CheatsFile.Lines(old.Text).ToList();
                    foreach (var l in Ps1CheatsFile.Lines(newText))
                    {
                        var i = was.IndexOf(l);
                        if (i >= 0) was.RemoveAt(i);
                        else if (!lines.Contains(l.Trim(), StringComparer.OrdinalIgnoreCase)) lines.Add(l.Trim());
                    }
                }
            }
            // A fix that brings no file leaves the ones there alone: nothing would take their place.
            discs.Add(new Ps1FixDisc(s.Stem, s.Disc.Number, folder.Files.Count == 0 ? [] : fixes, before, after, !s.Exists || record?.NewFolder == true));
        }

        if (folder.Files.Count == 0 && !discs.Any(d => d.CheatsChange)) refused ??= NothingText;
        long bytes = 0;
        foreach (var d in discs)
            bytes += folder.Files.Sum(f => f.Length) + (d.CheatsChange ? d.CheatsAfter?.Length ?? 0 : 0);
        return new Ps1FixPlan(folder.Name, match, folder.Files, discs, lines, soundFrom, soundTo, warnings, refused, replaces,
            bytes, pack is null ? null : cheats);
    }

    private static string Where(Ps1FixDiscState s) => Path.Combine("POPS", s.Stem);
}
