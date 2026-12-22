using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PS2Kit.Core.Client;

namespace PS2Kit.Core.Apps;

/// <summary><c>NewerThanTested</c>: the stick has a build newer than the tested one "Instalar" brings now; it is left alone (no "Atualizar").</summary>
public enum AppState { UpToDate, UpdateAvailable, UnknownVersion, OwnApp, OnlyInConfApps, NewerThanTested }

/// <summary>
/// One line of the Apps list. <c>Folder</c> is the full path of <c>APPS\&lt;folder&gt;</c> (null for <see cref="AppState.OnlyInConfApps"/>,
/// where <c>Boot</c> holds the path written in <c>conf_apps.cfg</c>).
/// </summary>
public sealed record StickApp(string Title, string? Folder, string Boot, AppState State, string? AppId,
    string? InstalledVersion, DateTimeOffset? InstalledDate, string? NewVersion, DateTimeOffset? NewDate);

/// <summary>
/// Versions of one catalog app that are known on this computer (the cache): the one "Instalar" brings (<c>Current</c>), the older
/// ones and, when the current is the tested build, the ones that came out after it (<c>Newer</c>).
/// </summary>
public sealed record AppVersions(string AppId, KnownVersion? Current, IReadOnlyList<KnownVersion> Older, IReadOnlyList<KnownVersion>? Newer = null);

/// <summary>Reads what is installed in <c>APPS</c> (and the legacy <c>conf_apps.cfg</c>). Never writes.</summary>
public static class StickApps
{
    private static readonly Regex Ps1Launcher = new(@"^XX\..+\.ELF$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <param name="skipFolder">An <c>APPS</c> folder another section owns (a Super Nintendo game of this program): left out of the list.</param>
    public static IReadOnlyList<StickApp> Read(string root, IReadOnlyList<AppRecipe> recipes, IReadOnlyList<AppVersions> versions,
        Func<string, bool>? skipFolder = null)
    {
        var list = new List<StickApp>();
        var apps = Path.Combine(root, "APPS");
        if (Directory.Exists(apps))
        {
            foreach (var dir in Directory.GetDirectories(apps))
            {
                if (skipFolder?.Invoke(dir) == true) continue;
                if (ReadFolder(dir, recipes, versions) is { } app) list.Add(app);
            }
        }
        list.AddRange(ReadConfApps(root));
        return list.OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Folder, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static StickApp? ReadFolder(string dir, IReadOnlyList<AppRecipe> recipes, IReadOnlyList<AppVersions> versions)
    {
        var (title, boot) = ReadTitleCfg(Path.Combine(dir, "title.cfg"));
        if (boot is null || Ps1Launcher.IsMatch(boot)) return null;
        title = string.IsNullOrWhiteSpace(title) ? Path.GetFileName(dir) : title;

        var sha = HashOrNull(dir, boot);
        if (sha is not null)
        {
            // Only the recipe's own folder counts: the same ELF anywhere else is the user's own app, so "Atualizar" acts on the row it shows.
            foreach (var recipe in recipes.Where(r => r.Kind == AppKind.App && r.Boot is not null
                && r.Folder.Equals(Path.GetFileName(dir), StringComparison.OrdinalIgnoreCase)))
            {
                var v = versions.FirstOrDefault(x => x.AppId.Equals(recipe.Id, StringComparison.OrdinalIgnoreCase));
                if (v is null) continue;
                if (v.Current is { } cur && Matches(cur, recipe.Boot!, sha))
                    return new StickApp(title, dir, boot, AppState.UpToDate, recipe.Id, cur.Version, cur.Date, null, null);
                // Newer than the tested build: "Atualizar" would put an older one in its place, so this is not "versão nova disponível".
                if (v.Newer?.FirstOrDefault(n => Matches(n, recipe.Boot!, sha)) is { } ahead)
                    return new StickApp(title, dir, boot, AppState.NewerThanTested, recipe.Id, ahead.Version, ahead.Date,
                        v.Current?.Version, v.Current?.Date);
                if (v.Older.FirstOrDefault(o => Matches(o, recipe.Boot!, sha)) is { } old)
                    return new StickApp(title, dir, boot, AppState.UpdateAvailable, recipe.Id, old.Version, old.Date,
                        v.Current?.Version, v.Current?.Date);
            }
        }

        var same = recipes.FirstOrDefault(r => r.Kind == AppKind.App && r.Boot is not null
            && r.Folder.Equals(Path.GetFileName(dir), StringComparison.OrdinalIgnoreCase)
            && r.Boot.Equals(boot, StringComparison.OrdinalIgnoreCase));
        return same is not null
            ? new StickApp(title, dir, boot, AppState.UnknownVersion, same.Id, null, null, null, null)
            : new StickApp(title, dir, boot, AppState.OwnApp, null, null, null, null, null);
    }

    private static bool Matches(KnownVersion v, string boot, string sha) =>
        v.Sha256.FirstOrDefault(p => p.Key.Equals(boot, StringComparison.OrdinalIgnoreCase)).Value is { } known
        && known.Equals(sha, StringComparison.OrdinalIgnoreCase);

    private static (string? Title, string? Boot) ReadTitleCfg(string file)
    {
        try
        {
            if (!File.Exists(file)) return (null, null);
            string? title = null, boot = null;
            foreach (var line in File.ReadAllLines(file))
            {
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim();
                if (key.Equals("title", StringComparison.OrdinalIgnoreCase)) title ??= value;
                else if (key.Equals("boot", StringComparison.OrdinalIgnoreCase)) boot ??= value;
            }
            return (title, string.IsNullOrWhiteSpace(boot) ? null : boot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, null); }
    }

    /// <summary>SHA-256 of <c>dir\boot</c>; null when the file is missing, unreadable or <c>boot</c> points outside the folder.</summary>
    private static string? HashOrNull(string dir, string boot)
    {
        try
        {
            var path = StickGameEdits.Inside(dir, Path.Combine(dir, boot));
            if (path is null || !File.Exists(path)) return null;
            using var f = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(f));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static IEnumerable<StickApp> ReadConfApps(string root)
    {
        var file = Path.Combine(root, "conf_apps.cfg");
        string[] lines;
        try { lines = File.Exists(file) ? File.ReadAllLines(file) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var line in lines)
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var name = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (name.Length == 0 || value.Length == 0) continue;
            if (value.StartsWith("mass0:/APPS/", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("mass:/APPS/", StringComparison.OrdinalIgnoreCase)) continue;
            yield return new StickApp(name, null, value, AppState.OnlyInConfApps, null, null, null, null, null);
        }
    }
}
