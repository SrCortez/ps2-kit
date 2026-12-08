using System.Globalization;
using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Client;

/// <summary>Turns the wizard's choices into a plan and counts the space. Pure: reads no disk.</summary>
public static class ClientPlanner
{
    public const long FormatOverheadBytes = 67_108_864;
    public const int ClusterBytes = 32_768;
    public const int NewOplMaxExtents = 64;

    /// <summary>Conservative art size reserved on the stick for each entering game.</summary>
    public const long NewGameArtEstimateBytes = 3L * 1024 * 1024;

    /// <summary>Written once when any PS1 game enters: POPS_IOX.PAK, the exFAT drivers and room to spare.</summary>
    public const long Ps1FixedBytes = 1_200_000;

    /// <summary>Per PS1 game besides its VCDs: two memory cards and the copy of POPSTARTER.ELF that launches it.</summary>
    private const long Ps1PerGameBytes = 2 * 131072 + 167700;

    private static readonly CultureInfo Pt = new("pt-BR");

    public static ProfileId DefaultProfile(TargetFileSystem fs) => fs == TargetFileSystem.Fat32 ? ProfileId.Ps2Fat32 : ProfileId.Ps2ExFat;

    private static bool IsFat32(ProfileId p) => p != ProfileId.Ps2ExFat;

    /// <summary>
    /// Name format of the games after the job: in "Manter alguns" the file system of the chosen profile (the stick is
    /// formatted), in "Somente adicionar" the stick's own file system.
    /// </summary>
    public static IsoNaming NamingOf(ClientChoices c) => c.Mode == ClientMode.KeepSome
        ? (c.Profile ?? DefaultProfile(c.Reading.Stick.FileSystem)) == ProfileId.Ps2ExFat ? IsoNaming.New : IsoNaming.Old
        : GameNaming.For(c.Reading.Stick.FileSystem);

    public static GameStorage TargetStorage(GameStorage now, long sizeBytes, ProfileId profile)
    {
        if (now == GameStorage.Ul) return GameStorage.Ul;
        return IsFat32(profile) && sizeBytes > CopyPlanner.Fat32MaxFileBytes ? GameStorage.Ul : now;
    }

    public static SpaceSummary Space(ClientChoices c) => Compute(c).Space;

    /// <summary>True when the game has the code of a game that stays on the stick.</summary>
    public static bool AlreadyOnStick(ClientChoices c, LibraryGame g) =>
        g.Code is { } code && StayingCodes(c).Contains(code.Value);

