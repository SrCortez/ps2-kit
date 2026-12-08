using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Apps;

/// <summary>Files of one installed-ready version: recipe file name to its path in the cache. <c>FallbackReason</c> says why the cache was used instead of a fresh download (null otherwise).</summary>
public sealed record AppPackage(string AppId, string Version, DateTimeOffset? Date, IReadOnlyDictionary<string, string> Files, bool FromCache,
    string? FallbackReason = null, FallbackKind? Kind = null, int? HttpStatus = null);

/// <summary>Why the cache was used: no network at all, GitHub answered with an error, or GitHub limited the lookups.</summary>
public enum FallbackKind { NoInternet, GitHubError, RateLimited }

/// <summary>A version found in the cache, read from its versao.json.</summary>
public sealed record KnownVersion(string Version, DateTimeOffset? Date, IReadOnlyDictionary<string, string> Sha256, string? AssetSha256 = null);

/// <summary>Downloads an app into <c>cacheRoot\id\version\</c>, checks size and SHA-256, extracts it and remembers it in versao.json.</summary>
public sealed class AppDownloader(IHttpSource http, string cacheRoot)
{
    private const string VersionFile = "versao.json";

    /// <summary>No app comes near this; with an announced size, that size is the ceiling instead.</summary>
    public const long MaxDownloadBytes = AppArchive.MaxEntryBytes;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private sealed class VersionInfo
    {
        public string Version { get; set; } = "";
        public DateTimeOffset? Date { get; set; }
        public Dictionary<string, string> Sha256 { get; set; } = new();

        /// <summary>Checksum of the asset GitHub announced (the archive or the file itself): same name with another one is another build.</summary>
        public string? AssetSha256 { get; set; }
    }

    public async Task<AppPackage> EnsureAsync(AppRecipe recipe, ReleaseInfo? release, CancellationToken ct, ReleaseCheck? lookup = null,
        IProgress<double>? progress = null)
    {
        SweepOrphans(recipe.Id);
        if (release is null) return Offline(recipe, null, lookup);

        // Not a cache fallback on purpose: the release itself lacks the file, so an older cached version would not be what GitHub published.
        var asset = release.Assets.FirstOrDefault(a => a.Name.Equals(recipe.Asset, StringComparison.OrdinalIgnoreCase))
            ?? throw new AppDownloadException($"O pacote do {recipe.Title} não traz {recipe.Asset}. Tente de novo mais tarde.");
        if (string.IsNullOrEmpty(asset.Sha256))
            throw new AppDownloadException($"O GitHub não informou a soma de conferência de {asset.Name}, então não usei o arquivo. Tente de novo mais tarde.");

        // The version name alone is not enough (wLaunchELF's is a date: two builds on one day): the digest must be the same too.
        var folder = FolderFor(recipe.Id, release.Version, asset.Sha256);
        if (TryCached(recipe, folder) is { } hit && hit.Version == release.Version && SameAsset(ReadInfo(folder), asset.Sha256))
        {
            Prune(recipe.Id, folder);
            return hit with { FromCache = false };
        }

        byte[] body;
        try
        {
            // Bytes become a 0..1 fraction of the size GitHub announced; without a size there is nothing to measure against.
            var bytes = progress is null || asset.Size <= 0
                ? null
                : new SyncProgress<long>(done => progress.Report(Math.Min(1.0, (double)done / asset.Size)));
            // More bytes than announced can only be another file: the reading stops there instead of filling the memory.
            var ceiling = asset.Size > 0 ? Math.Min(asset.Size, MaxDownloadBytes) : MaxDownloadBytes;
            var result = await http.GetAsync(asset.Url, ceiling, ct, bytes).ConfigureAwait(false);
            if (!result.IsSuccess || result.Body is null) return Offline(recipe, result.Status, null);
            body = result.Body;
        }
        catch (HttpTooLargeException) { throw NotExpected(recipe, asset); }
        catch (HttpRequestException) { return Offline(recipe, null, null); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return Offline(recipe, null, null); }

        if ((asset.Size > 0 && body.LongLength != asset.Size)
            || !Convert.ToHexString(SHA256.HashData(body)).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw NotExpected(recipe, asset);

        var tmp = folder + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(tmp);
            Build(recipe, asset, body, tmp);
            foreach (var name in recipe.Files)
            {
                var path = Path.Combine(tmp, name);
                if (name.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) && !AppArchive.IsElf(path))
                    throw new AppDownloadException($"O arquivo {name} baixado não é um programa do PS2 e foi apagado. Tente de novo mais tarde.");
            }

            var info = new VersionInfo
            {
                Version = release.Version,
                Date = release.Date,
                Sha256 = recipe.Files.ToDictionary(n => n, n => HashFile(Path.Combine(tmp, n))),
                AssetSha256 = asset.Sha256.ToUpperInvariant(),
            };
            File.WriteAllText(Path.Combine(tmp, VersionFile), JsonSerializer.Serialize(info, Json), new UTF8Encoding(false));

            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.Move(tmp, folder);
        }
        catch
        {
            TryDeleteDir(tmp);
            throw;
        }

