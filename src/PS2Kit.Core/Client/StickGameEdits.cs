using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Sharing;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Client;

/// <summary>A refusal whose message is shown to the user as it is.</summary>
/// <param name="inner">The error behind it, kept only for the error log; its text is never shown.</param>
public sealed class StickEditException(string message, Exception? inner) : Exception(message, inner)
{
    public StickEditException(string message) : this(message, null) { }
}

/// <summary>
/// What <see cref="StickGameEdits.Delete"/> will remove. <c>KeptFolder</c> (the PS1 memory card folder) is never deleted.
/// <c>ExtrasKept</c>: the PS2 game leaves its settings, cheats or virtual memory card behind (they go by the code of the game
/// and only "Limpar sobras" removes them), so the question can say so.
/// </summary>
public sealed record DeletePlan(InstalledGame Game, IReadOnlyList<string> Files, IReadOnlyList<string> Folders,
    IReadOnlyList<string> ArtFiles, string? KeptFolder, bool ExtrasKept = false);

/// <summary>
/// Renames and deletes one game on the stick. Every path is checked with <see cref="Inside"/> right before it is
/// written or deleted; a path outside the stick is refused and never touched.
/// </summary>
public static class StickGameEdits
{
    public static string MissingGameText => Texts.StickGameEdits_MissingGameText;
    internal static string BadUlNameText => Texts.StickGameEdits_BadUlNameText;
    internal static string NameTakenText => Texts.StickGameEdits_NameTakenText;
    internal static string OutsideText => Texts.StickGameEdits_OutsideText;
    internal static string BadNameText => Texts.StickGameEdits_BadNameText;
    internal static string Ps1RenameText => Texts.StickGameEdits_Ps1RenameText;
    internal static string NoCodeText => Texts.StickGameEdits_NoCodeText;
    /// <summary>The only line <see cref="Delete"/> returns when the stick is no longer there.</summary>
    public static string StickMissingText => Texts.StickGameEdits_StickMissingText;
    private static string FailureSuffix => Texts.StickGameEdits_FailureSuffix;