    /// <summary>The codes (case-insensitive) of the games that stay on the stick. Computed once, looked up for many library games.</summary>
    public static IReadOnlySet<string> StayingCodes(ClientChoices c) =>
        Compute(c).Planned.Where(p => p.Game.Code is not null).Select(p => p.Game.Code!.Value.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True when a VCD of the game is already in <c>POPS</c> (case-insensitive, with or without <c>D1_</c>). In "Manter alguns" only when the
    /// <c>POPS</c> folder is kept; otherwise the formatting erases it.
    /// </summary>
    public static bool Ps1AlreadyOnStick(ClientChoices c, Ps1Game g)
    {
        if (c.Mode == ClientMode.KeepSome && c.KeptFolders is { } kept
            && !kept.Any(f => string.Equals(f, "POPS", StringComparison.OrdinalIgnoreCase)))
            return false;
        // "Com ou sem D1_": a one-disc game written as D1_<name>, or disc 1 of several written as <name>.
        var onStick = c.Reading.Ps1Vcds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = Ps1Names.FileBase(g.Name);
        return g.Discs.Any(d => onStick.Contains(Ps1Names.VcdFileName(g, d.Number)) || onStick.Contains($"D{d.Number}_{name}.VCD")
            || (d.Number == 1 && onStick.Contains($"{name}.VCD")));
    }

    /// <summary>File system after the job: the chosen profile in "Manter alguns", the stick's own in "Somente adicionar".</summary>
    private static bool Ps1ExFat(ClientChoices c) => c.Mode == ClientMode.KeepSome
        ? (c.Profile ?? DefaultProfile(c.Reading.Stick.FileSystem)) == ProfileId.Ps2ExFat
        : c.Reading.Stick.FileSystem == TargetFileSystem.ExFat;

    public static string? FragmentationWarning(StickReading r, ClientMode mode)
    {
        if (mode != ClientMode.AddOnly) return null;
        int limit = r.Stick.FileSystem switch
        {
            TargetFileSystem.Fat32 => 1,
            TargetFileSystem.ExFat => NewOplMaxExtents,
            _ => int.MaxValue,
        };
        var bad = r.Games.Where(g => r.Extents.TryGetValue(StickExam.KeyOf(g), out var n) && n > limit)
            .Select(g => g.Title).Distinct().ToList();
        if (bad.Count == 0) return null;
        return $"{bad.Count} jogo(s) do pendrive está(ão) gravado(s) em pedaços ({string.Join(", ", bad.Take(3))}{(bad.Count > 3 ? "…" : "")}) "
            + "e o OPL pode travar ou não achar. Para consertar, escolha \"Manter alguns\": o pendrive é formatado e os jogos voltam inteiros.";
    }

    private sealed record Computed(
        List<PlannedGame> Planned, List<InstalledGame> Leaving, List<OplFolder> Folders, List<StrayEntry> KeptStrays,
        List<StrayEntry> DeletedStrays, SpaceSummary Space, ProfileId Profile, long ArtBytes, List<Ps1Game> EnteringPs1);

    private static string NameOf(InstalledGame g) => g.Storage == GameStorage.Ul ? g.Title : Path.GetFileName(g.Path);

    private static long Round(long bytes) => (bytes + ClusterBytes - 1) / ClusterBytes * ClusterBytes;

    /// <summary>Upper bound for a group of files: each one wastes at most a cluster minus one byte.</summary>
    private static long RoundMany(long bytes, int files) => Round(bytes + (long)Math.Max(files, 1) * (ClusterBytes - 1));

    private static bool IsZso(string path) => Path.GetExtension(path).Equals(".zso", StringComparison.OrdinalIgnoreCase);

    private static string FolderOf(GameStorage s) => s == GameStorage.IsoCd ? "CD" : "DVD";

    /// <summary>Same extension as the source, so a .zso stays a .zso.</summary>
    private static string IsoNameFor(GameCode code, string title, string sourcePath, IsoNaming naming)
    {
        var iso = GameFileName.ForIso(code, title, naming);
        return iso[..^".iso".Length] + Path.GetExtension(sourcePath);
    }

    private static string FinalNameFor(InstalledGame g, string title, GameStorage target, IsoNaming naming)
    {
        if (g.Code is not { } code) return NameOf(g);
        return target == GameStorage.Ul ? GameFileName.ForUl(title, code) : IsoNameFor(code, title, g.Path, naming);
    }

    /// <summary>The title a staying game has today: from its file name (a ul game keeps its ul.cfg title).</summary>
    private static string CurrentTitle(InstalledGame g) =>
        g.Storage == GameStorage.Ul ? g.Title : GameTitle.FromFileName(NameOf(g)) ?? g.Title;

    /// <summary>A title typed or accepted by the technician, tidied; null when there is none or nothing is left.</summary>
    private static string? EditedTitle(IReadOnlyDictionary<string, string> titles, string key)
    {
        if (!titles.TryGetValue(key, out var t))
            t = titles.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
        return t is null || GameFileName.SanitizeTitle(t) is not { Length: > 0 } clean ? null : clean;
    }

    /// <summary>
    /// Title, final name and whether a staying game is renamed. Only a fix accepted in step 2 renames on its own; a
    /// declined fix keeps today's exact name. In "Manter alguns" with a change of name format, a game step 2 found
    /// standard (no fix) comes back in the new format. A big ISO that has to become ul gets the ul name.
    /// </summary>
    private static (string Title, string Final, bool Renamed) NameStaying(
        InstalledGame g, string key, GameStorage target, bool accepted, bool adoptFormat, ClientChoices c,
        IReadOnlyDictionary<string, string> proposedTitles, IsoNaming naming)
    {
        var current = NameOf(g);
        string title;
        string final;
        if (accepted)
        {
            title = EditedTitle(c.Titles, key)
                ?? (proposedTitles.TryGetValue(key, out var p) && GameFileName.SanitizeTitle(p) is { Length: > 0 } clean ? clean : CurrentTitle(g));
            final = FinalNameFor(g, title, target, naming);
        }
        else
        {
            title = CurrentTitle(g);
            final = target != g.Storage || adoptFormat ? FinalNameFor(g, title, target, naming) : current;
        }
        bool renamed = target == g.Storage && g.Code is not null && !string.Equals(final, current, StringComparison.Ordinal);
        return (title, final, renamed);
    }

    /// <summary>Title, place and final name of a game from the library.</summary>
    private static (string Title, GameStorage Target, string Final) NameEntering(ClientChoices c, LibraryGame g, ProfileId profile, IsoNaming naming)
    {
        // A title typed in Escolher wins; otherwise the file name, then the database, then the code.
        var title = EditedTitle(c.Titles, g.Path) ?? GameTitle.For(Path.GetFileName(g.Path), g.Code, c.TitleDb);
        var now = g.Media == DiscMedia.CD ? GameStorage.IsoCd : GameStorage.IsoDvd;
        var target = IsZso(g.Path) ? now : TargetStorage(now, g.SizeBytes, profile);
        var final = g.Code is not { } code ? Path.GetFileName(g.Path)
            : target == GameStorage.Ul ? GameFileName.ForUl(title, code) : IsoNameFor(code, title, g.Path, naming);
        return (title, target, final);
    }

    /// <summary>
    /// A staying game that would take the new format only adopts it when the new name is free: not the name of
    /// another staying game (adopting or not), of an entering game or of a kept stray. Otherwise it keeps today's
    /// exact name, which needs no fixing (the technician could not fix it in step 2 anyway). Repeated until stable,
    /// because a game giving up the new name keeps a name that can block another one.
    /// </summary>
    private static void KeepNamesThatWouldClash(
        ClientChoices c, List<(InstalledGame Game, string Key, GameStorage Target, bool Accepted, bool Adopt)> staying,
        bool[] adopts, IReadOnlyDictionary<string, string> proposedTitles, IsoNaming naming, ProfileId profile)
    {
        var fixedPaths = new List<string>();
        foreach (var g in c.NewGames)
        {
            var (_, target, final) = NameEntering(c, g, profile, naming);
            if (target != GameStorage.Ul) fixedPaths.Add(Path.Combine(FolderOf(target), final));
        }
        fixedPaths.AddRange(c.Reading.Exam.Strays.Where(s => c.KeptStrays.Contains(s.RelativePath)).Select(s => s.RelativePath));

        bool changed = true;
        while (changed)
        {
            changed = false;
            var taken = new HashSet<string>(fixedPaths, StringComparer.OrdinalIgnoreCase);
            var wanted = new List<(int Index, string Path)>();
            for (int i = 0; i < staying.Count; i++)
            {
                var (g, key, target, accepted, _) = staying[i];
                if (target == GameStorage.Ul) continue; // ul names live in ul.cfg, not in a folder
                var (_, final, _) = NameStaying(g, key, target, accepted, adopts[i], c, proposedTitles, naming);
                var path = Path.Combine(FolderOf(target), final);
                if (adopts[i]) wanted.Add((i, path)); else taken.Add(path);
            }
            var count = wanted.GroupBy(w => w.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.Count(), StringComparer.OrdinalIgnoreCase);
            foreach (var (i, path) in wanted)
            {
                if (!taken.Contains(path) && count[path] == 1) continue;
                adopts[i] = false;
                changed = true;
            }
        }
    }

    /// <summary>The title with the code at the end, the title cut (never the code) to fit the OPL title limit.</summary>
    private static string SuggestionFor(string title, GameCode code)
    {
        var suffix = $" ({code.Value})";
        int room = GameFileName.IsoTitleMaxBytes - Encoding.UTF8.GetByteCount(suffix);
        var clean = GameFileName.SanitizeTitle(title);
        int bytes = 0, chars = 0;
        // Runes, so a surrogate pair is never split.
        foreach (var rune in clean.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > room) break;
            bytes += rune.Utf8SequenceLength;
            chars += rune.Utf16SequenceLength;
        }
        return GameFileName.SanitizeTitle(clean[..chars].TrimEnd(' ', '.', '-') + suffix);
    }

