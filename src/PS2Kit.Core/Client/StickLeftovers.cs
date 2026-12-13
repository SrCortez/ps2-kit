using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Client;

public enum LeftoverKind { Art, Cfg, Cht, Vmc, Ps1Card }

/// <summary>One leftover on the stick. <c>Path</c> is a file (a folder for <see cref="LeftoverKind.Ps1Card"/>).</summary>
public sealed record Leftover(LeftoverKind Kind, string Path, long SizeBytes, bool CheckedByDefault);

/// <summary>Finds and deletes art, configs, cheats and memory cards of games that are no longer on the stick.</summary>
public static class StickLeftovers
{
    private const string FailureSuffix = "Feche programas que possam estar usando o pendrive e tente de novo.";
    private const string NoCodeText = "Não consegui ler o código de alguns jogos do pendrive ({0}). Sem o código eu poderia apagar as capas e configurações deles, então não procurei sobras. Clique em Atualizar e tente de novo.";
    private const string UlCfgText = "Não consegui ler o ul.cfg do pendrive, então não procurei sobras. Clique em Atualizar e tente de novo.";
    private const string WrongPlaceText = "não fica na pasta certa do pendrive, então não mexi nele. Clique em Atualizar e tente de novo.";

    /// <summary>
    /// Reads only. Sorted by kind, then path. Throws <see cref="StickEditException"/> (and finds nothing) when a PS2 game
    /// has no known code or <c>ul.cfg</c> cannot be read: without them a game still on the stick could look like a leftover.
    /// </summary>
    public static IReadOnlyList<Leftover> Find(string root, IReadOnlyList<InstalledGame> games)
    {
        var noCode = games.Where(g => g.Storage != GameStorage.Ps1 && g.Code is not { Value: not null }).Select(g => g.Title).ToList();
        if (noCode.Count > 0)
            throw new StickEditException(string.Format(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), NoCodeText,
                string.Join(", ", noCode.Take(3)) + (noCode.Count > 3 ? " e outros" : "")));
        IReadOnlyList<string> unlisted;
        try
        {
            UlCfgFile.Read(root);
            unlisted = UlCfgFile.FindOrphanParts(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new StickEditException(UlCfgText); }

        var present = new HashSet<string>(
            games.Where(g => g.Storage != GameStorage.Ps1).Select(g => g.Code!.Value.Value),
            StringComparer.OrdinalIgnoreCase);
        // A ul game that lost its ul.cfg record is in no list, but may still be whole: its files stay.
        present.UnionWith(UlCfgFile.CodesOf(unlisted));
        var elfKeys = new HashSet<string>(ElfNames(Path.Combine(root, "APPS")), StringComparer.OrdinalIgnoreCase);
        // A PS1 game whose VCD is on the stick keeps its art even when its launcher is not in APPS.
        foreach (var g in games.Where(g => g.Storage == GameStorage.Ps1)) elfKeys.Add(Ps1OnStick.ArtKey(g));
        var list = new List<Leftover>();

        // ART
        foreach (var f in Files(Path.Combine(root, "ART")))
        {
            if (ArtKeyOf(f) is not { } key) continue;
            if (GameCode.TryParse(key, out var code))
            {
                if (!present.Contains(code.Value)) list.Add(Item(LeftoverKind.Art, f, true));
            }
            else if (key.EndsWith(".ELF", StringComparison.OrdinalIgnoreCase) && !elfKeys.Contains(key))
                list.Add(Item(LeftoverKind.Art, f, true));
        }

        // CFG and CHT
        var keptCfgs = new List<string>();
        foreach (var f in Files(Path.Combine(root, "CFG")))
        {
            if (!Path.GetExtension(f).Equals(".cfg", StringComparison.OrdinalIgnoreCase)) continue;
            if (!GameCode.TryParse(Path.GetFileNameWithoutExtension(f), out var code)) continue;
            if (present.Contains(code.Value)) keptCfgs.Add(f);
            else list.Add(Item(LeftoverKind.Cfg, f, true));
        }
        foreach (var f in Files(Path.Combine(root, "CHT")))
        {
            if (!Path.GetExtension(f).Equals(".cht", StringComparison.OrdinalIgnoreCase)) continue;
            if (GameCode.TryParse(Path.GetFileNameWithoutExtension(f), out var code) && !present.Contains(code.Value))
                list.Add(Item(LeftoverKind.Cht, f, true));
        }

        // VMC
        var cited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cfg in keptCfgs)
            foreach (var line in ReadLines(cfg))
            {
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var k = line[..eq].Trim();
                if (k.Equals("$VMC_0", StringComparison.OrdinalIgnoreCase) || k.Equals("$VMC_1", StringComparison.OrdinalIgnoreCase))
                    cited.Add(line[(eq + 1)..].Trim());
            }
        foreach (var f in Files(Path.Combine(root, "VMC")))
            if (Path.GetExtension(f).Equals(".bin", StringComparison.OrdinalIgnoreCase)
                && !cited.Contains(Path.GetFileNameWithoutExtension(f)))
                list.Add(Item(LeftoverKind.Vmc, f, false));