    /// <summary>Full path of <paramref name="path"/> when it is strictly inside <paramref name="root"/> (never the root itself); null otherwise.</summary>
    public static string? Inside(string root, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            return full.StartsWith(r, StringComparison.OrdinalIgnoreCase) && full.Length > r.Length ? full : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public static bool IsPlainName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name is not ("." or "..") && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    /// <summary>Renames in the same folder; never overwrites another file. Already renamed (a resume) is fine.</summary>
    /// <param name="files">The door of the target; a plain rename when null (a pendrive).</param>
    public static void RenameIso(string path, string finalName, ITargetFiles? files = null)
    {
        var dest = Path.Combine(Path.GetDirectoryName(path)!, finalName);
        if (string.Equals(path, dest, StringComparison.Ordinal)) return;
        bool sameFile = string.Equals(path, dest, StringComparison.OrdinalIgnoreCase);   // only the letter case changes
        if (!File.Exists(path))
        {
            if (File.Exists(dest)) return;
            throw new FileNotFoundException(Texts.StickGameEdits_RenameIso, path);
        }
        if (!sameFile && File.Exists(dest))
            throw new IOException(TextFormat.With(Texts.StickGameEdits_RenameIso2, finalName));
        (files ?? PermanentFiles.Instance).Move(path, dest);
    }

    /// <summary>Gives a PS2 game a new file name (ISO) or ul name. Throws <see cref="StickEditException"/> for a refusal; IO errors propagate.</summary>
    /// <param name="files">The door of the target; a plain rename when null (a pendrive).</param>
    public static void Rename(string root, InstalledGame game, string finalName, ITargetFiles? files = null)
    {
        switch (game.Storage)
        {
            case GameStorage.Ps1:
                throw new StickEditException(Ps1RenameText);
            case GameStorage.Ul:
            {
                if (game.Code is not { } code) throw new StickEditException(NoCodeText);
                if (string.IsNullOrWhiteSpace(finalName)) throw new StickEditException(BadNameText);
                if (UlCfgFile.Read(root).Any(e => e.Code.Value != code.Value && string.Equals(e.Name, finalName, StringComparison.OrdinalIgnoreCase)))
                    throw new StickEditException(NameTakenText);
                if (Inside(root, Path.Combine(root, UlCfgFile.FileName)) is null) throw new StickEditException(OutsideText);
                try { UlCfgFile.Rename(root, code, finalName); }
                catch (InvalidOperationException) { throw new StickEditException(MissingGameText); }
                catch (ArgumentException) { throw new StickEditException(BadUlNameText); }
                return;
            }
            default:
            {
                var path = Inside(root, game.Path);
                if (path is null) throw new StickEditException(OutsideText);
                if (!IsPlainName(finalName)) throw new StickEditException(BadNameText);
                var folder = Path.GetDirectoryName(path)!;
                if (Directory.Exists(folder))
                    foreach (var other in Directory.EnumerateFileSystemEntries(folder))
                        if (string.Equals(Path.GetFileName(other), finalName, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(Path.GetFullPath(other), path, StringComparison.OrdinalIgnoreCase))
                            throw new StickEditException(NameTakenText);
                RenameIso(Inside(root, path) ?? throw new StickEditException(OutsideText), finalName, files);
                return;
            }
        }
    }

    /// <summary>Full paths of the ul part files of <paramref name="code"/> that exist, in ul.cfg order. Reads only.</summary>
    internal static List<string> UlPartFiles(string root, GameCode code)
    {
        var files = new List<string>();
        foreach (var e in UlCfgFile.Read(root).Where(e => e.Code.Value == code.Value))
            for (int i = 0; i < e.Parts; i++)
            {
                var part = Path.Combine(root, e.PartFileName(i));
                if (File.Exists(part) && !files.Contains(part, StringComparer.OrdinalIgnoreCase)) files.Add(part);
            }
        return files;
    }

    /// <summary>Lists what deleting the game removes. Reads only.</summary>
    public static DeletePlan PlanDelete(string root, InstalledGame game, IReadOnlyList<InstalledGame> all)
    {
        var files = new List<string>();
        var folders = new List<string>();
        string? kept = null;
        string? artKey;

        if (game.Storage == GameStorage.Ul)
        {
            if (game.Code is { } code) files.AddRange(UlPartFiles(root, code));
            artKey = KeepArt(game, all) ? null : game.Code?.Value;
        }
        else if (game.Storage == GameStorage.Ps1)
        {
            var discs = Ps1OnStick.DiscPaths(root, game);
            files.AddRange(discs.Count > 0 ? discs : [game.Path]);
            if (Ps1OnStick.AppsFolder(root, game) is { } apps)
            {
                // The whole folder goes only when nothing else lives in it; otherwise just the launcher.
                if (OwnsFolder(apps, Ps1OnStick.ArtKey(game))) folders.Add(apps);
                else files.Add(Path.Combine(apps, Ps1OnStick.ArtKey(game)));
            }
            var card = Path.Combine(root, "POPS", Path.GetFileNameWithoutExtension(files[0]));
            if (Directory.Exists(card)) kept = card;
            artKey = Ps1OnStick.ArtKey(game);
        }
        else
        {
            files.Add(game.Path);
            artKey = KeepArt(game, all) ? null : game.Code?.Value;
        }

        // Another copy with the same code still uses the settings: then nothing is "left behind".
        var extras = game.Storage != GameStorage.Ps1 && artKey is not null && HasExtras(root, artKey);
        return new DeletePlan(game, files, folders, artKey is null ? [] : ArtFilesOf(root, artKey), kept, extras);
    }

    /// <summary>True when the stick holds settings (<c>CFG</c>), cheats (<c>CHT</c>) or a virtual memory card (<c>VMC</c>) named after the code.</summary>
    private static bool HasExtras(string root, string code)
    {
        try
        {
            if (File.Exists(Path.Combine(root, "CFG", code + ".cfg")) || File.Exists(Path.Combine(root, "CHT", code + ".cht"))) return true;
            var vmc = Path.Combine(root, "VMC");
            return Directory.Exists(vmc) && Directory.EnumerateFiles(vmc, code + "_*.bin").Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>True when the folder holds only this launcher and its own support files (title.cfg, icons); no subfolders.</summary>
    private static bool OwnsFolder(string folder, string elfName)
    {
        try
        {
            if (Directory.EnumerateDirectories(folder).Any()) return false;
            foreach (var f in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(f);
                var ext = Path.GetExtension(name);
                var ok = string.Equals(name, elfName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "title.cfg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "icon.sys", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".ico", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".png", StringComparison.OrdinalIgnoreCase);
                if (!ok) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>True while another PS2 game (other key) on the stick has the same code: its art stays.</summary>
    private static bool KeepArt(InstalledGame game, IReadOnlyList<InstalledGame> all)
    {
        if (game.Code is not { } code) return true;
        var key = StickExam.KeyOf(game);
        return all.Any(o => o.Storage != GameStorage.Ps1 && o.Code is { } c && c.Value == code.Value && StickExam.KeyOf(o) != key);
    }

    private static List<string> ArtFilesOf(string root, string artKey)
    {
        var list = new List<string>();
        var dir = Path.Combine(root, "ART");
        try
        {
            if (!Directory.Exists(dir)) return list;
            foreach (var f in Directory.EnumerateFiles(dir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var ext = Path.GetExtension(f);
                if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileNameWithoutExtension(f);
                var us = name.LastIndexOf('_');
                if (us > 0 && string.Equals(name[..us], artKey, StringComparison.OrdinalIgnoreCase)) list.Add(f);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>
    /// Deletes what the plan lists. Returns one pt-BR line per thing that could not be removed; when the stick is gone
    /// (pulled after the question), only <see cref="StickMissingText"/> and nothing more is touched.
    /// </summary>
    /// <param name="files">How each file goes; for good when null (a pendrive). In the network library: Recycle Bin.</param>
    public static IReadOnlyList<string> Delete(string root, DeletePlan plan, ITargetFiles? files = null)
    {
        files ??= PermanentFiles.Instance;
        var failures = new List<string>();
        if (!Directory.Exists(root)) return [StickMissingText];

        if (plan.Game.Storage == GameStorage.Ul && plan.Game.Code is { } code)
        {
            // ul.cfg first (a leftover part is harmless, an entry without parts is not), then each part on its own.
            if (Inside(root, Path.Combine(root, UlCfgFile.FileName)) is null)
            {
                failures.Add(Failure(UlCfgFile.FileName, Texts.StickGameEdits_Delete));
                return failures;
            }
            try { UlCfgFile.Remove(root, code); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* judged below */ }
            bool stillThere;
            try { stillThere = UlCfgFile.Contains(root, code); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { stillThere = true; }
            if (stillThere)
            {
                failures.Add(Failure(UlCfgFile.FileName, Texts.StickGameEdits_Delete2));
                return failures;
            }
        }

        foreach (var f in plan.Files)
            if (!DeleteFile(root, f, failures, files)) return Gone(failures);
        // In the network library a game that did not leave (the Recycle Bin refused) keeps its art and settings.
        if (failures.Count > 0 && !ReferenceEquals(files, PermanentFiles.Instance)) return failures;
        foreach (var d in plan.Folders)
            if (!DeleteFolder(root, d, failures, files)) return Gone(failures);
        foreach (var a in plan.ArtFiles)
            if (!DeleteFile(root, a, failures, files)) return Gone(failures);
        return failures;
    }

    /// <summary>The stick left in the middle: what failed so far, then the line that says so.</summary>
    private static List<string> Gone(List<string> failures)
    {
        failures.Add(StickMissingText);
        return failures;
    }

    /// <summary>False only when the stick is gone (nothing is tried then); a failure of the item itself goes to <paramref name="failures"/>.</summary>
    private static bool DeleteFile(string root, string path, List<string> failures, ITargetFiles files)
    {
        if (!Directory.Exists(root)) return false;
        var full = Inside(root, path);
        if (full is null)
        {
            failures.Add(Failure(Path.GetFileName(path), Texts.StickGameEdits_DeleteFile));
            return true;
        }
        try
        {
            if (File.Exists(full)) files.Delete(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failures.Add(Failure(Path.GetFileName(full), ReasonOf(e)));
        }
        return true;
    }

    /// <summary>Same as <see cref="DeleteFile"/>, for the launcher's own folder.</summary>
    private static bool DeleteFolder(string root, string path, List<string> failures, ITargetFiles files)
    {
        if (!Directory.Exists(root)) return false;
        // Only a folder inside APPS (the launcher's own folder), never APPS itself.
        var full = Inside(Path.Combine(root, "APPS"), path);
        if (full is null || Inside(root, full) is null)
        {
            failures.Add(Failure(Path.GetFileName(path), Texts.StickGameEdits_DeleteFolder));
            return true;
        }
        try
        {
            if (Directory.Exists(full)) files.DeleteFolder(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failures.Add(Failure(Path.GetFileName(full), ReasonOf(e)));
        }
        return true;
    }

    /// <summary>A fixed pt-BR reason (the .NET message is in English and carries the full path).</summary>
    private static string ReasonOf(Exception e) =>
        e is NetworkLibraryException ? (IoReason.OwnText(e) ?? IoReason.Unknown).TrimEnd('.')
        : e is UnauthorizedAccessException ? Texts.StickGameEdits_ReasonOf : Texts.StickGameEdits_ReasonOf2;

    private static string Failure(string name, string reason) =>
        $"{name}: {reason.Trim().TrimEnd('.')}. {FailureSuffix}";
}
