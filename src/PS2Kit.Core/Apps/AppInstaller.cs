using System.Text;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Apps;

/// <summary>
/// The folder an app left in the root of the stick: its name, its full path, and whether it may be deleted (false: it stays,
/// because it is a link, holds a link, or has a program inside).
/// </summary>
public sealed record LeftoverFound(string Folder, string Path, bool CanDelete);

/// <summary>
/// Writes apps into the stick (<c>APPS\&lt;folder&gt;</c>, <c>LNG</c>), plus <c>title.cfg</c> and the legacy <c>conf_apps.cfg</c>.
/// Files go as <c>.part</c> and are renamed at the end; what the user put in the folder is never touched.
/// </summary>
public static class AppInstaller
{
    private static string OutsideAppsText => Texts.AppInstaller_OutsideAppsText;
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly Lazy<HashSet<string>> CatalogFolders = new(() =>
        AppRecipeSet.LoadDefault().Apps.Where(a => a.Kind == AppKind.App).Select(a => a.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>Installs a catalog app or language pack from the cache. Returns the folder written.</summary>
    public static async Task<string> InstallAsync(string root, AppRecipe recipe, AppPackage package, CancellationToken ct)
    {
        RequireStick(root);
        var isLanguage = recipe.Kind == AppKind.Language;
        var dest = Path.Combine(root, isLanguage ? "LNG" : Path.Combine("APPS", recipe.Folder));
        if (StickGameEdits.Inside(root, dest) is null) throw new StickEditException(OutsideAppsText);

        // The name in the recipe is where the file goes ("config/a.toml" goes to its folder): checked before anything is written.
        if (recipe.Files.Any(n => AppNames.CheckRecipePath(n) is not null))
            throw new InvalidOperationException(TextFormat.With(Texts.AppInstaller_InstallAsync, recipe.Title));
        if (recipe.Files.Any(n => !package.Files.ContainsKey(n)))
            throw new AppDownloadException(TextFormat.With(Texts.AppInstaller_InstallAsync2, recipe.Title));

        Directory.CreateDirectory(dest);
        foreach (var name in recipe.Files)
        {
            ct.ThrowIfCancellationRequested();
            var source = package.Files[name];
            var target = StickGameEdits.Inside(dest, Path.Combine(dest, name.Replace('/', Path.DirectorySeparatorChar)))
                ?? throw new StickEditException(OutsideAppsText);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (recipe.Ini is { } ini && ini.File.Equals(name, StringComparison.OrdinalIgnoreCase))
                await WriteAtomicAsync(target, SetIniKey(await File.ReadAllBytesAsync(source, ct).ConfigureAwait(false), ini.Key, ini.Value), ct)
                    .ConfigureAwait(false);
            else
                await CopyAtomicAsync(source, target, ct).ConfigureAwait(false);
        }

        if (!isLanguage && recipe.Boot is { } boot)
        {
            await WriteAtomicAsync(Path.Combine(dest, "title.cfg"), Utf8NoBom.GetBytes($"title={recipe.Title}\nboot={boot}\n"), ct).ConfigureAwait(false);
            await AddConfLineAsync(root, recipe.Title, recipe.Folder, boot, ct).ConfigureAwait(false);
        }
        return dest;
    }

    /// <summary>Installs a program (.ELF) the user picked on this computer. Returns the folder written.</summary>
    public static async Task<string> InstallLocalAsync(string root, string elfPath, string name, CancellationToken ct)
    {
        RequireStick(root);
        if (AppNames.Check(name) is { } problem) throw new StickEditException(problem);
        if (!AppArchive.IsElf(elfPath))
            throw new AppDownloadException(Texts.AppInstaller_InstallLocalAsync);

        var file = AppNames.FileName(Path.GetFileName(elfPath));   // ASCII only: the PS2 reads the name, the title keeps what was typed
        var cleanName = name.Replace("\r", "").Replace("\n", "").Trim();
        var dest = PickFolder(root, AppNames.Folder(name), file);
        if (StickGameEdits.Inside(root, dest) is null) throw new StickEditException(OutsideAppsText);

        Directory.CreateDirectory(dest);
        await CopyAtomicAsync(elfPath, Path.Combine(dest, file), ct).ConfigureAwait(false);
        await WriteAtomicAsync(Path.Combine(dest, "title.cfg"), Utf8NoBom.GetBytes($"title={cleanName}\nboot={file}\n"), ct).ConfigureAwait(false);
        await AddConfLineAsync(root, cleanName, Path.GetFileName(dest), file, ct).ConfigureAwait(false);
        return dest;
    }

    /// <summary>Deletes the app folder (only a folder directly inside <c>APPS</c>) and its line in <c>conf_apps.cfg</c>.</summary>
    public static void Remove(string root, StickApp app)
    {
        RequireStick(root);
        var conf = Path.Combine(root, "conf_apps.cfg");
        if (app.Folder is null)
        {
            RewriteConf(conf, value => value.Equals(app.Boot, StringComparison.OrdinalIgnoreCase));
            return;
        }

        var full = StickGameEdits.Inside(root, app.Folder);
        var apps = Path.GetFullPath(Path.Combine(root, "APPS")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parent = full is null ? null : Path.GetDirectoryName(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full is null || !string.Equals(parent, apps, StringComparison.OrdinalIgnoreCase))
            throw new StickEditException(OutsideAppsText);

        var folder = Path.GetFileName(full);
        if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
        var marker = $"/APPS/{folder}/";
        RewriteConf(conf, value => value.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Folders of the root that belong to the OPL or to the PS2 Kit: never an app's leftover, whatever a recipe says.</summary>
    private static readonly HashSet<string> RootFoldersOfTheOpl =
        new([.. Check.DriveChecker.ExpectedFolders, "POPS", "LNG", OplKit.FolderName], StringComparer.OrdinalIgnoreCase);

    private static string LeftoverKeptText => Texts.AppInstaller_LeftoverKeptText;

    /// <summary>
    /// The folder <paramref name="recipe"/> says its app leaves in the root of the stick, when it is there; null otherwise, and
    /// always null for a name that is not one plain folder name or that is a folder of the OPL. <c>CanDelete</c> is false when it
    /// is a link, holds a link, or has any <c>.elf</c> inside (then it is an install the user made by hand). Never writes.
    /// </summary>
    public static LeftoverFound? FindLeftover(string root, AppRecipe recipe)
    {
        if (recipe.Leftover?.Folder is not { } name || name.Contains('/') || AppNames.CheckRecipePath(name) is not null
            || RootFoldersOfTheOpl.Contains(name)) return null;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
        var full = StickGameEdits.Inside(root, Path.Combine(root, name));
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full is null || !string.Equals(Path.GetDirectoryName(full)?.TrimEnd(Path.DirectorySeparatorChar), rootFull, StringComparison.OrdinalIgnoreCase))
            return null;
        if (!Directory.Exists(full)) return null;
        return new LeftoverFound(name, full, IsPlainFolderWithoutPrograms(full));
    }

    /// <summary>
    /// Deletes the leftover folder of <paramref name="recipe"/>, looked for again right now. Nothing there (or no leftover in the
    /// recipe): nothing happens. Throws <see cref="StickEditException"/> when it is one that may not be deleted.
    /// </summary>
    public static void RemoveLeftover(string root, AppRecipe recipe)
    {
        RequireStick(root);
        if (FindLeftover(root, recipe) is not { } found) return;
        if (!found.CanDelete) throw new StickEditException(string.Format(System.Globalization.CultureInfo.InvariantCulture, LeftoverKeptText, found.Folder));
        Directory.Delete(found.Path, recursive: true);
    }

    private static bool IsPlainFolderWithoutPrograms(string folder)
    {
        if (new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        // Hidden and system entries count too; links are not followed: finding one is enough to keep the folder.
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            if (entry is FileInfo && entry.Name.EndsWith(".elf", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    private static void RequireStick(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);
    }

    private static string PickFolder(string root, string name, string elf)
    {
        var apps = Path.Combine(root, "APPS");
        for (var n = 1; ; n++)
        {
            var label = n == 1 ? name : $"{name} ({n})";
            var candidate = Path.Combine(apps, label);
            if (CatalogFolders.Value.Contains(label)) continue;   // never take over OPL, wLaunchELF, Cheat Device...
            if (File.Exists(candidate)) continue;
            if (!Directory.Exists(candidate) || File.Exists(Path.Combine(candidate, elf))) return candidate;
        }
    }

    private static async Task CopyAtomicAsync(string source, string target, CancellationToken ct)
    {
        var part = target + ".part";
        try
        {
            await using (var src = File.OpenRead(source))
            await using (var dst = File.Create(part))
            {
                await src.CopyToAsync(dst, ct).ConfigureAwait(false);
                dst.Flush(true);
            }
            await WrittenCheck.VerifyCopyAsync(source, part, ct).ConfigureAwait(false);
            File.Move(part, target, overwrite: true);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
    }

    private static async Task WriteAtomicAsync(string target, byte[] bytes, CancellationToken ct)
    {
        var part = target + ".part";
        try
        {
            await File.WriteAllBytesAsync(part, bytes, ct).ConfigureAwait(false);
            await WrittenCheck.VerifyBytesAsync(part, bytes, ct).ConfigureAwait(false);
            File.Move(part, target, overwrite: true);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---- text files that keep their line endings ----

    private static (string Text, bool Bom) Decode(byte[] bytes)
    {
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return (Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)), bom);
    }

    private static byte[] Encode(string text, bool bom) => [.. (bom ? Encoding.UTF8.GetPreamble() : []), .. Encoding.UTF8.GetBytes(text)];

    /// <summary>Splits into (line without ending, its ending); the last line may have an empty ending.</summary>
    private static List<(string Body, string Eol)> Lines(string text)
    {
        var list = new List<(string, string)>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') { list.Add((text[start..i], "\n")); start = i + 1; }
            else if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') { list.Add((text[start..i], "\r\n")); i++; }
                else list.Add((text[start..i], "\r"));
                start = i + 1;
            }
        }
        if (start < text.Length) list.Add((text[start..], ""));
        return list;
    }

    private static string DominantEol(List<(string Body, string Eol)> lines) =>
        lines.Select(l => l.Eol).FirstOrDefault(e => e.Length > 0) ?? "\r\n";

    private static string ValueOf(string line)
    {
        var eq = line.IndexOf('=');
        return eq < 0 ? "" : line[(eq + 1)..].Trim();
    }

    /// <summary>Sets <c>Key = Value</c> on the line whose key matches; every other byte of the file stays.</summary>
    private static byte[] SetIniKey(byte[] bytes, string key, string value)
    {
        var (text, bom) = Decode(bytes);
        var lines = Lines(text);
        var index = lines.FindIndex(l =>
        {
            var eq = l.Body.IndexOf('=');
            return eq > 0 && l.Body[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase);
        });
        var eol = DominantEol(lines);
        if (index >= 0) lines[index] = ($"{key} = {value}", lines[index].Eol);
        else
        {
            if (lines.Count > 0 && lines[^1].Eol.Length == 0) lines[^1] = (lines[^1].Body, eol);
            lines.Add(($"{key} = {value}", eol));
        }
        return Encode(string.Concat(lines.Select(l => l.Body + l.Eol)), bom);
    }

    private static async Task AddConfLineAsync(string root, string title, string folder, string boot, CancellationToken ct)
    {
        var conf = Path.Combine(root, "conf_apps.cfg");
        if (!File.Exists(conf)) return;
        var (text, bom) = Decode(await File.ReadAllBytesAsync(conf, ct).ConfigureAwait(false));
        var lines = Lines(text);
        var value = $"mass0:/APPS/{folder}/{boot}";
        if (lines.Any(l => ValueOf(l.Body).Equals(value, StringComparison.OrdinalIgnoreCase))) return;

        var eol = DominantEol(lines);
        if (lines.Count > 0 && lines[^1].Eol.Length == 0) lines[^1] = (lines[^1].Body, eol);
        lines.Add(($"{title}={value}", eol));
        await WriteAtomicAsync(conf, Encode(string.Concat(lines.Select(l => l.Body + l.Eol)), bom), ct).ConfigureAwait(false);
    }

    private static void RewriteConf(string conf, Func<string, bool> drop)
    {
        if (!File.Exists(conf)) return;
        var (text, bom) = Decode(File.ReadAllBytes(conf));
        var lines = Lines(text);
        var kept = lines.Where(l => !drop(ValueOf(l.Body))).ToList();
        if (kept.Count == lines.Count) return;
        var part = conf + ".part";
        try
        {
            File.WriteAllBytes(part, Encode(string.Concat(kept.Select(l => l.Body + l.Eol)), bom));
            File.Move(part, conf, overwrite: true);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
    }
}