        // POPS
        var pops = Path.Combine(root, "POPS");
        var vcds = new HashSet<string>(
            Files(pops).Where(f => Path.GetExtension(f).Equals(".vcd", StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileNameWithoutExtension)!,
            StringComparer.OrdinalIgnoreCase);
        foreach (var d in Dirs(pops))
            if (!IsSharedPopsFolder(d) && !vcds.Contains(Path.GetFileName(d)))
                list.Add(new Leftover(LeftoverKind.Ps1Card, d, FolderSize(d), false));

        return list.OrderBy(l => l.Kind).ThenBy(l => l.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Deletes the chosen items. Returns one pt-BR line per failure; when the stick is gone, only <see cref="StickGameEdits.StickMissingText"/>.</summary>
    public static IReadOnlyList<string> Delete(string root, IReadOnlyList<Leftover> chosen)
    {
        if (!Directory.Exists(root)) return [StickGameEdits.StickMissingText];
        var failures = new List<string>();
        foreach (var item in chosen)
        {
            var name = System.IO.Path.GetFileName(item.Path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
            var full = StickGameEdits.Inside(root, item.Path);
            if (full is null || !InKindFolder(root, full, item.Kind) || !NameFits(item.Kind, full))
            {
                failures.Add($"{name}: {WrongPlaceText}");
                continue;
            }
            try
            {
                if (item.Kind == LeftoverKind.Ps1Card)
                {
                    if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
                }
                else if (File.Exists(full)) File.Delete(full);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures.Add($"{name}: não consegui apagar. {FailureSuffix}");
            }
        }
        return failures;
    }

    /// <summary>The key of an art file (<c>KEY_TYPE.png|jpg</c>) when it has a code or launcher shape; null otherwise.</summary>
    private static string? ArtKeyOf(string file)
    {
        var ext = System.IO.Path.GetExtension(file);
        if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)) return null;
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        var us = name.LastIndexOf('_');
        return us > 0 ? name[..us] : null;
    }

    private static bool IsSharedPopsFolder(string dir) =>
        System.IO.Path.GetFileName(dir.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar))
            .StartsWith("__", StringComparison.Ordinal);

    /// <summary>The same name rules <see cref="Find"/> uses, so a stale or forged item is never deleted.</summary>
    private static bool NameFits(LeftoverKind kind, string full)
    {
        var ext = System.IO.Path.GetExtension(full);
        var stem = System.IO.Path.GetFileNameWithoutExtension(full);
        switch (kind)
        {
            case LeftoverKind.Art:
                return ArtKeyOf(full) is { } key
                    && (GameCode.TryParse(key, out _) || key.EndsWith(".ELF", StringComparison.OrdinalIgnoreCase));
            case LeftoverKind.Cfg:
                return ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase) && GameCode.TryParse(stem, out _);
            case LeftoverKind.Cht:
                return ext.Equals(".cht", StringComparison.OrdinalIgnoreCase) && GameCode.TryParse(stem, out _);
            case LeftoverKind.Vmc:
                return ext.Equals(".bin", StringComparison.OrdinalIgnoreCase);
            default:
                return !File.Exists(full) && !IsSharedPopsFolder(full);
        }
    }

    private static bool InKindFolder(string root, string full, LeftoverKind kind)
    {
        var folder = kind switch
        {
            LeftoverKind.Art => "ART",
            LeftoverKind.Cfg => "CFG",
            LeftoverKind.Cht => "CHT",
            LeftoverKind.Vmc => "VMC",
            _ => "POPS",
        };
        var parent = System.IO.Path.GetDirectoryName(full);
        return parent is not null && string.Equals(
            System.IO.Path.GetFullPath(parent).TrimEnd(System.IO.Path.DirectorySeparatorChar),
            System.IO.Path.GetFullPath(System.IO.Path.Combine(root, folder)).TrimEnd(System.IO.Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    private static Leftover Item(LeftoverKind kind, string path, bool isChecked) => new(kind, path, SizeOf(path), isChecked);

    private static long SizeOf(string f)
    {
        try { return new FileInfo(f).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static long FolderSize(string d)
    {
        try { return Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Sum(SizeOf); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static IEnumerable<string> ElfNames(string apps)
    {
        try
        {
            if (!Directory.Exists(apps)) return [];
            return Directory.EnumerateFiles(apps, "*", SearchOption.AllDirectories)
                .Where(f => System.IO.Path.GetExtension(f).Equals(".ELF", StringComparison.OrdinalIgnoreCase))
                .Select(f => System.IO.Path.GetFileName(f)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static List<string> Files(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir).ToList() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static List<string> Dirs(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.EnumerateDirectories(dir).ToList() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static string[] ReadLines(string file)
    {
        try { return File.ReadAllLines(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
