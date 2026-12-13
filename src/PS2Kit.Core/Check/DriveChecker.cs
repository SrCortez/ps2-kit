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
            issues.Add(new(CheckSeverity.Problem, CheckArea.Folders, "Não achei a unidade ou a pasta.",
                "Confira se o pendrive está conectado e escolha a unidade de novo."));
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
                    $"Pendrive em FAT32 com blocos de {v.ClusterBytes / 1024} KB.",
                    "Funciona, mas o recomendado para o OPL é FAT32 com blocos (cluster) de 32 KB: os jogos carregam com menos travadas. " +
                    "Só dá para mudar formatando (tela Formatar), o que apaga o pendrive; copie os jogos antes."));
        }
        else if (fs.Equals("exFAT", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new(CheckSeverity.Tip, CheckArea.FileSystem, "Pendrive em exFAT.",
                "Só o OPL 1.2 ou mais novo lê pendrive em exFAT. Se o seu OPL for mais antigo, nenhum jogo vai aparecer: " +
                "atualize o OPL (tela Aplicativos) ou formate em FAT32 (tela Formatar)."));
        }
        else
        {
            issues.Add(new(CheckSeverity.Problem, CheckArea.FileSystem, $"Pendrive em {(fs.Length == 0 ? "formato desconhecido" : fs)}.",
                "O OPL só lê pendrive e HD externo em FAT32 ou exFAT. Copie os jogos para o computador e formate na tela Formatar."));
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
                issues.Add(new(CheckSeverity.Warning, CheckArea.Folders, $"Pasta \"{name}\" parece ser a {right}.",
                    $"O OPL não olha a pasta \"{name}\". Já existe uma pasta {right}: mova o que estiver em \"{name}\" para ela.", dir));
                continue;
            }
            issues.Add(new(CheckSeverity.Warning, CheckArea.Folders, $"Pasta \"{name}\" deveria se chamar {right}.",
                $"O OPL só procura a pasta {right}; o que está em \"{name}\" não aparece no PS2.", dir,
                new CheckFix(FixKind.MoveFolder, dir, Path.Combine(root, right), $"Renomear a pasta \"{name}\" para {right}")));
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
                    : new CheckFix(FixKind.MoveFolder, sub, target, $"Mover a pasta \"{Rel(root, sub)}\" para a raiz como {up}");
                issues.Add(new(CheckSeverity.Problem, CheckArea.Folders, $"Pasta {up} dentro de \"{Path.GetFileName(dir)}\".",
                    $"O OPL só procura a pasta {up} na raiz do pendrive." + (fix is null ? $" Já existe {up} na raiz: mova os jogos para ela." : ""),
                    sub, fix));
                if (fix is not null) present.Add(up);
            }

        foreach (var f in ExpectedFolders)
        {
            if (present.Contains(f)) continue;
            var why = f switch
            {
                "DVD" => "É onde ficam os jogos de DVD.",
                "CD" => "É onde ficam os jogos de CD.",
                "ART" => "É onde ficam as capas e artes.",
                "CFG" => "É onde o OPL guarda a configuração de cada jogo.",
                "VMC" => "É onde ficam os memory cards virtuais.",
                "CHT" => "É onde ficam os cheats.",
                "THM" => "É onde ficam os temas do OPL.",
                _ => "É onde ficam os aplicativos que o OPL lista.",
            };
            issues.Add(new(CheckSeverity.Tip, CheckArea.Folders, $"Falta a pasta {f}.",
                why + " Não é erro se você não usa isso, mas criar a pasta vazia evita confusão.", null,
                new CheckFix(FixKind.CreateFolder, null, Path.Combine(root, f), $"Criar a pasta {f} vazia")));
        }
    }

    // ---- Games

    private static void CheckGames(string root, CheckOptions o, List<CheckIssue> issues, List<GameSeen> seen)
    {
        var exFat = o.Volume is { } v && v.FileSystem.Equals("exFAT", StringComparison.OrdinalIgnoreCase);
        var fat32OrFolder = o.Volume is null || o.Volume.FileSystem.Equals("FAT32", StringComparison.OrdinalIgnoreCase);

        foreach (var file in SafeFiles(root).Where(IsGameImage))
            CheckOneGame(root, file, "", o, exFat, fat32OrFolder, issues, seen);

        foreach (var folder in new[] { "DVD", "CD" })
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in SafeFiles(dir))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (IsGameImage(file)) { CheckOneGame(root, file, folder, o, exFat, fat32OrFolder, issues, seen); continue; }
                if (DiscImageLike.Contains(ext))
                    issues.Add(new(CheckSeverity.Warning, CheckArea.Games, $"\"{Path.GetFileName(file)}\" não é ISO.",
                        "O OPL só lê .iso (e .zso nas versões novas). Para .bin/.cue use \"Adicionar jogos\" do PS2 Kit, que converte; " +
                        "outros formatos precisam virar ISO antes.", file));
                else if (Archives.Contains(ext))
                    issues.Add(new(CheckSeverity.Warning, CheckArea.Games, $"\"{Path.GetFileName(file)}\" está compactado.",
                        "O OPL não abre arquivos compactados. Extraia no computador e adicione a ISO pelo PS2 Kit; depois apague o compactado.", file));
            }
            foreach (var sub in SafeDirs(dir))
                foreach (var file in SafeFiles(sub, recursive: true).Where(IsGameImage))
                    CheckOneGame(root, file, folder + "\\sub", o, exFat, fat32OrFolder, issues, seen);
        }
    }

    private static bool IsGameImage(string file)
    {
        var ext = Path.GetExtension(file);
        return ext.Equals(".iso", StringComparison.OrdinalIgnoreCase) || ext.Equals(".zso", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="place">"" for the root, "DVD", "CD", or "DVD\sub" / "CD\sub" for a subfolder.</param>
    private static void CheckOneGame(string root, string file, string place, CheckOptions o, bool exFat, bool fat32OrFolder,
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
            issues.Add(new(CheckSeverity.Problem, CheckArea.Games, $"Não consegui ler \"{fileName}\".",
                (readError ?? "") + " Se o arquivo estiver corrompido, copie de novo a partir do original.", file));
        else
            seen.Add(new GameSeen(info.Code.Value, Rel(root, file)));

        // Same rule as DiscInspector (up to 700 MiB is a CD), on the disc size (a .zso counts uncompressed).
        var media = (info?.SizeBytes ?? length) <= o.CdMaxBytes ? DiscMedia.CD : DiscMedia.DVD;
        var rightFolder = media == DiscMedia.CD ? "CD" : "DVD";

        if (fat32OrFolder && length >= o.Fat32LimitBytes)
            issues.Add(new(CheckSeverity.Warning, CheckArea.Games, $"\"{fileName}\" tem 4 GB ou mais.",
                "Arquivo desse tamanho não cabe num pendrive em FAT32. Use um pendrive em exFAT (OPL 1.2 ou mais novo) " +
                "ou ligue \"OPL antigo (partir jogos)\" ao adicionar, que divide o jogo em partes.", file));

        // Where it is.
        var currentName = fileName;
        var nameFix = NameFix(file, info, ext, exFat, out var nameProblem);
        if (place != "DVD" && place != "CD")
        {
            var target = Path.Combine(root, rightFolder, nameFix?.NewName ?? currentName);
            var where = place.Length == 0 ? "na raiz do pendrive" : $"numa subpasta de {place[..place.IndexOf('\\')]}";
            issues.Add(new(CheckSeverity.Problem, CheckArea.Games, $"\"{fileName}\" está {where}.",
                $"O OPL só lista jogos direto dentro das pastas DVD e CD. Pelo tamanho, este é de {media} e vai na pasta {rightFolder}.",
                file, MoveIfFree(file, target, $"Mover \"{fileName}\" para {rightFolder}\\{Path.GetFileName(target)}")));
            return; // the name is fixed together with the move
        }
        if (place != rightFolder)
        {
            var target = Path.Combine(root, rightFolder, nameFix?.NewName ?? currentName);
            issues.Add(new(CheckSeverity.Warning, CheckArea.Games, $"\"{fileName}\" está em {place}, mas é jogo de {media}.",
                $"Jogo de {media} na pasta {place} pode não abrir ou travar no OPL. O lugar certo é a pasta {rightFolder}.",
                file, MoveIfFree(file, target, $"Mover \"{fileName}\" para {rightFolder}\\{Path.GetFileName(target)}")));
            return;
        }
        if (nameFix is not null)
            issues.Add(new(nameProblem!.Value.Severity, CheckArea.Games, nameProblem.Value.Title, nameProblem.Value.Explanation, file,
                MoveIfFree(file, Path.Combine(Path.GetDirectoryName(file)!, nameFix.NewName), $"Renomear \"{fileName}\" para \"{nameFix.NewName}\"")));
        else if (nameProblem is { } p)
            issues.Add(new(p.Severity, CheckArea.Games, p.Title, p.Explanation, file));
    }

    private sealed record NewNameOnly(string NewName);

    /// <summary>The better name for a game file, or null when the name is fine (or cannot be judged).</summary>
    private static NewNameOnly? NameFix(string file, DiscInfo? info, string ext, bool exFat,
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
            if (!m.Success && !exFat)
                problem = (CheckSeverity.Warning, $"\"{fileName}\" não tem o código do jogo no nome.",
                    "Em FAT32 o OPL precisa do nome como SLUS_203.12.Nome.iso. Não consegui ler o código de dentro do arquivo para corrigir.");
            return null;
        }

        var code = info.Code;
        // Plain-named .iso (no CODE. prefix) does not show up in recent OPL betas (OPL issues #1749, #1805, #1812),
        // so an .iso always gets the old CODE.Name.iso form; only a .zso on exFAT keeps the new naming.
        var isIso = ext.Equals(".iso", StringComparison.OrdinalIgnoreCase);
        var naming = m.Success || !exFat || isIso ? IsoNaming.Old : IsoNaming.New;
        var proposed = GameFileName.ForIso(code, title.Length == 0 ? code.Value : title, naming, ext);

        if (nameCode is not null && nameCode != code.Value)
        {
            problem = (CheckSeverity.Problem, $"Código errado no nome de \"{fileName}\".",
                $"O nome diz {nameCode}, mas o disco é {code.Value}. O OPL usa o código do nome para a configuração, as artes e o memory card: " +
                "com o código errado o jogo pode não abrir ou pegar a capa e o save de outro.");
            return new NewNameOnly(proposed);
        }
        if (nameCode is null && exFat && isIso)
        {
            problem = (CheckSeverity.Warning, $"\"{fileName}\" não tem o código do jogo no nome.",
                $"ISO com nome simples não aparece nas betas recentes do OPL (1.2 em diante). Com o nome {code.Value}.Nome.iso " +
                "ela aparece em todas as versões. O código vem de dentro do próprio disco.");
            return new NewNameOnly(proposed);
        }
        if (nameCode is null && !exFat)
        {
            problem = (CheckSeverity.Warning, $"\"{fileName}\" não tem o código do jogo no nome.",
                $"Em FAT32 o OPL antes da 1.2 só lista o jogo com o nome no formato {code.Value}.Nome.iso, " +
                    "e as betas recentes do OPL também não mostram ISO com nome simples.");
            return new NewNameOnly(proposed);
        }
        if (!string.Equals(proposed, fileName, StringComparison.Ordinal) && !string.Equals(proposed, fileName, StringComparison.OrdinalIgnoreCase))
        {
            var tooLong = Encoding.UTF8.GetByteCount(title) > GameFileName.IsoTitleMaxBytes;
            problem = (CheckSeverity.Warning,
                tooLong ? $"Nome longo demais: \"{fileName}\"." : $"Nome com caracteres que o OPL não aceita bem: \"{fileName}\".",
                tooLong
                    ? $"O OPL 0.9 a 1.1 só aceita até {GameFileName.IsoTitleMaxBytes} letras no nome; mais que isso o jogo some da lista ou o nome sai cortado."
                    : "Espaços sobrando, ponto no fim ou símbolos no nome podem fazer o OPL não achar o jogo ou a capa.");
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
        if (File.Exists(cfg))
        {
            var len = SafeLength(cfg);
            if (len % UlEntry.RecordSize != 0)
                issues.Add(new(CheckSeverity.Warning, CheckArea.Ul, "O ul.cfg tem um pedaço sobrando no fim.",
                    "O arquivo dos jogos divididos parece cortado (cópia interrompida?). Os jogos completos continuam aparecendo; " +
                    "se faltar algum, adicione de novo pelo PS2 Kit.", cfg));

            IReadOnlyList<UlEntry> entries;
            try { entries = UlCfgFile.Read(root); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, "Não consegui ler o ul.cfg.",
                    "Feche programas que possam estar usando o pendrive e verifique de novo. " + e.Message, cfg));
                entries = [];
            }
            var records = (int)(len / UlEntry.RecordSize);
            if (records > entries.Count && entries.Count >= 0 && len > 0)
            {
                var bad = records - entries.Count;
                issues.Add(new(CheckSeverity.Problem, CheckArea.Ul,
                    bad == 1 ? "Um registro do ul.cfg está estragado." : $"{bad} registros do ul.cfg estão estragados.",
                    "O OPL não mostra esses jogos. Apague-os pelo OPL Manager ou adicione os jogos de novo pelo PS2 Kit.", cfg));
            }

            foreach (var e in entries)
            {
                seen.Add(new GameSeen(e.Code.Value, $"ul.cfg ({e.Name})"));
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
                    issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, $"\"{e.Name}\" ({e.Code}) está no ul.cfg sem nenhuma parte.",
                        "O registro diz que o jogo tem zero partes; o OPL não consegue abrir. Adicione o jogo de novo.", cfg));
                if (missing.Count > 0)
                    issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, $"Faltam partes de \"{e.Name}\" ({e.Code}).",
                        $"Faltando: parte {string.Join(", ", missing)} de {e.Parts}. O jogo não abre assim. Adicione de novo pelo PS2 Kit " +
                        "(apague o jogo antes, se ele pedir).", cfg));
                if (wrongSize.Count > 0)
                    issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, $"Partes de \"{e.Name}\" ({e.Code}) com tamanho errado.",
                        $"Parte {string.Join(", ", wrongSize)}: tamanho diferente do esperado, sinal de cópia cortada ou arquivo estragado. " +
                        "O jogo pode travar. Apague e adicione de novo pelo PS2 Kit.", cfg));
            }
        }

        var orphans = UnlistedParts(root, out var listLost);
        if (listLost)
            issues.Add(new(CheckSeverity.Problem, CheckArea.Ul, "A lista dos jogos em partes (ul.cfg) sumiu ou está vazia.",
                "Os arquivos dos jogos continuam no pendrive e podem estar inteiros, mas o OPL não mostra nenhum deles. Não apague nada: " +
                "se você tem uma cópia do ul.cfg, coloque-a de volta na raiz do pendrive. Se não tem, mas tem as ISOs, apague pelo " +
                "Windows os arquivos que começam com \"ul.\" e grave os jogos de novo. " +
                "Jogos: " + UlCfgFile.DescribeParts(orphans) + ".", root));
        else if (orphans.Count > 0)
            issues.Add(new(CheckSeverity.Warning, CheckArea.Ul,
                orphans.Count == 1 ? "Uma parte de jogo dividido sem registro no ul.cfg." : $"{orphans.Count} partes de jogo dividido sem registro no ul.cfg.",
                "O OPL não mostra. Pode ser um jogo completo que saiu da lista ou a sobra de uma cópia interrompida. Se você não quer " +
                "mais o jogo ou tem a ISO para gravar de novo, use \"Apagar sobras…\" na tela Jogos. " +
                "Jogos: " + UlCfgFile.DescribeParts(orphans) + ".", root));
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

    // ---- Duplicates

    private static void CheckDuplicates(List<GameSeen> seen, List<CheckIssue> issues)
    {
        foreach (var g in seen.GroupBy(s => s.Code, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal))
            issues.Add(new(CheckSeverity.Warning, CheckArea.Games, $"O jogo {g.Key} aparece {g.Count()} vezes.",
                "Cópias do mesmo jogo dividem a mesma configuração, capa e memory card, e ocupam espaço à toa. Fique com uma: " +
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
                        issues.Add(new(CheckSeverity.Warning, CheckArea.Art, $"Arte com nome fora do padrão: \"{name}\".",
                            $"O OPL só acha a arte com o nome exato {fixedName} (código com _ e ponto, tipo em maiúsculas)." +
                            (free ? "" : " Já existe uma arte com o nome certo; apague esta se for repetida."),
                            file, free ? new CheckFix(FixKind.MoveFile, file, target, $"Renomear \"{name}\" para \"{fixedName}\"") : null));
                        code = fixedCode;
                        type = looseType;
                    }
                    else
                    {
                        issues.Add(new(CheckSeverity.Warning, CheckArea.Art, $"Imagem que o OPL não reconhece: \"{name}\".",
                            "As artes precisam do nome CÓDIGO_TIPO.png, como SLUS_203.12_COV.png. Tipos: " +
                            "COV (capa), COV2 (verso), LAB (lombada), ICO, LGO, SCR, SCR2 e BG. Renomeie ou use \"Escolher artes\".", file));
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
                notShown.Count == 1 ? "Uma arte que o OPL atual não mostra." : $"{notShown.Count} artes que o OPL atual não mostra.",
                "O OPL novo só abre imagem PNG colorida de até 1024 pontos de lado. Corrigir converte para PNG no tamanho certo e guarda as " +
                $"originais em {ArtRepair.FolderName}, no próprio pendrive. " + Names(notShown), dir,
                new CheckFix(FixKind.ConvertArt, dir, keep,
                    (notShown.Count == 1 ? "Converter 1 arte" : $"Converter {notShown.Count} artes") + $" para PNG e guardar as originais em {Rel(root, keep)}", notShown)));
        }
        if (unreadable.Count > 0)
            issues.Add(new(CheckSeverity.Warning, CheckArea.Art,
                unreadable.Count == 1 ? "Uma arte que não consegui ler." : $"{unreadable.Count} artes que não consegui ler.",
                "Arquivo estragado, ou que não é imagem PNG nem JPG. Escolha a arte de novo em \"Escolher artes\". " + Names(unreadable), dir));

        if (orphanArt.Count > 0)
            issues.Add(new(CheckSeverity.Tip, CheckArea.Art,
                orphanArt.Count == 1 ? "Uma arte de jogo que não está no pendrive." : $"{orphanArt.Count} artes de jogos que não estão no pendrive.",
                "Não atrapalham o OPL, só ocupam espaço. Para apagar, use \"Limpar sobras…\" na tela Jogos. " +
                string.Join(", ", orphanArt.Take(5)) + (orphanArt.Count > 5 ? "…" : ""), dir));

        var noCover = seen.Select(s => s.Code).Distinct(StringComparer.OrdinalIgnoreCase).Where(c => !withCover.Contains(c)).Order(StringComparer.Ordinal).ToList();
        if (noCover.Count > 0)
            issues.Add(new(CheckSeverity.Tip, CheckArea.Art,
                noCover.Count == 1 ? $"O jogo {noCover[0]} está sem capa." : $"{noCover.Count} jogos sem capa.",
                "O jogo funciona, só aparece sem imagem no OPL. Use \"Completar artes\" na tela Jogos para baixar. " +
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
