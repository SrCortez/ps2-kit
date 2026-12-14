using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Themes;

public enum ThemeState
{
    Ready,

    /// <summary>No <c>conf_theme.cfg</c>: the OPL lists it and shows its default look.</summary>
    NoConfig,

    /// <summary>The folder name does not start with <c>thm_</c> in lower case: the OPL does not list it.</summary>
    NotListed,
}

/// <param name="Folder">Full path of the folder inside THM.</param>
public sealed record StickTheme(string Name, string Folder, long Bytes, ThemeState State);

/// <summary>The themes of a stick (<c>THM</c>): list, install and remove. What leaves goes to <see cref="KeptFolder"/>; nothing of the user is deleted.</summary>
public static class StickThemes
{
    public const string ThemesFolder = "THM";
    public const string KeptFolder = "TEMAS-GUARDADOS";

    /// <summary>How many themes the OPL lists, over all its devices (src/themes.c, THM_MAX_FILES).</summary>
    public const int OplLimit = 64;

    /// <summary>The copy in course. Without "thm_", so the OPL never lists half a theme. The only folder deleted here: only this program makes it.</summary>
    internal const string NewFolder = "ps2kit-tema-novo";

    private const string WriteFailText = "Não consegui pôr o tema no pendrive; nada mudou. Feche programas que possam estar usando o pendrive e tente de novo.";
    private const string RemoveFailText = "Não consegui remover o tema. Feche o que estiver usando o pendrive e tente de novo.";

    /// <summary>Every folder of THM except the copy in course, by name; empty without THM.</summary>
    public static IReadOnlyList<StickTheme> Read(string root)
    {
        RequireStick(root);
        var thm = new DirectoryInfo(Path.Combine(root, ThemesFolder));
        if (!thm.Exists) return [];
        return thm.EnumerateDirectories().Where(d => !d.Name.Equals(NewFolder, StringComparison.OrdinalIgnoreCase)).Select(One)
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static StickTheme One(DirectoryInfo dir)
    {
        var hasPrefix = dir.Name.StartsWith(ThemeCandidate.Prefix, StringComparison.OrdinalIgnoreCase);
        long bytes = 0;
        var config = false;
        try
        {
            config = File.Exists(Path.Combine(dir.FullName, ThemePackage.ConfigName));
            bytes = dir.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* one bad folder never hides the others */ }
        var listed = dir.Name.StartsWith(ThemeCandidate.Prefix, StringComparison.Ordinal);
        return new StickTheme(hasPrefix ? dir.Name[ThemeCandidate.Prefix.Length..].Trim() : dir.Name, dir.FullName, bytes,
            !listed ? ThemeState.NotListed : config ? ThemeState.Ready : ThemeState.NoConfig);
    }

    /// <summary>The theme of the stick whose place one with this folder name would take; null when there is none.</summary>
    public static StickTheme? Find(IEnumerable<StickTheme> themes, string folderName) =>
        themes.FirstOrDefault(t => Path.GetFileName(t.Folder).Equals(folderName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Copies to <see cref="NewFolder"/> and only then changes places, so the old theme is always whole somewhere. Cancelling works until
    /// the change of places. With the same theme there and <paramref name="replace"/> false, refuses.
    /// </summary>
    public static void Install(string root, ThemePackage package, ThemeCandidate theme, bool replace, IProgress<double>? progress,
        CancellationToken ct, Func<string, long>? freeBytes = null, DateOnly? today = null)
    {
        RequireStick(root);
        var thm = Path.Combine(root, ThemesFolder);
        if (package.SourceFolder is { } source && (Same(source, thm) || StickGameEdits.Inside(thm, source) is not null))
            throw new StickEditException("Este tema já está neste pendrive.");

        var fresh = Path.Combine(thm, NewFolder);
        try
        {
            var old = Find(Read(root), theme.FolderName);
            if (old is not null && !replace) throw new StickEditException($"O tema {theme.Name} já está no pendrive. Tente de novo e confirme a troca.");
            var needed = package.DeclaredBytes(theme) + CopyPlanner.SpareBytes;
            var free = (freeBytes ?? (r => new DriveInfo(r).AvailableFreeSpace))(root);
            if (free < needed) throw new StickEditException(NoRoomText(needed - free));

            DeleteFresh(fresh);
            package.CopyTo(theme, fresh, progress, ct);
            ct.ThrowIfCancellationRequested();
            ChangePlaces(root, fresh, Path.Combine(thm, theme.FolderName), old, today);
        }
        catch (Exception e)
        {
            TryDeleteFresh(fresh);
            if (e is not (IOException or UnauthorizedAccessException)) throw;
            throw new StickEditException(!Directory.Exists(root) ? StickGameEdits.StickMissingText
                : (uint)e.HResult is 0x80070070 or 0x80070027 ? NoRoomText(package.DeclaredBytes(theme)) : WriteFailText);
        }
    }

    private static void ChangePlaces(string root, string fresh, string target, StickTheme? old, DateOnly? today)
    {
        if (old is null)
        {
            Directory.Move(fresh, target);
            return;
        }
        var kept = MoveAside(root, old.Folder, today);
        try { Directory.Move(fresh, target); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { Directory.Move(kept, old.Folder); }
            catch (Exception back) when (back is IOException or UnauthorizedAccessException)
            {
                throw new StickEditException(Directory.Exists(root)
                    ? $"Não consegui pôr o tema novo no pendrive. O antigo está inteiro em {Path.GetRelativePath(root, kept)}: copie essa pasta de volta para {ThemesFolder}."
                    : StickGameEdits.StickMissingText);
            }
            throw;
        }
    }

    /// <summary>Moves the folder to <see cref="KeptFolder"/>. Returns where, from the root ("TEMAS-GUARDADOS\thm_Azul 2026-12-14").</summary>
    public static string Remove(string root, StickTheme theme, DateOnly? today = null)
    {
        RequireStick(root);
        var dir = new DirectoryInfo(Path.GetFullPath(theme.Folder));
        if (dir.Parent is not { } parent || !Same(parent.FullName, Path.Combine(root, ThemesFolder)) || !dir.Exists
            || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new StickEditException("Este tema não está mais no pendrive. Clique em Atualizar e confira a lista.");
        try { return Path.GetRelativePath(root, MoveAside(root, dir.FullName, today)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(Directory.Exists(root) ? RemoveFailText : StickGameEdits.StickMissingText);
        }
    }

    private static string MoveAside(string root, string folder, DateOnly? today)
    {
        var keep = Directory.CreateDirectory(Path.Combine(root, KeptFolder)).FullName;
        var name = $"{Path.GetFileName(folder)} {today ?? DateOnly.FromDateTime(DateTime.Now):yyyy-MM-dd}";
        var to = Path.Combine(keep, name);
        for (var n = 2; Directory.Exists(to) || File.Exists(to); n++) to = Path.Combine(keep, $"{name} ({n})");
        Directory.Move(folder, to);
        return to;
    }

    private static void DeleteFresh(string fresh)
    {
        if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
    }

    private static void TryDeleteFresh(string fresh)
    {
        try { DeleteFresh(fresh); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* not listed by the OPL; the next install cleans it */ }
    }

    private static bool Same(string a, string b) =>
        Path.GetFullPath(a).TrimEnd('\\', '/').Equals(Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static void RequireStick(string root)
    {
        if (!Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);
    }

    private static string NoRoomText(long missing) =>
        $"O pendrive está sem espaço para este tema. Libere {Math.Max(1, (long)Math.Ceiling(missing / (1024d * 1024)))} MB e tente de novo.";
}