        Prune(recipe.Id, folder);
        return new AppPackage(recipe.Id, release.Version, release.Date, FilesIn(recipe, folder), false);
    }

    /// <summary>
    /// The file is not the announced one. With a checksum that GitHub gives at each lookup, waiting helps (a build being replaced);
    /// with one fixed in the recipe it never does: the source changed the file and only a newer PS2 Kit knows the new one.
    /// </summary>
    private static AppDownloadException NotExpected(AppRecipe recipe, ReleaseAsset asset) =>
        recipe.IsTestedPin
            ? TestedGone(recipe, $"O arquivo {asset.Name} baixado não é o da versão testada e foi apagado.", mismatch: true)
            : new AppDownloadException(recipe.ReleaseApi is null
                ? $"O arquivo {asset.Name} baixado não é o esperado e foi apagado. {FixedSourceChangedText}"
                : $"O arquivo {asset.Name} baixado não é o esperado e foi apagado. Tente de novo daqui a alguns minutos.")
            {
                ChecksumMismatch = true,
            };

    private static TestedGoneException TestedGone(AppRecipe recipe, string what, bool mismatch) =>
        new($"{what} {TestedGoneText(recipe)}", [new TestedGoneApp(recipe.Title, recipe.Version ?? "")]) { ChecksumMismatch = mismatch };

    /// <summary>The box of Configurações that makes "Instalar" bring the newest build; the texts below send the user to it by this name.</summary>
    public const string NewestOptionName = "Instalar a versão mais nova do OPL e do wLaunchELF";

    /// <summary>
    /// What to do when the tested build is not at its address any more (the project publishes each new build over the old
    /// one): nothing untested is installed unless the user asks for it. The Apps tab asks on the spot; this text is for
    /// whoever cannot ask.
    /// </summary>
    public static string TestedGoneText(AppRecipe recipe) =>
        $"O mais provável é que o projeto do {recipe.Title} tenha publicado outra versão no lugar da testada ({recipe.Version}). "
        + $"Para instalar a que está publicada agora, marque \"{NewestOptionName}\" em Configurações > Apps e tente de novo; "
        + "ou procure uma versão mais nova do PS2 Kit, que traz outra versão testada.";

    /// <summary>What to do when a file whose checksum is fixed in the program does not match: waiting never fixes it.</summary>
    public const string FixedSourceChangedText =
        "Se a internet deste computador está funcionando, a fonte mudou o arquivo: procure uma versão mais nova do PS2 Kit.";

    /// <summary>Runs the callback on the thread that reports (no hop to another context), so the order of the reports is kept.</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    /// <summary>Cached versions of an app, newest first.</summary>
    public IReadOnlyList<KnownVersion> Known(string appId) =>
        Entries(appId).Select(e => e.Info).Select(i => new KnownVersion(i.Version, i.Date, i.Sha256, i.AssetSha256)).ToList();

    private static void Build(AppRecipe recipe, ReleaseAsset asset, byte[] body, string tmp)
    {
        var isArchive = asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            || asset.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);
        if (!isArchive)
        {
            if (recipe.Files.Count != 1)
                throw new InvalidOperationException($"A receita de {recipe.Title} está errada: um arquivo solto só pode ter um nome, reinstale o PS2 Kit.");
            var target = recipe.Files[0];
            File.WriteAllBytes(Path.Combine(tmp, target), body);
            return;
        }

        var archive = Path.Combine(tmp, Path.GetFileName(asset.Name));
        File.WriteAllBytes(archive, body);
        try
        {
            if (recipe.Inner is { Length: > 0 } inner)
            {
                var innerPath = AppArchive.ExtractSingle(archive, inner, tmp, recipe.Title);
                try { AppArchive.Extract(innerPath, recipe.Files, tmp, recipe.Title); }
                finally { try { File.Delete(innerPath); } catch (IOException) { } }
            }
            else
            {
                AppArchive.Extract(archive, recipe.Files, tmp, recipe.Title);
            }
        }
        finally
        {
            // Only what came out of the archive is kept: a cache hit never needs the archive itself.
            try { File.Delete(archive); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Newest valid cached version, or an error. <paramref name="httpStatus"/> is the failing file download status; <paramref name="lookup"/>
    /// is the failed version lookup. Both null means no internet.
    /// </summary>
    private AppPackage Offline(AppRecipe recipe, int? httpStatus, ReleaseCheck? lookup)
    {
        FallbackKind kind;
        int? status;
        if (httpStatus is { } code) { kind = FallbackKind.GitHubError; status = code; }
        else if (lookup?.Failure is { } failure) { kind = failure; status = lookup.HttpStatus; }
        else { kind = FallbackKind.NoInternet; status = null; }

        var (reason, error) = kind switch
        {
            FallbackKind.RateLimited => (ReleaseClient.LimitedText + " Usei a versão guardada neste computador.", ReleaseClient.LimitedText),
            FallbackKind.GitHubError =>
                (ReleaseClient.GitHubTrouble(status) + " Usei a versão guardada neste computador.",
                 ReleaseClient.GitHubErrorText(status)),
            _ => ("Sem internet: usei a versão guardada neste computador.",
                  $"Não consegui baixar o {recipe.Title}. Confira a internet deste computador e tente de novo."),
        };
        // The tested build has one checksum: its own copy was already looked for, and any other cached build is not it.
        // Gone (404/410) is not network trouble: the caller may offer the newest. Anything else stays the error it is.
        if (recipe.IsTestedPin)
            throw httpStatus is 404 or 410
                ? TestedGone(recipe, $"A versão testada do {recipe.Title} não está mais no endereço de onde o PS2 Kit baixa.", mismatch: false)
                : new AppDownloadException(error);
        foreach (var (folder, info) in Entries(recipe.Id))
            if (TryCached(recipe, folder) is { } hit && hit.Version == info.Version)
                return hit with { FromCache = true, FallbackReason = reason, Kind = kind, HttpStatus = status };
        throw new AppDownloadException(error);
    }

    private void SweepOrphans(string appId)
    {
        var root = Path.Combine(cacheRoot, appId);
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.GetDirectories(root, "*.tmp-*")) TryDeleteDir(dir);
    }

    private AppPackage? TryCached(AppRecipe recipe, string folder)
    {
        var info = ReadInfo(folder);
        if (info is null) return null;
        foreach (var name in recipe.Files)
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path) || !info.Sha256.TryGetValue(name, out var sha)
                || !HashFile(path).Equals(sha, StringComparison.OrdinalIgnoreCase)) return null;
        }
        return new AppPackage(recipe.Id, info.Version, info.Date, FilesIn(recipe, folder), true);
    }

    private static Dictionary<string, string> FilesIn(AppRecipe recipe, string folder) =>
        recipe.Files.ToDictionary(n => n, n => Path.Combine(folder, n));

    private List<(string Folder, VersionInfo Info)> Entries(string appId)
    {
        var root = Path.Combine(cacheRoot, appId);
        if (!Directory.Exists(root)) return [];
        var list = new List<(string Folder, VersionInfo Info)>();
        foreach (var dir in Directory.GetDirectories(root))
        {
            if (Path.GetFileName(dir).Contains(".tmp-", StringComparison.Ordinal)) continue;
            if (ReadInfo(dir) is { } info) list.Add((dir, info));
        }
        return list.OrderByDescending(e => e.Info.Date ?? DateTimeOffset.MinValue)
            .ThenByDescending(e => Directory.GetLastWriteTimeUtc(e.Folder)).ToList();
    }

    private static VersionInfo? ReadInfo(string folder)
    {
        try
        {
            var file = Path.Combine(folder, VersionFile);
            if (!File.Exists(file)) return null;
            var info = JsonSerializer.Deserialize<VersionInfo>(File.ReadAllText(file, Encoding.UTF8), Json);
            // Well-formed JSON with nulls where values are expected is no better than a broken file: the version is unknown.
            return info is { Version: not null, Sha256: not null } && info.Sha256.Values.All(v => v is not null) ? info : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Folder of a version; when another build already uses that version name, the digest's first characters tell them apart.</summary>
    private string FolderFor(string appId, string version, string assetSha256)
    {
        var plain = VersionFolder(appId, version);
        var info = ReadInfo(plain);
        if (info?.AssetSha256 is not { Length: > 0 } other || other.Equals(assetSha256, StringComparison.OrdinalIgnoreCase)) return plain;
        return plain + "-" + assetSha256[..Math.Min(8, assetSha256.Length)].ToLowerInvariant();
    }

    private static bool SameAsset(VersionInfo? info, string assetSha256) =>
        info?.AssetSha256 is { Length: > 0 } stored && stored.Equals(assetSha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>Keeps the payload of the newest two versions (and of <paramref name="keep"/>); older ones keep only versao.json, so they are still known.</summary>
    private void Prune(string appId, string keep)
    {
        try
        {
            var entries = Entries(appId);
            for (var i = 2; i < entries.Count; i++)
            {
                var folder = entries[i].Folder;
                if (string.Equals(Path.GetFullPath(folder), Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var file in Directory.GetFiles(folder))
                    if (!Path.GetFileName(file).Equals(VersionFile, StringComparison.OrdinalIgnoreCase)) File.Delete(file);
                foreach (var dir in Directory.GetDirectories(folder)) Directory.Delete(dir, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private string VersionFolder(string appId, string version) => Path.Combine(cacheRoot, appId, SafeName(version));

    private static string SafeName(string version)
    {
        var bad = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in version.Replace('/', '-').Replace('\\', '-'))
            if (Array.IndexOf(bad, c) < 0) sb.Append(c);
        var s = sb.ToString().Trim().TrimEnd('.');
        return s.Length == 0 ? "sem-versao" : s;
    }

    private static string HashFile(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f));
    }

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
