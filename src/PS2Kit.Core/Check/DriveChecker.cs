using System.Text;
using System.Text.RegularExpressions;
using PS2Kit.Core.Art;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Check;

/// <summary>
/// Looks at an OPL drive (or a folder laid out like one) and lists what is out of place. Reads only: it never
/// creates, renames, moves or deletes anything. See docs/verificar-pendrive.md.
/// </summary>
public static partial class DriveChecker
{
    /// <summary>The folders OPL uses for PS2 games, art, settings, memory cards, cheats, themes and apps.</summary>
    public static readonly string[] ExpectedFolders = ["DVD", "CD", "ART", "CFG", "VMC", "CHT", "THM", "APPS"];

    /// <summary>Names people often give these folders (upper case) → the name OPL looks for.</summary>
    private static readonly Dictionary<string, string> LookAlikes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ISO"] = "DVD", ["ISOS"] = "DVD", ["JOGOS"] = "DVD", ["GAMES"] = "DVD", ["DVDS"] = "DVD",
        ["CDS"] = "CD",
        ["ARTS"] = "ART", ["CAPAS"] = "ART", ["COVERS"] = "ART", ["ARTWORK"] = "ART",
        ["CONFIG"] = "CFG", ["CFGS"] = "CFG",
        ["VMCS"] = "VMC", ["MEMORYCARD"] = "VMC",
        ["CHEATS"] = "CHT", ["CHTS"] = "CHT",
        ["THEMES"] = "THM", ["TEMAS"] = "THM", ["THEME"] = "THM",
        ["APP"] = "APPS",
    };

    /// <summary>Art suffixes people use for the OPL types.</summary>
    private static readonly Dictionary<string, string> ArtTypeAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["COVER"] = "COV", ["FRONT"] = "COV", ["BACK"] = "COV2", ["ICON"] = "ICO", ["LOGO"] = "LGO",
        ["SPINE"] = "LAB", ["SCR1"] = "SCR", ["SCREEN"] = "SCR", ["BACKGROUND"] = "BG",
    };

    private static readonly string[] DiscImageLike = [".bin", ".cue", ".img", ".nrg", ".mdf", ".mds", ".cso", ".chd"];
    private static readonly string[] Archives = [".zip", ".rar", ".7z"];

    [GeneratedRegex(@"^(?<code>[A-Z]{4}_\d{3}\.\d{2})(?:\.(?<rest>.+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameWithCode();

    [GeneratedRegex(@"^(?<code>[A-Z]{4}_\d{3}\.\d{2})_(?<type>[A-Z0-9]+)\.(jpg|png)$", RegexOptions.CultureInvariant)]
    private static partial Regex ArtExact();

    /// <summary>Close to an art name: dash or no dot in the code, any case, .jpeg, a long type name.</summary>
    [GeneratedRegex(@"^(?<p>[A-Z]{4})[_-]?(?<a>\d{3})\.?(?<b>\d{2})_(?<type>[A-Z0-9]+)\.(?<ext>jpg|jpeg|png)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtLoose();

    /// <summary>The art of a PS1 game is named after its launcher in APPS, not after a code.</summary>
    [GeneratedRegex(@"^.+\.ELF_(COV2|COV|ICO|LAB|LGO|SCR2|SCR|BG)\.(jpg|png)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ps1Art();

    private sealed record GameSeen(string Code, string Where);

    public static CheckReport Check(string root, CheckOptions? options = null)
    {
        var o = options ?? new CheckOptions();
        var issues = new List<CheckIssue>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            issues.Add(new(CheckSeverity.Problem, CheckArea.Folders, Texts.DriveChecker_Check,
                Texts.DriveChecker_Check2));
            return new CheckReport(root, issues, 0);
        }
        root = Path.GetFullPath(root);

        CheckFileSystem(o, issues);
        CheckFolders(root, issues);

        var seen = new List<GameSeen>();
        CheckGames(root, o, issues, seen);
        CheckUl(root, o, issues, seen);
        CheckDuplicates(seen, issues);
        CheckArt(root, o, issues, seen);

        var ordered = issues.OrderBy(i => i.Severity).ThenBy(i => i.Area).ToList();
        return new CheckReport(root, ordered, seen.Count);
    }

    /// <summary>
    /// File system and cluster size of a drive root ("G:\"); null for a plain folder (it has no file system of its own)
    /// or when Windows cannot tell.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static VolumeFacts? ReadVolume(string root)
    {
        var full = Path.GetFullPath(root);
        if (!string.Equals(Path.GetPathRoot(full), full, StringComparison.OrdinalIgnoreCase)) return null;
        return Formatting.DiskDevice.ReadFileSystem(full, out _) is { } fs ? new VolumeFacts(fs.FileSystem, fs.ClusterBytes) : null;
    }

    // ---- File system

    private static void CheckFileSystem(CheckOptions o, List<CheckIssue> issues)
    {
        if (o.Volume is not { } v) return;
        var fs = v.FileSystem.Trim();
        if (fs.Equals("FAT32", StringComparison.OrdinalIgnoreCase))
        {
            if (v.ClusterBytes > 0 && v.ClusterBytes != 32_768)
                issues.Add(new(CheckSeverity.Tip, CheckArea.FileSystem,
                    TextFormat.With(Texts.DriveChecker_CheckFileSystem, v.ClusterBytes / 1024),
                    Texts.DriveChecker_CheckFileSystem2));
        }
        else if (fs.Equals("exFAT", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new(CheckSeverity.Tip, CheckArea.FileSystem, Texts.DriveChecker_CheckFileSystem3,
                Texts.DriveChecker_CheckFileSystem4));
        }
        else
        {
            issues.Add(new(CheckSeverity.Problem, CheckArea.FileSystem, TextFormat.With(Texts.DriveChecker_StickIn, fs.Length == 0 ? Texts.DriveChecker_UnknownFormat : fs),
                Texts.DriveChecker_CheckFileSystem5));
        }
    }

    // ---- Folders

    private static void CheckFolders(string root, List<CheckIssue> issues)
    {
        var dirs = SafeDirs(root);
        var present = new HashSet<string>(dirs.Select(d => Path.GetFileName(d)!), StringComparer.OrdinalIgnoreCase);

        foreach (var dir in dirs)
        {
            var name = Path.GetFileName(dir)!;
            if (!LookAlikes.TryGetValue(name.Trim(), out var right)) continue;
            if (present.Contains(right))
            {
                issues.Add(new(CheckSeverity.Warning, CheckArea.Folders, TextFormat.With(Texts.DriveChecker_CheckFolders, name, right),
                    TextFormat.With(Texts.DriveChecker_CheckFolders2, name, right), dir));
                continue;
            }
            issues.Add(new(CheckSeverity.Warning, CheckArea.Folders, TextFormat.With(Texts.DriveChecker_CheckFolders3, name, right),
                TextFormat.With(Texts.DriveChecker_CheckFolders4, right, name), dir,
                new CheckFix(FixKind.MoveFolder, dir, Path.Combine(root, right), TextFormat.With(Texts.DriveChecker_CheckFix, name, right))));
            present.Add(right); // the fix would create it: do not also suggest creating it empty
        }

        // DVD or CD one level down (PS2\DVD, OPL\CD): OPL only looks at the root.
        foreach (var dir in dirs)
            foreach (var sub in SafeDirs(dir))
            {
                var name = Path.GetFileName(sub)!;
                if (!name.Equals("DVD", StringComparison.OrdinalIgnoreCase) && !name.Equals("CD", StringComparison.OrdinalIgnoreCase)) continue;
                var up = name.ToUpperInvariant();
                var target = Path.Combine(root, up);
                var fix = present.Contains(up) ? null
                    : new CheckFix(FixKind.MoveFolder, sub, target, TextFormat.With(Texts.DriveChecker_CheckFix2, Rel(root, sub), up));
                issues.Add(new(CheckSeverity.Problem, CheckArea.Folders, TextFormat.With(Texts.DriveChecker_CheckFix3, up, Path.GetFileName(dir)),
                    TextFormat.With(Texts.DriveChecker_CheckFix4, up) + (fix is null ? TextFormat.With(Texts.DriveChecker_CheckFix5, up) : ""),
                    sub, fix));
                if (fix is not null) present.Add(up);
            }

        foreach (var f in ExpectedFolders)
        {
            if (present.Contains(f)) continue;
            var why = f switch
            {
                "DVD" => Texts.DriveChecker_CheckFix6,
                "CD" => Texts.DriveChecker_CheckFix7,
                "ART" => Texts.DriveChecker_CheckFix8,
                "CFG" => Texts.DriveChecker_CheckFix9,
                "VMC" => Texts.DriveChecker_CheckFix10,
                "CHT" => Texts.DriveChecker_CheckFix11,
                "THM" => Texts.DriveChecker_CheckFix12,
                _ => Texts.DriveChecker_CheckFix13,
            };
            issues.Add(new(CheckSeverity.Tip, CheckArea.Folders, TextFormat.With(Texts.DriveChecker_CheckFix14, f),
                why + Texts.DriveChecker_CheckFix15, null,
                new CheckFix(FixKind.CreateFolder, null, Path.Combine(root, f), TextFormat.With(Texts.DriveChecker_CheckFix16, f))));
        }
    }

    // ---- Games

    private static void CheckGames(string root, CheckOptions o, List<CheckIssue> issues, List<GameSeen> seen)
    {
        var fat32OrFolder = o.Volume is null || o.Volume.FileSystem.Equals("FAT32", StringComparison.OrdinalIgnoreCase);

        foreach (var file in SafeFiles(root).Where(IsGameImage))
            CheckOneGame(root, file, "", o, fat32OrFolder, issues, seen);

        foreach (var folder in new[] { "DVD", "CD" })
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in SafeFiles(dir))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (IsGameImage(file)) { CheckOneGame(root, file, folder, o, fat32OrFolder, issues, seen); continue; }
                if (DiscImageLike.Contains(ext))
                    issues.Add(new(CheckSeverity.Warning, CheckArea.Games, TextFormat.With(Texts.DriveChecker_CheckGames, Path.GetFileName(file)),
                        Texts.DriveChecker_CheckGames2, file));
                else if (Archives.Contains(ext))
                    issues.Add(new(CheckSeverity.Warning, CheckArea.Games, TextFormat.With(Texts.DriveChecker_CheckGames3, Path.GetFileName(file)),
                        Texts.DriveChecker_CheckGames4, file));
            }
            foreach (var sub in SafeDirs(dir))
                foreach (var file in SafeFiles(sub, recursive: true).Where(IsGameImage))
                    CheckOneGame(root, file, folder + "\\sub", o, fat32OrFolder, issues, seen);
        }
    }

    private static bool IsGameImage(string file)
    {
        var ext = Path.GetExtension(file);
        return ext.Equals(".iso", StringComparison.OrdinalIgnoreCase) || ext.Equals(".zso", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="place">"" for the root, "DVD", "CD", or "DVD\sub" / "CD\sub" for a subfolder.</param>
    private static void CheckOneGame(string root, string file, string place, CheckOptions o, bool fat32OrFolder,
        List<CheckIssue> issues, List<GameSeen> seen)
    {
        var fileName = Path.GetFileName(file);
        var ext = Path.GetExtension(file);
        long length = SafeLength(file);

        DiscInfo? info = null;
        string? readError = null;
        try { info = DiscInspector.Inspect(file); }
        catch (Exception e) when (e is NotPs2GameException or InvalidIsoException or IOException or UnauthorizedAccessException) { readError = e.Message; }

        if (info is null)
            issues.Add(new(CheckSeverity.Problem, CheckArea.Games, TextFormat.With(Texts.DriveChecker_CheckOneGame, fileName),
                (readError ?? "") + Texts.DriveChecker_CheckOneGame2, file));
        else
            seen.Add(new GameSeen(info.Code.Value, Rel(root, file)));

        // Same rule as DiscInspector (up to 700 MiB is a CD), on the disc size (a .zso counts uncompressed).
        var media = (info?.SizeBytes ?? length) <= o.CdMaxBytes ? DiscMedia.CD : DiscMedia.DVD;
        var rightFolder = media == DiscMedia.CD ? "CD" : "DVD";

        if (fat32OrFolder && length >= o.Fat32LimitBytes)
            issues.Add(new(CheckSeverity.Warning, CheckArea.Games, TextFormat.With(Texts.DriveChecker_CheckOneGame3, fileName),
                Texts.DriveChecker_CheckOneGame4, file));

        // Where it is.
        var currentName = fileName;
        var nameFix = NameFix(file, info, ext, out var nameProblem);
        if (place != "DVD" && place != "CD")
        {
            var target = Path.Combine(root, rightFolder, nameFix?.NewName ?? currentName);
            var where = place.Length == 0 ? Texts.DriveChecker_CheckOneGame5 : TextFormat.With(Texts.DriveChecker_CheckOneGame6, place[..place.IndexOf('\\')]);
            issues.Add(new(CheckSeverity.Problem, CheckArea.Games, TextFormat.With(Texts.DriveChecker_GameIsWhere, fileName, where),
                TextFormat.With(Texts.DriveChecker_CheckOneGame7, media, rightFolder),
                file, MoveIfFree(file, target, TextFormat.With(Texts.DriveChecker_MoveTo, fileName, rightFolder, Path.GetFileName(target)))));
            return; // the name is fixed together with the move
        }
        if (place != rightFolder)
        {
            var target = Path.Combine(root, rightFolder, nameFix?.NewName ?? currentName);
            issues.Add(new(CheckSeverity.Warning, CheckArea.Games, TextFormat.With(Texts.DriveChecker_CheckOneGame8, fileName, place, media),
                TextFormat.With(Texts.DriveChecker_CheckOneGame9, media, place, rightFolder),
                file, MoveIfFree(file, target, TextFormat.With(Texts.DriveChecker_MoveTo, fileName, rightFolder, Path.GetFileName(target)))));
            return;
        }
        if (nameFix is not null)
            issues.Add(new(nameProblem!.Value.Severity, CheckArea.Games, nameProblem.Value.Title, nameProblem.Value.Explanation, file,
                MoveIfFree(file, Path.Combine(Path.GetDirectoryName(file)!, nameFix.NewName), TextFormat.With(Texts.DriveChecker_RenameTo, fileName, nameFix.NewName))));
        else if (nameProblem is { } p)
            issues.Add(new(p.Severity, CheckArea.Games, p.Title, p.Explanation, file));
    }

    private sealed record NewNameOnly(string NewName);

    /// <summary>The better name for a game file, or null when the name is fine (or cannot be judged).</summary>
    private static NewNameOnly? NameFix(string file, DiscInfo? info, string ext,
        out (CheckSeverity Severity, string Title, string Explanation)? problem)
    {
        problem = null;
        var fileName = Path.GetFileName(file);
        var stem = Path.GetFileNameWithoutExtension(file);
        var m = NameWithCode().Match(stem);
        string? nameCode = m.Success ? m.Groups["code"].Value.ToUpperInvariant() : null;
        var title = m.Success ? (m.Groups["rest"].Success ? m.Groups["rest"].Value : "") : stem;

        if (info is null)
        {
            if (!m.Success)
                problem = (CheckSeverity.Warning, TextFormat.With(Texts.DriveChecker_NameFix, fileName),
                    Texts.DriveChecker_NameFix2);
            return null;
        }

        var code = info.Code;
        // A plain-named .iso or .zso (no CODE. prefix) does not show up in recent OPL betas (OPL issues #1749, #1805, #1812).
        var proposed = GameFileName.ForIso(code, title.Length == 0 ? code.Value : title, GameNaming.Default, ext);

        if (nameCode is not null && nameCode != code.Value)
        {
            problem = (CheckSeverity.Problem, TextFormat.With(Texts.DriveChecker_NameFix3, fileName),
                TextFormat.With(Texts.DriveChecker_NameFix4, nameCode, code.Value));
            return new NewNameOnly(proposed);
        }
        if (nameCode is null)
        {
            problem = (CheckSeverity.Warning, TextFormat.With(Texts.DriveChecker_NameFix, fileName),
                TextFormat.With(Texts.DriveChecker_NameFix5, code.Value, ext));
            return new NewNameOnly(proposed);
        }
        if (!string.Equals(proposed, fileName, StringComparison.Ordinal) && !string.Equals(proposed, fileName, StringComparison.OrdinalIgnoreCase))
        {
            var tooLong = Encoding.UTF8.GetByteCount(title) > GameFileName.IsoTitleMaxBytes;
            problem = (CheckSeverity.Warning,
                tooLong ? TextFormat.With(Texts.DriveChecker_NameTooLong, fileName) : TextFormat.With(Texts.DriveChecker_NameFix6, fileName),
                tooLong
                    ? TextFormat.With(Texts.DriveChecker_NameFix7, GameFileName.IsoTitleMaxBytes)
                    : Texts.DriveChecker_NameFix8);
            return new NewNameOnly(proposed);
        }
        return null;
    }

    private static CheckFix? MoveIfFree(string source, string target, string description) =>
        File.Exists(target) || Directory.Exists(target) ? null : new CheckFix(FixKind.MoveFile, source, target, description);

    // ---- ul.cfg

    private static void CheckUl(string root, CheckOptions o, List<CheckIssue> issues, List<GameSeen> seen)
    {
        var cfg = Path.Combine(root, UlCfgFile.FileName);
        UlRepairPlan? plan = null;
        try { plan = UlRepair.Examine(root, titles: null, new UlLimits(o.UlPartBytes, o.CdMaxBytes)); }
        catch (Client.StickEditException)
        {
            issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, Texts.DriveChecker_CheckUl,
                Texts.DriveChecker_CheckUl2, cfg));
            return;
        }
        var repair = plan.HasWork ? new CheckFix(FixKind.RepairUl, null, cfg, Texts.DriveChecker_CheckUl3) : null;
        if (plan.Interrupted)
        {
            // The only way out: Corrigir, Recuperar jogos and Apagar sobras refuse until it is undone, so nothing else is said.
            issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, Texts.DriveChecker_CheckUl4,
                Texts.DriveChecker_CheckUl5, cfg));
            foreach (var r in plan.Records)
                if (r.Code is { } c) seen.Add(new GameSeen(c.Value, $"ul.cfg ({r.Name})"));
            return;
        }

        var rowOf = plan.Rows.Where(r => r.RecordIndex is not null).ToDictionary(r => r.RecordIndex!.Value);
        var fixOf = (UlRepairRow r) => r.CanChoose ? repair : null;

        // Records: the repair line wins; a record whose parts it could not judge keeps the findings by its own count.
        var broken = plan.Rows.Where(r => r.Kind == UlFixKind.DropBroken || r.Kind == UlFixKind.None && r.RecordIndex is not null && r.Code is null).ToList();
        if (broken.Count > 0)
            issues.Add(new(CheckSeverity.Problem, CheckArea.Ul,
                broken.Count == 1 ? Texts.DriveChecker_CheckUl6 : TextFormat.With(Texts.DriveChecker_CheckUl7, broken.Count),
                broken.Any(r => r.CanChoose)
                    ? Texts.DriveChecker_CheckUl8
                    : string.Join(" ", broken.Select(r => r.Blocked)), cfg, broken.Any(r => r.CanChoose) ? repair : null));
        if (plan.TrailingBytes > 0)
            issues.Add(new(CheckSeverity.Warning, CheckArea.Ul, Texts.DriveChecker_CheckUl9,
                Texts.DriveChecker_CheckUl10, cfg, repair));

        var exFat = o.Volume?.FileSystem.Trim().Equals("exFAT", StringComparison.OrdinalIgnoreCase) == true;
        foreach (var r in plan.Records)
        {
            if (r.Code is not { } code) continue;
            UlEntry? e = null;
            try { e = UlEntry.FromBytes(r.Bytes); } catch (ArgumentException) { }
            if (e is null) continue;
            rowOf.TryGetValue(r.Index, out var row);
            if (row is not { Kind: UlFixKind.DropRepeated }) seen.Add(new GameSeen(code.Value, $"ul.cfg ({e.Name})"));
            var name = e.Name;
            switch (row?.Kind)
            {
                case UlFixKind.DropNoParts:
                    issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl11, name, code),
                        Texts.DriveChecker_CheckUl12, cfg, fixOf(row)));
                    continue;
                case UlFixKind.DropRepeated:
                    continue;   // said once, below
                case UlFixKind.None when row.Set is null && row.Blocked is { } why:
                    issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl13, name, code), why, cfg));
                    continue;
                case UlFixKind.MatchName:
                    issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl14, name),
                        Texts.DriveChecker_CheckUl15, cfg, fixOf(row)));
                    continue;
                case UlFixKind.FixRecord:
                    if (row.NewParts is { } n)
                        issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl16, name, code, r.Parts, n),
                            Texts.DriveChecker_CheckUl17, cfg, fixOf(row)));
                    if (row.NewMedia is { } m)
                    {
                        var tip = r.Media == (byte)DiscMedia.DVD && m == DiscMedia.CD;
                        issues.Add(new(tip ? CheckSeverity.Tip : CheckSeverity.Warning, CheckArea.Ul,
                            TextFormat.With(Texts.DriveChecker_CheckUl18, name, code, MediaName(r.Media), m),
                            tip ? Texts.DriveChecker_CheckUl19
                                : Texts.DriveChecker_CheckUl20, cfg, fixOf(row)));
                    }
                    continue;
            }

            // The parts by the record's own count (the texts of before).
            var missing = new List<int>();
            var wrongSize = new List<int>();
            for (int i = 0; i < e.Parts; i++)
            {
                var part = Path.Combine(root, e.PartFileName(i));
                if (!File.Exists(part)) { missing.Add(i + 1); continue; }
                var size = SafeLength(part);
                var last = i == e.Parts - 1;
                if (last ? size <= 0 || size > o.UlPartBytes : size != o.UlPartBytes) wrongSize.Add(i + 1);
            }
            if (e.Parts == 0)
                issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl21, e.Name, e.Code),
                    Texts.DriveChecker_CheckUl22, cfg));
            if (missing.Count > 0)
                issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl23, e.Name, e.Code),
                    TextFormat.With(Texts.DriveChecker_CheckUl24, string.Join(", ", missing), e.Parts), cfg));
            if (wrongSize.Count > 0)
                issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl25, e.Name, e.Code),
                    TextFormat.With(Texts.DriveChecker_CheckUl26, string.Join(", ", wrongSize)), cfg));
            if (e.Parts == 0 || missing.Count > 0 || wrongSize.Count > 0) continue;

            if (row is { Kind: UlFixKind.None, Set: { } ins })
            {
                if (ins.Problem == UlSetProblem.MissingEnd)
                    issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl27, name, code),
                        Texts.DriveChecker_CheckUl28, cfg));
                else
                    issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl29, name, code), row.Blocked ?? "", cfg));
                continue;
            }
            if (row is null && exFat)
                issues.Add(new(CheckSeverity.Tip, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckUl30, name),
                    Texts.DriveChecker_CheckUl31, cfg,
                    new CheckFix(FixKind.UlToIso, null, cfg, TextFormat.With(Texts.DriveChecker_CheckFix17, name), Code: code)));
        }
        foreach (var g in plan.Rows.Where(r => r.Kind == UlFixKind.DropRepeated).GroupBy(r => (r.Title, r.Code)))
            issues.Add(new(CheckSeverity.Warning, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckFix18, g.Key.Title, g.Key.Code, g.Count() + 1),
                Texts.DriveChecker_CheckFix19, cfg, fixOf(g.First())));

        // Parts without a record.
        var listLost = plan.Records.All(r => r.Code is null) && plan.Sets.Count > 0;
        var loose = plan.Rows.Where(r => r.RecordIndex is null).ToList();
        if (listLost)
        {
            var parts = plan.Sets.SelectMany(s => s.Parts).Select(p => p.Path).ToList();
            issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, Texts.DriveChecker_CheckFix20,
                Texts.DriveChecker_CheckFix21 + UlCfgFile.DescribeParts(parts) + ".", root, repair));
        }
        foreach (var r in loose)
        {
            if (r.Kind == UlFixKind.Add && r.CanChoose)
            {
                issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckFix22, r.Name?.Text ?? r.Code?.Value),
                    Texts.DriveChecker_CheckFix23, root, repair));
                continue;
            }
            if (listLost) continue;   // named in the finding above
            var code = r.Set?.Set.Code.Value ?? r.Code?.Value ?? "";
            issues.Add(new(CheckSeverity.Warning, CheckArea.Ul, TextFormat.With(Texts.DriveChecker_CheckFix24, code),
                r.Set?.Problem is { } p && p != UlSetProblem.None
                    ? Texts.DriveChecker_CheckFix25 + r.Blocked
                    : r.Blocked ?? "", root));
        }
    }

    /// <summary>ul parts without a ul.cfg record; none when ul.cfg cannot be read.</summary>
    private static IReadOnlyList<string> UnlistedParts(string root, out bool listLost)
    {
        listLost = false;
        try
        {
            var parts = UlCfgFile.FindOrphanParts(root);
            listLost = UlCfgFile.IsListLost(root);
            return parts;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static string MediaName(byte media) => media switch
    {
        (byte)DiscMedia.CD => "CD",
        (byte)DiscMedia.DVD => "DVD",
        _ => Texts.DriveChecker_MediaName,
    };

    // ---- Duplicates

    private static void CheckDuplicates(List<GameSeen> seen, List<CheckIssue> issues)
    {
        foreach (var g in seen.GroupBy(s => s.Code, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal))
            issues.Add(new(CheckSeverity.Warning, CheckArea.Games, TextFormat.With(Texts.DriveChecker_CheckDuplicates, g.Key, g.Count()),
                Texts.DriveChecker_CheckDuplicates2 +
                string.Join("; ", g.Select(x => x.Where)) + "."));
    }

    // ---- Art

    private static string Names(List<string> files) =>
        string.Join(", ", files.Take(5).Select(Path.GetFileName)) + (files.Count > 5 ? "…" : "");

    /// <summary>Puts the art in the list of what OPL does not show or of what cannot be read; in neither when it is fine.</summary>
    private static void Judge(string file, List<string> notShown, List<string> unreadable)
    {
        ImageHeader? header = null;
        try { header = ImageHeader.TryRead(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* counted as not readable */ }
        if (header is null) unreadable.Add(file);
        else if (!ArtStandard.OplShows(header) || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) notShown.Add(file);
    }

    private static void CheckArt(string root, CheckOptions o, List<CheckIssue> issues, List<GameSeen> seen)
    {
        var dir = Path.Combine(root, "ART");
        var codes = new HashSet<string>(seen.Select(s => s.Code), StringComparer.OrdinalIgnoreCase);
        codes.UnionWith(UlCfgFile.CodesOf(UnlistedParts(root, out _)));   // out of ul.cfg, but maybe a whole game
        var withCover = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orphanArt = new List<string>();
        var notShown = new List<string>();
        var unreadable = new List<string>();
        var types = Enum.GetNames<ArtType>();

        if (Directory.Exists(dir))
        {
            var files = SafeFiles(dir);
            var names = new HashSet<string>(files.Select(f => Path.GetFileName(f)!), StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var name = Path.GetFileName(file)!;
                var ext = Path.GetExtension(name).ToLowerInvariant();
                if (ext is not (".jpg" or ".jpeg" or ".png")) continue;

                if (Ps1Art().IsMatch(name))
                {
                    Judge(file, notShown, unreadable);
                    continue;
                }
                var exact = ArtExact().Match(name);
                string? code = null, type = null;
                if (exact.Success && types.Contains(exact.Groups["type"].Value))
                {
                    code = exact.Groups["code"].Value;
                    type = exact.Groups["type"].Value;
                    Judge(file, notShown, unreadable);
                }
                else
                {
                    var loose = ArtLoose().Match(name);
                    var looseType = loose.Success ? loose.Groups["type"].Value.ToUpperInvariant() : null;
                    if (looseType is not null && ArtTypeAliases.TryGetValue(looseType, out var alias)) looseType = alias;
                    if (loose.Success && types.Contains(looseType))
                    {
                        var fixedCode = $"{loose.Groups["p"].Value.ToUpperInvariant()}_{loose.Groups["a"].Value}.{loose.Groups["b"].Value}";
                        var fixedExt = loose.Groups["ext"].Value.ToLowerInvariant() == "png" ? ".png" : ".jpg";
                        var fixedName = $"{fixedCode}_{looseType}{fixedExt}";
                        var target = Path.Combine(dir, fixedName);
                        var caseOnly = string.Equals(fixedName, name, StringComparison.OrdinalIgnoreCase);
                        var free = caseOnly || !names.Contains(fixedName);
                        issues.Add(new(CheckSeverity.Warning, CheckArea.Art, TextFormat.With(Texts.DriveChecker_CheckArt, name),
                            TextFormat.With(Texts.DriveChecker_CheckArt2, fixedName) +
                            (free ? "" : Texts.DriveChecker_CheckArt3),
                            file, free ? new CheckFix(FixKind.MoveFile, file, target, TextFormat.With(Texts.DriveChecker_RenameTo, name, fixedName)) : null));
                        code = fixedCode;
                        type = looseType;
                    }
                    else
                    {
                        issues.Add(new(CheckSeverity.Warning, CheckArea.Art, TextFormat.With(Texts.DriveChecker_CheckArt4, name),
                            Texts.DriveChecker_CheckArt5, file));
                        continue;
                    }
                }
                if (type == "COV") withCover.Add(code!);
                if (!codes.Contains(code!)) orphanArt.Add(name);
            }
        }

        if (notShown.Count > 0)
        {
            var keep = Path.Combine(root, ArtRepair.FolderName,
                (o.Today ?? DateOnly.FromDateTime(DateTime.Now)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            issues.Add(new(CheckSeverity.Warning, CheckArea.Art,
                notShown.Count == 1 ? Texts.DriveChecker_CheckArt6 : TextFormat.With(Texts.DriveChecker_CheckArt7, notShown.Count),
                TextFormat.With(Texts.DriveChecker_CheckArt8, ArtRepair.FolderName) + Names(notShown), dir,
                new CheckFix(FixKind.ConvertArt, dir, keep,
                    (notShown.Count == 1 ? Texts.DriveChecker_ConvertOneArt : TextFormat.With(Texts.DriveChecker_ConvertArts, notShown.Count)) + TextFormat.With(Texts.DriveChecker_CheckFix26, Rel(root, keep)), notShown)));
        }
        if (unreadable.Count > 0)
            issues.Add(new(CheckSeverity.Warning, CheckArea.Art,
                unreadable.Count == 1 ? Texts.DriveChecker_CheckFix27 : TextFormat.With(Texts.DriveChecker_CheckFix28, unreadable.Count),
                Texts.DriveChecker_CheckFix29 + Names(unreadable), dir));

        if (orphanArt.Count > 0)
            issues.Add(new(CheckSeverity.Tip, CheckArea.Art,
                orphanArt.Count == 1 ? Texts.DriveChecker_CheckFix30 : TextFormat.With(Texts.DriveChecker_CheckFix31, orphanArt.Count),
                Texts.DriveChecker_CheckFix32 +
                string.Join(", ", orphanArt.Take(5)) + (orphanArt.Count > 5 ? "…" : ""), dir));

        var noCover = seen.Select(s => s.Code).Distinct(StringComparer.OrdinalIgnoreCase).Where(c => !withCover.Contains(c)).Order(StringComparer.Ordinal).ToList();
        if (noCover.Count > 0)
            issues.Add(new(CheckSeverity.Tip, CheckArea.Art,
                noCover.Count == 1 ? TextFormat.With(Texts.DriveChecker_CheckFix33, noCover[0]) : TextFormat.With(Texts.DriveChecker_CheckFix34, noCover.Count),
                Texts.DriveChecker_CheckFix35 +
                (noCover.Count > 1 ? string.Join(", ", noCover.Take(8)) + (noCover.Count > 8 ? "…" : "") : "")));
    }

    // ---- Helpers

    internal static string Rel(string root, string path) => Path.GetRelativePath(root, path);

    private static List<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).Order(StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static List<string> SafeFiles(string dir, bool recursive = false)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
}
