using System.Globalization;
using PS2Kit.Core.Client;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Apps;

/// <summary>
/// One catalog app: whether it is on the stick and which version (null when unknown), and the version "Instalar" brings
/// (<c>Latest</c>, null when no release is known yet). <c>Tested</c>: that version is the one tried with this PS2 Kit.
/// </summary>
/// <param name="Rebuilt">
/// With <paramref name="Tested"/>: the last answer of the source shows the tested version number with other bytes (built again),
/// and this computer has no copy of the tested file, so "Instalar" brings the rebuilt one. The screen then does not call it "tested".
/// </param>
public sealed record CatalogEntry(AppRecipe Recipe, bool OnStick, string? Version, string? Latest = null, DateTimeOffset? LatestDate = null,
    bool Tested = false, bool Rebuilt = false);

/// <summary>What the Apps tab shows: the stick's apps, the catalog, and one notice about the version lookup (or null).</summary>
public sealed record AppsSnapshot(IReadOnlyList<StickApp> OnStick, IReadOnlyList<CatalogEntry> Catalog, string? Notice);

/// <summary>
/// Ties release lookup, cache, stick status, install and the OPL kit together. Every download is checked before the first write to the stick.
/// <paramref name="newest"/> is the user's choice, read at each action: false (the default) installs the build tested with this PS2 Kit,
/// whose address and checksum are fixed in the recipe, and asks GitHub nothing; true installs whatever the project published last.
/// </summary>
/// <paramref name="superNintendo"/>: the Super Nintendo section is on (stage 14, hidden until the test on a PS2). Off, the emulator
/// recipe is not in the catalog, cannot be installed nor fetched, and the stick's Super Nintendo games are listed as plain apps, as before.
public sealed class AppCenter(IHttpSource http, string cacheRoot, Func<DateTimeOffset> now, AppRecipeSet? recipes = null, Func<bool>? newest = null,
    bool superNintendo = false, IAppCoverMaker? covers = null)
{
    /// <summary>
    /// The downloads fill the progress up to this fraction; at or above it the stick is being written. Only the downloads can be
    /// cancelled: a half-written install (an ELF without its title.cfg or conf_apps.cfg line) is worse than waiting a few seconds.
    /// </summary>
    public const double DownloadShare = 0.95;

    private static string WriteFailText => Texts.AppCenter_WriteFailText;
    private static string RemoveFailText => Texts.AppCenter_RemoveFailText;
    private static string CacheFailText => Texts.AppCenter_CacheFailText;
    private static string LanguageSuffix => Texts.AppCenter_LanguageSuffix;

    /// <summary>Said after an install in "versão testada" of an app whose recipe has no tested build: the newest one went in.</summary>
    public static string NoTestedText => Texts.AppCenter_NoTestedText;

    /// <summary>"Procurar versões novas" while the tested builds are the ones installed: which apps have something newer, and how to get it.</summary>
    public static string NewerThanTestedText(IReadOnlyList<string> titles) =>
        TextFormat.With(Texts.AppCenter_NewerThanTestedText, string.Join(", ", titles), AppDownloader.NewestOptionName);

    /// <summary>Said after an install where the user accepted the newest build because the tested one is gone from its source.</summary>
    public static string NewestInsteadText => Texts.AppCenter_NewestInsteadText;

    private bool Newest => newest?.Invoke() ?? false;

    /// <summary>The recipe as this action uses it: pointing at the tested build, unless the user asked for the newest (or there is no tested one).</summary>
    private static AppRecipe Effective(AppRecipe recipe, bool newestWanted) => newestWanted ? recipe : recipe.Pinned();

    private readonly AppRecipeSet _recipes = recipes ?? AppRecipeSet.LoadDefault();
    private readonly ReleaseClient _releases = new(http, Path.Combine(cacheRoot, "releases.json"), now);
    private readonly AppDownloader _downloader = new(http, cacheRoot);
    /// <summary>Null when nothing draws covers (tests of the Core): then no cover is written.</summary>
    private readonly AppCovers? _covers = covers is null ? null : new AppCovers(http, cacheRoot, covers);

    /// <summary>
    /// How long the whole version lookup of <see cref="ReadAsync"/> may take. A network that accepts the connection and never
    /// answers would otherwise hold the Apps tab for minutes (attempts and timeouts of each lookup, one after the other).
    /// </summary>
    public TimeSpan LookupBudget { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Apps of the catalog (not the language pack), in the order of apps-sources.json.</summary>
    public IReadOnlyList<AppRecipe> Catalog => _recipes.Apps.Where(a => a.Kind == AppKind.App && Shown(a)).ToList();

    /// <summary>False only for the emulator recipe while the Super Nintendo section is hidden.</summary>
    private bool Shown(AppRecipe recipe) => superNintendo || !recipe.Id.Equals(Snes.SnesEmulator.RecipeId, StringComparison.OrdinalIgnoreCase);

    /// <summary>A recipe this action may use: an unknown id or the hidden emulator is refused as unknown.</summary>
    private AppRecipe Visible(string appId)
    {
        var recipe = _recipes.Get(appId);
        return Shown(recipe) ? recipe : throw new InvalidOperationException(TextFormat.With(Texts.AppRecipe_Get, appId));
    }

    /// <summary>The emulator builds this program accepts as the launcher of a Super Nintendo game.</summary>
    public IReadOnlySet<string> SnesEmulatorSha256 => Snes.SnesEmulator.KnownSha256(_recipes);

    /// <summary>
    /// One file of an app, downloaded and checked into the cache when missing (as "Instalar" does, before any write); the path of
    /// the checked copy. Used for the emulator every Super Nintendo game gets a copy of.
    /// </summary>
    public async Task<string> GetFileAsync(string appId, string fileName, CancellationToken ct, IProgress<double>? progress = null)
    {
        var recipe = Visible(appId);
        var package = await DownloadAsync(Effective(recipe, Newest), ct, progress).ConfigureAwait(false);
        return package.Files.TryGetValue(fileName, out var path) && File.Exists(path)
            ? path
            : throw new AppDownloadException(CacheFailText);
    }

    public async Task<AppsSnapshot> ReadAsync(string root, bool checkOnline, bool force, CancellationToken ct)
    {
        string? notice = null;
        var newestWanted = Newest;
        var versions = new List<AppVersions>();
        var releases = new Dictionary<string, ReleaseInfo?>();
        var effective = Catalog.Select(r => Effective(r, newestWanted)).ToList();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (checkOnline) budget.CancelAfter(LookupBudget);
        var online = checkOnline;
        foreach (var recipe in effective)
        {
            ReleaseInfo? release = null;
            if (online)
            {
                try
                {
                    var check = await _releases.GetAsync(recipe, force, budget.Token).ConfigureAwait(false);
                    release = check.Release;
                    notice ??= check.Notice;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // The time for the lookup ran out (not a cancel from the caller): same as no answer from the network.
                    // What is saved on this computer is shown, for this app and the ones still to ask about.
                    online = false;
                    notice ??= ReleaseClient.OfflineText;
                }
            }
            if (!online) release = _releases.Cached(recipe);
            releases[recipe.Id] = release;
            versions.Add(VersionsOf(recipe, release));
        }

        // Only the user's own "Procurar versões novas" asks GitHub while the tested builds are the ones installed: opening the tab never does.
        if (!newestWanted && online && force)
            notice ??= await NewerThanTestedAsync(budget.Token, ct).ConfigureAwait(false);

        var sha = superNintendo ? SnesEmulatorSha256 : null;
        var onStick = StickApps.Read(root, _recipes.Apps.Where(Shown).ToList(), versions,
            sha is null ? null : dir => Snes.SnesOnStick.ReadFolder(root, dir, sha) is not null);
        var catalog = effective.Select(r =>
        {
            var found = onStick.FirstOrDefault(a => r.Id.Equals(a.AppId, StringComparison.OrdinalIgnoreCase));
            releases.TryGetValue(r.Id, out var release);
            return new CatalogEntry(r, found is not null, found?.InstalledVersion,
                string.IsNullOrWhiteSpace(release?.Version) ? null : release.Version, release?.Date, r.IsTestedPin,
                r.IsTestedPin && RebuiltAtSource(r));
        }).ToList();
        return new AppsSnapshot(onStick, catalog, notice);
    }

    /// <summary>
    /// What is already known, with no request: the source last announced the tested version number with another checksum
    /// (see <see cref="SameVersionPublishedAsync"/>) and the tested file is not kept on this computer.
    /// </summary>
    private bool RebuiltAtSource(AppRecipe pinned)
    {
        var recipe = _recipes.Apps.FirstOrDefault(a => a.Id.Equals(pinned.Id, StringComparison.OrdinalIgnoreCase));
        if (recipe is not { ReleaseApi: not null, Tested: { Version.Length: > 0 } tested } || tested.Version.Contains('/')) return false;
        if (_releases.Cached(recipe) is not { } known || !known.Version.Equals(tested.Version, StringComparison.Ordinal)) return false;
        var asset = known.Assets.FirstOrDefault(a => a.Name.Equals(recipe.Asset, StringComparison.OrdinalIgnoreCase));
        if (asset is not { Sha256.Length: > 0 } || asset.Sha256.Equals(tested.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
        return !_downloader.Known(recipe.Id).Any(k => tested.Sha256.Equals(k.AssetSha256, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Asks GitHub (forced) about the apps that have a tested build and says which ones have another build published now; null when none.</summary>
    private async Task<string?> NewerThanTestedAsync(CancellationToken budget, CancellationToken ct)
    {
        string? trouble = null;
        var titles = new List<string>();
        foreach (var recipe in Catalog.Where(r => r is { ReleaseApi: not null, Tested: not null }))
        {
            try
            {
                var check = await _releases.GetAsync(recipe, true, budget).ConfigureAwait(false);
                trouble ??= check.Notice;
                // What the cache still holds after a failed lookup says nothing about today.
                if (check.Notice is not null) continue;
                var asset = check.Release?.Assets.FirstOrDefault(a => a.Name.Equals(recipe.Asset, StringComparison.OrdinalIgnoreCase));
                if (asset is { Sha256.Length: > 0 } && !asset.Sha256.Equals(recipe.Tested!.Sha256, StringComparison.OrdinalIgnoreCase))
                    titles.Add(string.IsNullOrWhiteSpace(check.Release!.Version) ? recipe.Title : $"{recipe.Title} ({check.Release.Version})");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                trouble ??= ReleaseClient.OfflineText;
                break;
            }
        }
        return titles.Count > 0 ? NewerThanTestedText(titles) : trouble;
    }

    /// <param name="newestIfTestedGone">
    /// The user's "yes" to the question the screen asks after a <see cref="TestedGoneException"/>: for this one install, an app
    /// whose tested build is gone from its source gets the newest instead (the old way: lookup, cache, same checks). The setting
    /// is not changed, and a tested build that can still be had (from the source or from this computer) is still the one installed.
    /// </param>
    public async Task<string> InstallAsync(string root, string appId, bool withLanguage, CancellationToken ct, IProgress<double>? progress = null,
        bool newestIfTestedGone = false)
    {
        var newestWanted = Newest;
        var recipe = Visible(appId);
        if (recipe.Kind != AppKind.App)
            throw new InvalidOperationException(TextFormat.With(Texts.AppCenter_InstallAsync, recipe.Title));
        RequireStick(root);

        // A package that goes along (NHDDL takes Neutrino): it must be a part, in the same folder; a wrong recipe is refused before any download.
        var companion = recipe.With is { } withId ? _recipes.Get(withId) : null;
        if (companion is not null && (companion.Kind != AppKind.Part || !companion.Folder.Equals(recipe.Folder, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(TextFormat.With(Texts.AppCenter_InstallAsync2, recipe.Title));

        // Everything is downloaded and checked first; only then does the first byte go to the stick.
        var language = withLanguage && recipe.Id.Equals("opl", StringComparison.OrdinalIgnoreCase)
            ? _recipes.Get(OplLanguage.Current.RecipeId)
            : null;
        // The downloads fill the bar up to DownloadShare; the language pack is tiny, so the app gets most of it. A companion gets half.
        var appShare = language is not null ? 0.85 : companion is not null ? 0.5 : DownloadShare;
        var fetch = new Fetch(this, newestWanted, newestIfTestedGone, ct);
        var got = await fetch.GetAsync(recipe, Slice(progress, 0, appShare)).ConfigureAwait(false);
        var gotCompanion = companion is null ? null : await fetch.GetAsync(companion, Slice(progress, appShare, DownloadShare)).ConfigureAwait(false);
        var gotLanguage = language is null ? null : await fetch.GetAsync(language, Slice(progress, appShare, DownloadShare)).ConfigureAwait(false);
        fetch.ThrowIfTestedGone();   // one refusal for the whole install, before anything is written
        var package = got!;
        var languagePackage = gotLanguage;

        await OnStickAsync(root, WriteFailText, async () =>
        {
            RequireStick(root);
            // The companion first: the app's own files, and its title.cfg last of all, only once everything else is there,
            // so a new install cut in the middle never shows in the OPL as an app.
            if (companion is not null && gotCompanion is not null)
                await AppInstaller.InstallAsync(root, companion, gotCompanion, CancellationToken.None).ConfigureAwait(false);
            await AppInstaller.InstallAsync(root, recipe, package, CancellationToken.None).ConfigureAwait(false);
            if (language is not null && languagePackage is not null)
                await AppInstaller.InstallAsync(root, language, languagePackage, CancellationToken.None).ConfigureAwait(false);
        }).ConfigureAwait(false);
        // The cover beside the app in the OPL list: after everything else, and never a reason for the install to fail.
        if (_covers is not null && recipe.Boot is { } bootFile)
            await _covers.TryWriteAsync(root, recipe.Title, bootFile, recipe.Logo, CancellationToken.None).ConfigureAwait(false);
        progress?.Report(1);

        var text = package.FromCache
            ? FromCacheText(package)
            : TextFormat.With(Texts.AppCenter_InstallAsync3, recipe.Title, package.Version);
        if (companion is not null && gotCompanion is not null)
            text += TextFormat.With(Texts.AppCenter_InstallAsync4, companion.Title, gotCompanion.Version);
        if (languagePackage is { FromCache: true } && !package.FromCache)
            text += TextFormat.With(Texts.AppCenter_InstallAsync5, DateText(languagePackage), CauseText(languagePackage));
        // The tested build was asked for and this recipe has none: the newest went in, and the user is told.
        if (!newestWanted && !recipe.Pinned().IsTestedPin && recipe.ReleaseApi is not null) text += " " + NoTestedText;
        if (fetch.UsedNewest) text += " " + NewestInsteadText;
        if (fetch.UsedRebuilt) text += " " + string.Format(RebuiltText, string.Join(", ", fetch.RebuiltTitles));
        return languagePackage is null ? text : text + LanguageSuffix;
    }

    public async Task<string> InstallLocalAsync(string root, string elfPath, string name, CancellationToken ct)
    {
        await OnStickAsync(root, WriteFailText, () => AppInstaller.InstallLocalAsync(root, elfPath, name, CancellationToken.None)).ConfigureAwait(false);
        var title = name.Replace("\r", "").Replace("\n", "").Trim();
        if (_covers is not null)
            await _covers.TryWriteAsync(root, title, AppNames.FileName(Path.GetFileName(elfPath)), null, CancellationToken.None).ConfigureAwait(false);
        return TextFormat.With(Texts.AppCenter_InstallLocalAsync, title);
    }

    public void Remove(string root, StickApp app)
    {
        try { AppInstaller.Remove(root, app); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(Directory.Exists(root) ? RemoveFailText : StickGameEdits.StickMissingText);
        }
        // The cover goes with the app, unless another app on the stick has a boot file of the same name (OPL shows one cover for both).
        if (app.Folder is not null && Path.GetFileName(app.Boot) is { Length: > 0 } boot && !AnotherAppBootsWith(root, boot))
            AppCovers.TryRemove(root, boot);
    }

    /// <summary>Said when the leftover folder of an app could not be deleted (open in a window, protected stick).</summary>
    public static string LeftoverFailText => Texts.AppCenter_LeftoverFailText;

    /// <summary>The folder the catalog app <paramref name="appId"/> left in the root of the stick; null when there is none.</summary>
    public LeftoverFound? FindLeftover(string root, string appId) => AppInstaller.FindLeftover(root, _recipes.Get(appId));

    /// <summary>Deletes the folder the catalog app <paramref name="appId"/> left in the root of the stick, with every guard of <see cref="AppInstaller.RemoveLeftover"/>.</summary>
    public void RemoveLeftover(string root, string appId)
    {
        var recipe = _recipes.Get(appId);
        try { AppInstaller.RemoveLeftover(root, recipe); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(Directory.Exists(root) ? LeftoverFailText : StickGameEdits.StickMissingText);
        }
    }

    /// <param name="newestIfTestedGone">Same as in <see cref="InstallAsync"/>: the user's "yes", for this one kit.</param>
    /// <param name="withLanguage">
    /// Whether the language file of the OPL goes in the kit. Null follows the language of the program
    /// (<see cref="OplLanguage.IsOffered"/>): a program in English builds the kit without one.
    /// </param>
    public async Task<string> BuildKitAsync(string root, CancellationToken ct, IProgress<double>? progress = null, bool newestIfTestedGone = false,
        bool? withLanguage = null)
    {
        RequireStick(root);
        var wantsLanguage = withLanguage ?? OplLanguage.IsOffered;
        var fetch = new Fetch(this, Newest, newestIfTestedGone, ct);
        var gotOpl = await fetch.GetAsync(_recipes.Get("opl"), Slice(progress, 0, 0.4)).ConfigureAwait(false);
        var gotWl = await fetch.GetAsync(_recipes.Get("wlaunchelf"), Slice(progress, 0.4, wantsLanguage ? 0.8 : DownloadShare)).ConfigureAwait(false);
        var gotLang = wantsLanguage
            ? await fetch.GetAsync(_recipes.Get(OplLanguage.Current.RecipeId), Slice(progress, 0.8, DownloadShare)).ConfigureAwait(false)
            : null;
        fetch.ThrowIfTestedGone();   // one refusal naming every app, before anything is written
        var (opl, wl, lang) = (gotOpl!, gotWl!, gotLang);

        await OplKit.WriteAsync(root, opl, wl, lang, CancellationToken.None).ConfigureAwait(false);
        progress?.Report(1);

        var text = TextFormat.With(Texts.AppCenter_BuildKitAsync, OplKit.FolderName);
        var reason = new[] { opl, wl, lang }.FirstOrDefault(p => p is { FromCache: true })?.FallbackReason;
        if (fetch.UsedNewest) text += " " + string.Format(KitNewestText, string.Join(", ", fetch.NewestTitles));
        if (fetch.UsedRebuilt) text += " " + string.Format(RebuiltText, string.Join(", ", fetch.RebuiltTitles));
        return reason is null ? text : text + " " + reason;
    }

    /// <summary>Said after a kit where the user accepted the newest build of the apps named in {0}.</summary>
    public static string KitNewestText => Texts.AppCenter_KitNewestText;

    /// <summary>
    /// Said when the source published the file of the apps named in {0} again under the tested version number (a rolling
    /// "latest" tag rebuilt): it went in without a question, and the user is told.
    /// </summary>
    public static string RebuiltText => Texts.AppCenter_RebuiltText;

    /// <summary>
    /// True when what the source publishes now carries the very version number that was tested: the same version built again,
    /// with other bytes. Asked of GitHub at that moment; any trouble in the lookup is a "no" (the question is asked as before).
    /// A version that is only a date (no number in the file names) never counts: two builds of one day are not the same build.
    /// </summary>
    private async Task<bool> SameVersionPublishedAsync(AppRecipe recipe, CancellationToken ct)
    {
        if (recipe.ReleaseApi is null || recipe.Tested is not { Version.Length: > 0 } tested || tested.Version.Contains('/')) return false;
        var check = await _releases.GetAsync(recipe, true, ct).ConfigureAwait(false);
        return check.Notice is null && check.Release is { } release && release.Version.Equals(tested.Version, StringComparison.Ordinal);
    }

    /// <summary>
    /// The downloads of one action. A tested build that is gone from its source does not stop the others: they are all tried,
    /// so one refusal names every app, or, once the user said yes, each of them gets the newest instead. The same version
    /// published again by the source (see <see cref="SameVersionPublishedAsync"/>) is not "gone": it goes in without a question.
    /// </summary>
    private sealed class Fetch(AppCenter center, bool newestWanted, bool newestIfTestedGone, CancellationToken ct)
    {
        private readonly List<(AppRecipe Recipe, TestedGoneException Error)> _gone = new();
        private readonly List<string> _newestTitles = new();
        private readonly List<string> _rebuiltTitles = new();

        public bool UsedNewest => _newestTitles.Count > 0;
        public IReadOnlyList<string> NewestTitles => _newestTitles;
        public bool UsedRebuilt => _rebuiltTitles.Count > 0;
        public IReadOnlyList<string> RebuiltTitles => _rebuiltTitles;

        /// <summary>The package, or null when the tested build is gone and the newest was not allowed (see <see cref="ThrowIfTestedGone"/>).</summary>
        public async Task<AppPackage?> GetAsync(AppRecipe recipe, IProgress<double>? progress)
        {
            try { return await center.DownloadAsync(Effective(recipe, newestWanted), ct, progress).ConfigureAwait(false); }
            catch (TestedGoneException e)
            {
                var rebuilt = await center.SameVersionPublishedAsync(recipe, ct).ConfigureAwait(false);
                if (!rebuilt && !newestIfTestedGone)
                {
                    _gone.Add((recipe, e));
                    return null;
                }
                var package = await center.DownloadAsync(recipe, ct, progress).ConfigureAwait(false);
                // The language pack comes from the same place as its app: naming the app is enough.
                var titles = rebuilt ? _rebuiltTitles : _newestTitles;
                if (recipe.Kind == AppKind.App || (_rebuiltTitles.Count == 0 && _newestTitles.Count == 0)) titles.Add(recipe.Title);
                return package;
            }
        }

        public void ThrowIfTestedGone()
        {
            if (_gone.Count == 0) return;
            // The language pack comes from the same place as its app: naming the app is enough.
            var named = _gone.Any(g => g.Recipe.Kind == AppKind.App) ? _gone.Where(g => g.Recipe.Kind == AppKind.App).ToList() : _gone;
            throw new TestedGoneException(string.Join(" ", named.Select(g => g.Error.Message)), named.SelectMany(g => g.Error.Apps).ToList())
            {
                ChecksumMismatch = _gone.All(g => g.Error.ChecksumMismatch),
            };
        }
    }

    /// <summary>Maps a 0..1 progress of one step onto the part <paramref name="from"/>..<paramref name="to"/> of the whole; a finished step (cache hit included) reports its end.</summary>
    private static IProgress<double>? Slice(IProgress<double>? whole, double from, double to) =>
        whole is null ? null : new SlicedProgress(whole, from, to);

    private sealed class SlicedProgress(IProgress<double> whole, double from, double to) : IProgress<double>
    {
        public void Report(double value) => whole.Report(from + (to - from) * Math.Clamp(value, 0, 1));
    }

    private async Task<AppPackage> DownloadAsync(AppRecipe recipe, CancellationToken ct, IProgress<double>? progress = null)
    {
        ct.ThrowIfCancellationRequested();   // a cancel is honoured between downloads, never once the stick is being written
        var check = await _releases.GetAsync(recipe, false, ct).ConfigureAwait(false);
        try { return await EnsureAsync(recipe, check, ct, progress).ConfigureAwait(false); }
        catch (AppDownloadException e) when (e.ChecksumMismatch && recipe.ReleaseApi is not null)
        {
            // GitHub re-uploads the assets of a rolling tag under the same address, so the answer cached for 24 h may be stale:
            // ask again (the ETag turns "nothing changed" into a small 304, which still counts in the hourly limit when
            // there is no login) and try once more with what it says now.
            var fresh = await _releases.GetAsync(recipe, true, ct).ConfigureAwait(false);
            if (fresh.Release is null || SameAsset(recipe, check.Release, fresh.Release)) throw;
            return await EnsureAsync(recipe, fresh, ct, progress).ConfigureAwait(false);
        }
    }

    private async Task<AppPackage> EnsureAsync(AppRecipe recipe, ReleaseCheck check, CancellationToken ct, IProgress<double>? progress)
    {
        try
        {
            var package = await _downloader.EnsureAsync(recipe, check.Release, ct, check, progress).ConfigureAwait(false);
            progress?.Report(1);   // a copy already on this computer downloads nothing: the step is done all the same
            return package;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new AppDownloadException(CacheFailText); }
    }

    private static bool SameAsset(AppRecipe recipe, ReleaseInfo? before, ReleaseInfo after)
    {
        var a = before?.Assets.FirstOrDefault(x => x.Name.Equals(recipe.Asset, StringComparison.OrdinalIgnoreCase));
        var b = after.Assets.FirstOrDefault(x => x.Name.Equals(recipe.Asset, StringComparison.OrdinalIgnoreCase));
        return a is not null && b is not null && a.Size == b.Size
            && string.Equals(a.Sha256, b.Sha256, StringComparison.OrdinalIgnoreCase) && a.Url == b.Url;
    }

    /// <summary>Runs a stick write and turns disk trouble into a message that says what to do (stick gone: the "put it back" text).</summary>
    private static async Task OnStickAsync(string root, string failText, Func<Task> write)
    {
        try { await write().ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(Directory.Exists(root) ? failText : StickGameEdits.StickMissingText);
        }
    }

    private static bool AnotherAppBootsWith(string root, string boot)
    {
        try
        {
            var apps = Path.Combine(root, "APPS");
            return Directory.Exists(apps) && Directory.EnumerateDirectories(apps).Any(d => File.Exists(Path.Combine(d, boot)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }   // cannot tell: the cover stays
    }

    private static void RequireStick(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);
    }

    private static string DateText(AppPackage package) =>
        package.Date is { } d ? $" (de {d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)})" : "";

    private static string CauseText(AppPackage package) => package.Kind switch
    {
        FallbackKind.RateLimited => Texts.AppCenter_CauseText,
        FallbackKind.GitHubError => LowerFirst(ReleaseClient.GitHubTrouble(package.HttpStatus).TrimEnd('.')),
        _ => Texts.AppCenter_CauseText2,
    };

    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    /// <summary>Message for a version that came from the cache; the cause (no internet, GitHub error, rate limit) comes from data, not text.</summary>
    private static string FromCacheText(AppPackage package)
    {
        var date = DateText(package);
        return package.Kind switch
        {
            FallbackKind.RateLimited => TextFormat.With(Texts.AppCenter_FromCacheText, date),
            FallbackKind.GitHubError => TextFormat.With(Texts.AppCenter_FromCacheText2, ReleaseClient.GitHubTrouble(package.HttpStatus)[..^1], date),
            _ => TextFormat.With(Texts.AppCenter_FromCacheText3, date),
        };
    }

    private AppVersions VersionsOf(AppRecipe recipe, ReleaseInfo? release)
    {
        var known = _downloader.Known(recipe.Id);
        KnownVersion? current = null;
        if (release is not null)
        {
            var asset = release.Assets.FirstOrDefault(a => a.Name.Equals(recipe.Asset, StringComparison.OrdinalIgnoreCase));
            if (asset is { Sha256.Length: > 0 } && recipe.Boot is not null
                && asset.Name.Equals(recipe.Boot, StringComparison.OrdinalIgnoreCase))
                current = new KnownVersion(release.Version, release.Date, new Dictionary<string, string> { [recipe.Boot] = asset.Sha256 }, asset.Sha256);
            else
                current = known.FirstOrDefault(k => k.Version == release.Version && SameBuild(k.AssetSha256, asset?.Sha256));
        }
        else if (known.Count > 0)
        {
            current = known[0];   // no release known at all: the newest downloaded one is the best guess
        }
        // Another build under the same version name (a date, for wLaunchELF) is an older one, not the current.
        var others = known.Where(k => current is null || k.Version != current.Version || !SameBuild(k.AssetSha256, current.AssetSha256)).ToList();
        if (recipe.IsTestedPin)
        {
            // The tested build is the current one: what came out after it is not "old" ("Atualizar" must not put an older build
            // in its place). A build with no date cannot be told apart, so it counts as newer: nothing is offered for it.
            var testedDate = recipe.Tested!.Date;
            var newer = others.Where(k => k.Date is not { } d || testedDate is not { } t || d > t).ToList();
            return new AppVersions(recipe.Id, current, others.Except(newer).ToList(), newer);
        }
        // The newest is wanted: the tested build is known by its checksum even when this computer never downloaded it.
        if (recipe is { ReleaseApi: not null, Boot: not null, Tested: { } tested } && recipe.Asset.Equals(recipe.Boot, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(current?.AssetSha256, tested.Sha256, StringComparison.OrdinalIgnoreCase)
            && !others.Any(k => string.Equals(k.AssetSha256, tested.Sha256, StringComparison.OrdinalIgnoreCase)))
        {
            var pinned = new KnownVersion(tested.Version, tested.Date, new Dictionary<string, string> { [recipe.Boot] = tested.Sha256 }, tested.Sha256);
            // With nothing else known it is the best guess of the current one; it is "old" only beside a build known to be later.
            if (current is null) current = pinned;
            else if (current.Date is { } c && tested.Date is { } t && c > t) others.Add(pinned);
        }
        return new AppVersions(recipe.Id, current, others);
    }

    /// <summary>Same build when both checksums are known and equal; an unknown one (an older cache) counts as the same.</summary>
    private static bool SameBuild(string? a, string? b) =>
        string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