    private static Computed Compute(ClientChoices c)
    {
        var r = c.Reading;
        var keep = c.Mode == ClientMode.KeepSome;
        // Without a format the file system stays as it is: the chosen profile only matters in "Manter alguns".
        var profile = keep ? c.Profile ?? DefaultProfile(r.Stick.FileSystem) : DefaultProfile(r.Stick.FileSystem);

        var naming = NamingOf(c);
        // The format changes only when "Manter alguns" formats the stick to a file system with another name format.
        bool formatChanges = keep && naming != GameNaming.For(r.Stick.FileSystem);
        var accepted = c.AcceptedRenames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var proposedTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in r.Exam.Names) proposedTitles.TryAdd(f.Key, f.ProposedTitle);

        var chooseable = r.Exam.Duplicates.Where(d => d.CanChoose)
            .ToDictionary(d => d.Code.Value, d => d.Copies.Select(StickExam.KeyOf).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var planned = new List<PlannedGame>();
        var leaving = new List<InstalledGame>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stays = new List<(InstalledGame Game, string Key, GameStorage Target, bool Accepted, bool Adopt)>();
        foreach (var g in r.Games)
        {
            var key = StickExam.KeyOf(g);
            bool leaves = keep && !c.Kept.Contains(key);
            if (!leaves && g.Code is { } code && chooseable.TryGetValue(code.Value, out var copyKeys)
                && c.DuplicateKeep.TryGetValue(code.Value, out var chosen) && copyKeys.Contains(chosen)
                && !string.Equals(chosen, key, StringComparison.OrdinalIgnoreCase))
                leaves = true;
            if (leaves) { leaving.Add(g); continue; }
            if (!seen.Add(key)) continue; // two ul copies of one code are one game

            // A .zso is never split: it would break the compressed data.
            var target = IsZso(g.Path) && g.Storage != GameStorage.Ul ? g.Storage : TargetStorage(g.Storage, g.SizeBytes, profile);
            bool isAccepted = g.Code is not null && accepted.Contains(key);
            // A game step 2 found standard (no fix) follows the new format; a declined fix keeps its name. ul stays ul.
            bool adopt = formatChanges && g.Code is not null && g.Storage != GameStorage.Ul && !proposedTitles.ContainsKey(key);
            stays.Add((g, key, target, isAccepted, adopt));
        }

        var adopts = stays.Select(s => s.Adopt).ToArray();
        if (formatChanges) KeepNamesThatWouldClash(c, stays, adopts, proposedTitles, naming, profile);
        for (int i = 0; i < stays.Count; i++)
        {
            var (g, key, target, isAccepted, _) = stays[i];
            var (title, final, renamed) = NameStaying(g, key, target, isAccepted, adopts[i], c, proposedTitles, naming);
            planned.Add(new PlannedGame(key, g, title, target, final, renamed));
        }

        var folders = r.Exam.OplFolders.Where(f => !keep || c.KeptFolders is null || c.KeptFolders.Contains(f.Name)).ToList();
        var leavingFolders = keep ? r.Exam.OplFolders.Except(folders).ToList() : [];
        List<StrayEntry> keptStrays, deletedStrays;
        if (keep)
        {
            keptStrays = r.Exam.Strays.Where(s => c.KeptStrays.Contains(s.RelativePath)).ToList();
            deletedStrays = r.Exam.Strays.Except(keptStrays).ToList();
        }
        else
        {
            deletedStrays = r.Exam.Strays.Where(s => c.DeletedStrays.Contains(s.RelativePath)).ToList();
            keptStrays = r.Exam.Strays.Except(deletedStrays).ToList();
        }

        long entering = c.NewGames.Sum(g => g.SizeBytes) + c.NewGames.Count * NewGameArtEstimateBytes;
        var enteringPs1 = c.NewPs1Games.Where(g => g.Problem is null && !Ps1AlreadyOnStick(c, g)).ToList();
        entering += enteringPs1.Sum(g => g.SizeBytes + Ps1PerGameBytes + NewGameArtEstimateBytes);
        if (enteringPs1.Count > 0) entering += Ps1FixedBytes;
        var stayCodes = planned.Where(p => p.Game.Code is not null).Select(p => p.Game.Code!.Value.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var artUsed = stayCodes.Where(r.Art.ContainsKey).Select(k => r.Art[k]).ToList();
        long artBytes = artUsed.Sum(a => a.Bytes);
        long artRounded = artUsed.Sum(a => RoundMany(a.Bytes, a.Files));
        long needed = entering + CopyPlanner.SpareBytes;
        long staying, leave, capacity;
        if (keep)
        {
            capacity = r.Stick.TotalBytes - FormatOverheadBytes;
            staying = planned.Sum(p => Round(p.Game.SizeBytes)) + artRounded + folders.Sum(f => RoundMany(f.SizeBytes, f.FileCount)) + keptStrays.Sum(StrayRounded);
            leave = leaving.Sum(g => Round(g.SizeBytes)) + leavingFolders.Sum(f => RoundMany(f.SizeBytes, f.FileCount)) + deletedStrays.Sum(StrayRounded);
            needed += staying;
        }
        else
        {
            capacity = r.Stick.FreeBytes;
            staying = planned.Sum(p => p.Game.SizeBytes) + artBytes + folders.Sum(f => f.SizeBytes) + keptStrays.Sum(s => s.SizeBytes);
            leave = leaving.Sum(g => g.SizeBytes) + deletedStrays.Sum(s => s.SizeBytes);
        }
        var space = new SpaceSummary(capacity, staying, leave, entering, capacity - needed);
        return new Computed(planned, leaving, folders, keptStrays, deletedStrays, space, profile, artBytes, enteringPs1);
    }

    private static long StrayRounded(StrayEntry s) => s.IsFolder ? RoundMany(s.SizeBytes, s.FileCount) : Round(s.SizeBytes);

    /// <param name="Index">Position of an entering game in <see cref="ClientChoices.NewGames"/>; -1 for a staying game.</param>
    private sealed record NameUse(string Folder, string Name, bool Entering, GameCode? Code, int Index = -1);

    private static bool SameCode(GameCode? a, GameCode? b) =>
        a is { } x && b is { } y && string.Equals(x.Value, y.Value, StringComparison.OrdinalIgnoreCase);

    public static ClientPlan Build(ClientChoices c)
    {
        var r = c.Reading;
        var k = Compute(c);
        var problems = new List<string>();
        var warnings = new List<string>();
        bool fat32 = IsFat32(k.Profile);
        const string NoCode = " não tem código e não pode ser partido para FAT32. Desmarque o jogo ou escolha o perfil exFAT.";
        const string KeepNoCode = " não tem código e não pode ir para o backup. Desmarque o jogo (ele será apagado na formatação) ou use Somente adicionar.";
        const string ZsoBig = " é um arquivo .zso e não pode ser partido para FAT32. Desmarque o jogo ou escolha o perfil exFAT.";

        if (!k.Space.Fits)
        {
            double over = Math.Max(0.1, Math.Ceiling(-k.Space.RemainingBytes / (1024.0 * 1024 * 1024) * 10) / 10);
            problems.Add($"Não cabe: passa {over.ToString("0.0", Pt)} GB do espaço. Desmarque jogos ou use um pendrive maior.");
        }

        var uses = new List<NameUse>();
        foreach (var p in k.Planned)
        {
            // "Manter alguns": without a code a game cannot go to the backup, so it would be lost in the formatting.
            if (c.Mode == ClientMode.KeepSome && p.Game.Code is null) problems.Add(NameOf(p.Game) + KeepNoCode);
            else if (p.Target == GameStorage.Ul && p.Game.Code is null) problems.Add(NameOf(p.Game) + NoCode);
            else if (IsZso(p.Game.Path) && fat32 && p.Game.SizeBytes > CopyPlanner.Fat32MaxFileBytes) problems.Add(NameOf(p.Game) + ZsoBig);
            if (p.Target != GameStorage.Ul) uses.Add(new NameUse(FolderOf(p.Target), p.FinalName, false, p.Game.Code));
        }

        var naming = NamingOf(c);
        var names = new List<EnteringName>();
        var targets = new List<GameStorage>();
        var enteringTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < c.NewGames.Count; i++)
        {
            var g = c.NewGames[i];
            var (title, target, final) = NameEntering(c, g, k.Profile, naming);
            enteringTitles[g.Path] = title;
            names.Add(new EnteringName(g, title, final, null));
            targets.Add(target);
            if (IsZso(g.Path) && fat32 && g.SizeBytes > CopyPlanner.Fat32MaxFileBytes) problems.Add(g.Name + ZsoBig);
            if (g.Code is not { } code)
            {
                if (target == GameStorage.Ul) problems.Add(g.Name + NoCode);
                continue;
            }
            if (target != GameStorage.Ul) uses.Add(new NameUse(FolderOf(target), final, true, code, i));
        }

        foreach (var grp in uses.GroupBy(u => Path.Combine(u.Folder, u.Name), StringComparer.OrdinalIgnoreCase))
        {
            var list = grp.ToList();
            bool strayHere = k.KeptStrays.Any(s => string.Equals(s.RelativePath, grp.Key, StringComparison.OrdinalIgnoreCase));
            if (list.Count < 2 && !strayHere) continue;
            var arriving = list.Where(u => u.Entering).ToList();
            if (arriving.Count == 0)
            {
                // Two games that stay (names fixed in step 2): fixed there.
                problems.Add($"Dois jogos ficariam com o nome {list[0].Name}. Edite o nome de um deles no passo Arrumar.");
                continue;
            }
            // Only entering games of the same code: the name cannot be edited for the same game (no rename row), so
            // the way out is to unmark one of them.
            if (!strayHere && list.All(u => u.Entering && SameCode(u.Code, list[0].Code)))
            {
                problems.Add($"{string.Join(" e ", list.Select(u => names[u.Index].Game.Name))} são o mesmo jogo (código {list[0].Code!.Value.Value}) "
                    + "e teriam o mesmo nome. Desmarque um dos dois.");
                continue;
            }
            // Windows keeps one file per name: an entering game cannot take a name in use. When the other game has
            // another code, the code at the end of the title tells the two apart; the same code is the same game.
            foreach (var u in arriving)
            {
                if (!strayHere && !list.Any(o => !ReferenceEquals(o, u) && !SameCode(o.Code, u.Code))) continue;
                var n = names[u.Index];
                names[u.Index] = n with { SuggestedTitle = SuggestionFor(n.Title, u.Code!.Value) };
            }
            var shown = list.FirstOrDefault(u => !u.Entering)?.Name ?? arriving[0].Name;
            problems.Add($"Já existe {shown} neste pendrive. Mude o nome de um dos dois.");
        }

        var coded = names.Where(e => e.Game.Code is not null).ToList();
        var stayingUl = k.Planned.Where(p => p.Target == GameStorage.Ul && p.Game.Code is not null)
            .GroupBy(p => p.Game.Code!.Value.Value, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var e in coded)
        {
            if (stayingUl.TryGetValue(e.Game.Code!.Value.Value, out var ul))
                warnings.Add($"{e.Game.Name} tem o mesmo código de {ul.Title}, que já está no pendrive em formato ul, e só um dos dois pode ser gravado. Desmarque um deles.");
        }
        foreach (var grp in coded.GroupBy(e => e.Game.Code!.Value.Value, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1))
        {
            // ul.cfg keeps one record per code: two split copies of one code cannot both be written.
            var split = grp.Where(e => targets[names.IndexOf(e)] == GameStorage.Ul).ToList();
            if (split.Count > 1)
                problems.Add($"{string.Join(" e ", split.Select(e => e.Game.Name))} são o mesmo jogo (código {grp.Key}) "
                    + "e só um deles pode ser gravado neste pendrive FAT32. Desmarque um dos dois.");
            else
                warnings.Add($"{string.Join(" e ", grp.Select(e => e.Game.Name))} são o mesmo jogo (código {grp.Key}). "
                    + $"{(grp.Count() == 2 ? "Os dois" : "Todos")} ocupam espaço e dividem as mesmas artes no OPL.");
        }

        foreach (var g in c.NewPs1Games.Where(g => g.Problem is not null)) problems.Add(g.Problem!);
        foreach (var grp in c.NewPs1Games.Where(g => g.Problem is null)
                     .GroupBy(g => Ps1Names.VcdFileName(g, 1), StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1))
            problems.Add($"Dois jogos de PS1 escolhidos ficam com o mesmo nome no pendrive: {grp.Key}. Desmarque um deles.");

        if (FragmentationWarning(r, c.Mode) is { } frag) warnings.Add(frag);

        var artToFill = new List<string>();
        if (c.FillArt)
        {
            var stayingKeys = k.Planned.Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            artToFill = r.Exam.Art.Where(a => stayingKeys.Contains(a.Key) && a.Game.Code is not null)
                .Select(a => a.Game.Code!.Value.Value).Distinct().ToList();
        }

        return new ClientPlan(c.Mode, r.Stick, c.Mode == ClientMode.KeepSome ? k.Profile : null,
            k.Planned, k.Leaving, c.NewGames.ToList(), k.Folders, k.KeptStrays, k.DeletedStrays, artToFill,
            new Dictionary<string, ManualArt>(c.ManualArt), k.Space, problems, warnings)
        {
            StayingArtBytes = k.ArtBytes,
            Naming = naming,
            EnteringTitles = enteringTitles,
            EnteringNames = names,
            EnteringPs1 = k.EnteringPs1,
            Ps1ExFat = Ps1ExFat(c),
        };
    }
}
