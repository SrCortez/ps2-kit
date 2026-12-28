using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Apps;

/// <summary>
/// "Versão testada" (the default) against "a mais nova" (the user's choice): the tested build has its address, size and checksum
/// fixed in the recipe, so nothing is asked of the GitHub API; the newest goes the old way (lookup, cache, ETag).
/// </summary>
public class TestedVersionTests : IDisposable
{
    private const string OplApi = "https://api.github.com/repos/ps2homebrew/Open-PS2-Loader/releases/tags/latest";
    private const string WlApi = "https://api.github.com/repos/ps2homebrew/wLaunchELF/releases/tags/latest";
    private const string OplUrl = "https://github.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/OPNPS2LD.ELF";
    private const string LangUrl = "https://github.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/OPNPS2LD-LANGS.7z";
    private const string WlUrl = "https://github.com/ps2homebrew/wLaunchELF/releases/download/latest/BOOT.ELF";

    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset TestedDate = new(2026, 12, 3, 16, 8, 38, TimeSpan.Zero);

    private static readonly byte[] TestedOpl = Elf("opl-testado");
    private static readonly byte[] TestedWl = Elf("wl-testado");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "stick");
    private string Other => Path.Combine(_dir, "outro");
    private string Cache => Path.Combine(_dir, "cache", "apps");

    /// <summary>The choice of Configurações: false is "versão testada" (the default), true is "a mais nova".</summary>
    private bool _newest;

    public TestedVersionTests()
    {
        Directory.CreateDirectory(Stick);
        Directory.CreateDirectory(Other);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static byte[] Elf(string tag) => [0x7F, 0x45, 0x4C, 0x46, .. Encoding.ASCII.GetBytes(tag)];
    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    private static byte[] Lang7z()
    {
        using var r = typeof(TestedVersionTests).Assembly.GetManifestResourceStream("apps/langs-sample.7z")!;
        using var ms = new MemoryStream();
        r.CopyTo(ms);
        return ms.ToArray();
    }

    private static TestedRelease Tested(string version, string url, byte[] body) => new(version, TestedDate, url, body.Length, Sha(body));

    /// <summary>The three recipes of the program, with test bytes as their tested builds; <paramref name="oplTested"/> false leaves OPL without one.</summary>
    private static AppRecipeSet Recipes(bool oplTested = true) => new(
    [
        new AppRecipe("opl", AppKind.App, "Open PS2 Loader", "Abre os jogos.", "fonte", "OPL", "OPNPS2LD.ELF", OplApi, "OPNPS2LD.ELF",
            null, null, null, null, null, ["OPNPS2LD.ELF"], null, oplTested ? Tested("1.2.0 Beta 2271", OplUrl, TestedOpl) : null),
        new AppRecipe("opl-lang", AppKind.Language, "Português do Brasil para o OPL", "Traduz.", "fonte", "LNG", null, OplApi, "OPNPS2LD-LANGS.7z",
            null, null, null, null, ".zip", ["lang_Portuguese_BR.lng", "font_Portuguese_BR.ttf"], null, Tested("1.2.0 Beta 2271", LangUrl, Lang7z())),
        new AppRecipe("wlaunchelf", AppKind.App, "wLaunchELF", "Arquivos.", "fonte", "wLaunchELF", "BOOT.ELF", WlApi, "BOOT.ELF",
            null, null, null, null, null, ["BOOT.ELF"], null, Tested("03/12/2026", WlUrl, TestedWl)),
    ]);

    private AppCenter Center(FakeHttpSource http, AppRecipeSet? recipes = null) => new(http, Cache, () => Now, recipes ?? Recipes(), () => _newest);

    /// <summary>A server that hands out the tested files at their fixed addresses, and nothing else (the API answers 404).</summary>
    private static FakeHttpSource TestedFiles() => new FakeHttpSource()
        .Respond(OplUrl, 200, TestedOpl).Respond(LangUrl, 200, Lang7z()).Respond(WlUrl, 200, TestedWl);

    private static string Asset(string name, string url, byte[] body, string date) =>
        $$"""{"name":"{{name}}","size":{{body.Length}},"browser_download_url":"{{url}}","digest":"sha256:{{Sha(body).ToLowerInvariant()}}","updated_at":"{{date}}T00:00:00Z"}""";

    /// <summary>The project publishes another build: the API announces it and the same addresses now hand out the new bytes.</summary>
    private static void Publish(FakeHttpSource http, byte[] opl, byte[] wl, string date)
    {
        var lang = Lang7z();
        http.Respond(OplApi, 200, "{\"assets\":[" + Asset("OPNPS2LD.ELF", OplUrl, opl, date) + "," + Asset("OPNPS2LD-LANGS.7z", LangUrl, lang, date) + "]}");
        http.Respond(OplUrl, 200, opl);
        http.Respond(LangUrl, 200, lang);
        http.Respond(WlApi, 200, "{\"assets\":[" + Asset("BOOT.ELF", WlUrl, wl, date) + "]}");
        http.Respond(WlUrl, 200, wl);
    }

    private static bool AskedTheApi(FakeHttpSource http) => http.Requested.Any(u => u.Host == "api.github.com");

    private void PutOnStick(byte[] elf)
    {
        var dir = Path.Combine(Stick, "APPS", "OPL");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "OPNPS2LD.ELF"), elf);
        File.WriteAllText(Path.Combine(dir, "title.cfg"), "title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n");
    }

    // ---- install

    [Fact]
    public async Task By_default_the_tested_version_is_installed_without_asking_the_api()
    {
        var http = TestedFiles();

        var text = await Center(http).InstallAsync(Stick, "opl", true, default);

        Assert.StartsWith("Instalei o Open PS2 Loader (1.2.0 Beta 2271) no pendrive.", text);
        Assert.DoesNotContain(AppCenter.NoTestedText, text);
        Assert.Equal(TestedOpl, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
        Assert.True(File.Exists(Path.Combine(Stick, "LNG", "lang_Portuguese_BR.lng")));
        Assert.False(AskedTheApi(http));
        Assert.Equal(2, http.GetCalls);   // the program and the language pack, nothing else
    }

    [Fact]
    public async Task A_center_made_without_the_choice_installs_the_tested_version()
    {
        var http = TestedFiles();
        var center = new AppCenter(http, Cache, () => Now, Recipes());

        await center.InstallAsync(Stick, "wlaunchelf", false, default);

        Assert.Equal(TestedWl, File.ReadAllBytes(Path.Combine(Stick, "APPS", "wLaunchELF", "BOOT.ELF")));
        Assert.False(AskedTheApi(http));
    }

    [Fact]
    public async Task The_tested_version_already_downloaded_installs_with_no_request_at_all()
    {
        await Center(TestedFiles()).InstallAsync(Other, "opl", true, default);

        var silent = FakeHttpSource.Offline();
        var text = await Center(silent).InstallAsync(Stick, "opl", true, default);

        Assert.StartsWith("Instalei o Open PS2 Loader (1.2.0 Beta 2271) no pendrive.", text);
        Assert.Equal(0, silent.GetCalls);
    }

    [Fact]
    public async Task Other_bytes_at_the_fixed_address_are_refused_and_the_message_says_what_to_do()
    {
        var http = TestedFiles().Respond(OplUrl, 200, Elf("outra-versao"));

        var e = await Assert.ThrowsAsync<TestedGoneException>(() => Center(http).InstallAsync(Stick, "opl", false, default));

        Assert.True(e.ChecksumMismatch);
        Assert.Equal([new TestedGoneApp("Open PS2 Loader", "1.2.0 Beta 2271")], e.Apps);
        Assert.Contains("OPNPS2LD.ELF baixado não é o da versão testada e foi apagado", e.Message);
        Assert.Contains("(1.2.0 Beta 2271)", e.Message);
        Assert.Contains($"marque \"{AppDownloader.NewestOptionName}\" em Configurações > Apps", e.Message);
        Assert.Contains("versão mais nova do PS2 Kit", e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
        Assert.Equal(1, http.Requested.Count(u => u.ToString() == OplApi));        // asked once: is it the tested version built again?
        Assert.Equal(1, http.Requested.Count(u => u.ToString() == OplUrl));
        Assert.False(Directory.Exists(Path.Combine(Cache, "opl")) && Directory.GetDirectories(Path.Combine(Cache, "opl")).Length > 0);
    }

    [Fact]
    public async Task A_file_bigger_than_the_tested_one_is_refused_the_same_way()
    {
        var http = TestedFiles().Respond(WlUrl, 200, [.. TestedWl, 1, 2, 3]);

        var e = await Assert.ThrowsAsync<TestedGoneException>(() => Center(http).InstallAsync(Stick, "wlaunchelf", false, default));

        Assert.Equal([new TestedGoneApp("wLaunchELF", "03/12/2026")], e.Apps);
        Assert.Contains("não é o da versão testada", e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task A_tested_file_that_is_gone_is_refused_with_the_way_out_not_a_try_later()
    {
        var http = new FakeHttpSource();   // every address answers 404

        var e = await Assert.ThrowsAsync<TestedGoneException>(() => Center(http).InstallAsync(Stick, "opl", false, default));

        Assert.False(e.ChecksumMismatch);
        Assert.Equal([new TestedGoneApp("Open PS2 Loader", "1.2.0 Beta 2271")], e.Apps);
        Assert.StartsWith("A versão testada do Open PS2 Loader não está mais no endereço", e.Message);
        Assert.Contains(AppDownloader.NewestOptionName, e.Message);
        Assert.DoesNotContain("Tente de novo mais tarde", e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task Without_internet_another_downloaded_build_never_stands_in_for_the_tested_one()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("opl-novo"), Elf("wl-novo"), "2026-12-06");
        _newest = true;
        await Center(http).InstallAsync(Other, "opl", false, default);   // the cache now holds a newer build only

        _newest = false;
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => Center(FakeHttpSource.Offline()).InstallAsync(Stick, "opl", false, default));

        Assert.IsNotType<TestedGoneException>(e);   // network trouble is not "gone": the newest is not offered
        Assert.Contains("Confira a internet", e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task The_newest_choice_goes_back_to_the_lookup_and_installs_what_is_published_now()
    {
        var http = new FakeHttpSource();
        var neu = Elf("opl-novo");
        Publish(http, neu, Elf("wl-novo"), "2026-12-06");
        _newest = true;

        var text = await Center(http).InstallAsync(Stick, "opl", false, default);

        Assert.Equal("Instalei o Open PS2 Loader (06/12/2026) no pendrive.", text);
        Assert.Equal(neu, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
        Assert.Contains(http.Requested, u => u.ToString() == OplApi);
    }

    [Fact]
    public async Task The_choice_is_read_at_each_action()
    {
        var http = TestedFiles();
        var center = Center(http);
        await center.InstallAsync(Stick, "opl", false, default);
        Assert.Equal(TestedOpl, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));

        var neu = Elf("opl-novo");
        Publish(http, neu, Elf("wl-novo"), "2026-12-06");
        _newest = true;
        await center.InstallAsync(Stick, "opl", false, default);

        Assert.Equal(neu, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
    }

    [Fact]
    public async Task An_app_with_no_tested_version_gets_the_newest_and_the_text_says_so()
    {
        var http = new FakeHttpSource();
        var neu = Elf("opl-novo");
        Publish(http, neu, Elf("wl-novo"), "2026-12-06");

        var text = await Center(http, Recipes(oplTested: false)).InstallAsync(Stick, "opl", false, default);

        Assert.Equal("Instalei o Open PS2 Loader (06/12/2026) no pendrive. " + AppCenter.NoTestedText, text);
        Assert.Equal(neu, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
    }

    [Fact]
    public async Task The_kit_is_made_of_the_tested_versions_without_asking_the_api()
    {
        var http = TestedFiles();

        await Center(http).BuildKitAsync(Stick, default);

        Assert.Equal(TestedOpl, File.ReadAllBytes(Path.Combine(Stick, "KIT-OPL", "BOOT", "BOOT.ELF")));
        Assert.Equal(TestedWl, File.ReadAllBytes(Path.Combine(Stick, "KIT-OPL", "BOOT", "BOOT2.ELF")));
        Assert.False(AskedTheApi(http));
    }

    // ---- the lists of the Apps tab

    [Fact]
    public async Task The_catalog_shows_the_tested_version_and_opening_the_tab_asks_nothing()
    {
        var http = TestedFiles();

        var snap = await Center(http).ReadAsync(Stick, checkOnline: true, force: false, default);

        Assert.Equal(0, http.GetCalls);
        Assert.Null(snap.Notice);
        var opl = snap.Catalog.Single(c => c.Recipe.Id == "opl");
        Assert.True(opl.Tested);
        Assert.Equal("1.2.0 Beta 2271", opl.Latest);
        Assert.Equal(TestedDate, opl.LatestDate);
        Assert.True(snap.Catalog.Single(c => c.Recipe.Id == "wlaunchelf").Tested);
    }

    [Fact]
    public async Task With_the_newest_choice_the_catalog_shows_what_is_published_and_is_not_marked_tested()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("opl-novo"), Elf("wl-novo"), "2026-12-06");
        _newest = true;

        var snap = await Center(http).ReadAsync(Stick, true, false, default);

        var opl = snap.Catalog.Single(c => c.Recipe.Id == "opl");
        Assert.False(opl.Tested);
        Assert.Equal("06/12/2026", opl.Latest);
        Assert.True(AskedTheApi(http));
    }

    [Fact]
    public async Task The_tested_version_on_the_stick_is_up_to_date_even_on_a_computer_that_never_downloaded_it()
    {
        PutOnStick(TestedOpl);

        var snap = await Center(FakeHttpSource.Offline()).ReadAsync(Stick, false, false, default);

        var app = Assert.Single(snap.OnStick);
        Assert.Equal(AppState.UpToDate, app.State);
        Assert.Equal("1.2.0 Beta 2271", app.InstalledVersion);
    }

    [Fact]
    public async Task A_build_newer_than_the_tested_one_on_the_stick_is_not_offered_an_update()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("opl-novo"), Elf("wl-novo"), "2026-12-06");
        _newest = true;
        await Center(http).InstallAsync(Stick, "opl", false, default);   // the stick gets the build of 06/12, newer than the tested one

        _newest = false;
        var snap = await Center(FakeHttpSource.Offline()).ReadAsync(Stick, false, false, default);

        var app = Assert.Single(snap.OnStick);
        Assert.Equal(AppState.NewerThanTested, app.State);
        Assert.Equal("06/12/2026", app.InstalledVersion);
        Assert.Equal("1.2.0 Beta 2271", app.NewVersion);   // what "Reinstalar" would bring
    }

    [Fact]
    public async Task A_build_older_than_the_tested_one_on_the_stick_has_an_update()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("opl-antigo"), Elf("wl-antigo"), "2026-11-20");
        _newest = true;
        await Center(http).InstallAsync(Stick, "opl", false, default);

        _newest = false;
        var snap = await Center(FakeHttpSource.Offline()).ReadAsync(Stick, false, false, default);

        var app = Assert.Single(snap.OnStick);
        Assert.Equal(AppState.UpdateAvailable, app.State);
        Assert.Equal("1.2.0 Beta 2271", app.NewVersion);
        Assert.Equal(TestedDate, app.NewDate);
    }

    [Fact]
    public async Task With_the_newest_choice_the_tested_version_on_the_stick_has_an_update_once_a_later_one_is_published()
    {
        PutOnStick(TestedOpl);
        var http = new FakeHttpSource();
        Publish(http, Elf("opl-novo"), Elf("wl-novo"), "2026-12-06");
        _newest = true;

        var snap = await Center(http).ReadAsync(Stick, true, false, default);

        var app = Assert.Single(snap.OnStick);
        Assert.Equal(AppState.UpdateAvailable, app.State);
        Assert.Equal("1.2.0 Beta 2271", app.InstalledVersion);
        Assert.Equal("06/12/2026", app.NewVersion);
    }

    [Fact]
    public async Task With_the_newest_choice_and_nothing_known_the_tested_version_on_the_stick_is_not_called_old()
    {
        PutOnStick(TestedOpl);
        _newest = true;

        var snap = await Center(FakeHttpSource.Offline()).ReadAsync(Stick, false, false, default);

        Assert.Equal(AppState.UpToDate, Assert.Single(snap.OnStick).State);
    }

    // ---- "Procurar versões novas" while the tested versions are the ones installed

    [Fact]
    public async Task Looking_for_new_versions_says_which_apps_have_one_and_how_to_get_it()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("opl-novo"), TestedWl, "2026-12-06");   // a new OPL; wLaunchELF is still the tested build

        var snap = await Center(http).ReadAsync(Stick, checkOnline: true, force: true, default);

        Assert.Equal(AppCenter.NewerThanTestedText(["Open PS2 Loader (06/12/2026)"]), snap.Notice);
        Assert.Contains(AppDownloader.NewestOptionName, snap.Notice);
        Assert.True(snap.Catalog.Single(c => c.Recipe.Id == "opl").Tested);   // "Instalar" still brings the tested one
        Assert.Equal("1.2.0 Beta 2271", snap.Catalog.Single(c => c.Recipe.Id == "opl").Latest);
    }

    [Fact]
    public async Task Looking_for_new_versions_says_nothing_when_the_tested_ones_are_still_the_published_ones()
    {
        var http = new FakeHttpSource();
        Publish(http, TestedOpl, TestedWl, "2026-12-03");

        var snap = await Center(http).ReadAsync(Stick, true, true, default);

        Assert.Null(snap.Notice);
    }

    [Fact]
    public async Task Looking_for_new_versions_without_internet_says_so()
    {
        var snap = await Center(FakeHttpSource.Offline()).ReadAsync(Stick, true, true, default);

        Assert.Equal(ReleaseClient.OfflineText, snap.Notice);
        Assert.True(snap.Catalog.Single(c => c.Recipe.Id == "opl").Tested);
    }

    // ---- the recipes that ship

    [Fact]
    public void Every_recipe_that_asks_the_api_ships_with_a_tested_version_at_a_fixed_checksum()
    {
        foreach (var recipe in AppRecipeSet.LoadDefault().Apps.Where(a => a.ReleaseApi is not null))
        {
            var tested = recipe.Tested;
            Assert.NotNull(tested);
            Assert.False(string.IsNullOrWhiteSpace(tested.Version));
            Assert.NotNull(tested.Date);
            Assert.True(tested.Size > 0);
            Assert.Matches("^[0-9A-F]{64}$", tested.Sha256);
            var uri = new Uri(tested.Url);
            Assert.True(ReleaseClient.IsGitHubDownload(uri), tested.Url);
            Assert.EndsWith("/" + recipe.Asset, uri.AbsolutePath);

            var pinned = recipe.Pinned();
            Assert.True(pinned.IsTestedPin);
            Assert.Null(pinned.ReleaseApi);
            Assert.Equal(tested.Sha256, pinned.Sha256);
            Assert.Equal(tested.Size, pinned.Size);
            Assert.Equal(tested.Version, pinned.Version);
        }
    }

    [Fact]
    public async Task The_isr_tested_build_has_the_version_and_date_the_lookup_gives()
    {
        // The release "latest" of wLaunchELF ISR as GitHub listed it on 17/12/2026 (two of its ~40 files): the version is the date of
        // BOOT-EXFAT.ELF, since no file name carries a number. Equal values mean the tested and the newest ways share one cache folder.
        var isr = AppRecipeSet.LoadDefault().Get("wlaunchelf-isr");
        const string json = """
            {"assets":[
             {"name":"BOOT-EXFAT-DS34.ELF","size":371092,"digest":"sha256:182bc402c22f4e49ca42e1dbac857e2b062ab7494f3f7c5197a1af0bb5a67ae9",
              "updated_at":"2026-01-14T03:21:59Z","browser_download_url":"https://github.com/israpps/wLaunchELF_ISR/releases/download/latest/BOOT-EXFAT-DS34.ELF"},
             {"name":"BOOT-EXFAT.ELF","size":356052,"digest":"sha256:2254d5684904d42088421fc6ef6cf46299faa8c85e5764a3789de7108180a6d7",
              "updated_at":"2026-01-14T03:22:06Z","browser_download_url":"https://github.com/israpps/wLaunchELF_ISR/releases/download/latest/BOOT-EXFAT.ELF"}]}
            """;
        var http = new FakeHttpSource().Respond(isr.ReleaseApi!, 200, json);
        var check = await new ReleaseClient(http, Path.Combine(_dir, "releases.json"), () => Now).GetAsync(isr, false, default);

        var release = check.Release!;
        Assert.Equal(isr.Tested!.Version, release.Version);
        Assert.Equal(isr.Tested.Date, release.Date);
        var asset = release.Assets.Single(a => a.Name == isr.Asset);
        Assert.Equal(isr.Tested.Sha256, asset.Sha256);
        Assert.Equal(isr.Tested.Size, asset.Size);
        Assert.Equal(isr.Tested.Url, asset.Url.ToString());
    }

    [Fact]
    public void A_recipe_that_is_fixed_already_stays_as_it_is()
    {
        var cheat = AppRecipeSet.LoadDefault().Get("cheatdevice");
        Assert.Same(cheat, cheat.Pinned());
        Assert.False(cheat.IsTestedPin);
    }

    [Fact]
    public void The_program_and_its_language_pack_are_tested_as_the_same_version()
    {
        var set = AppRecipeSet.LoadDefault();
        Assert.Equal(set.Get("opl").Tested!.Version, set.Get("opl-lang").Tested!.Version);
    }

    // ---- the tested version is gone from its source: the newest only with the user's "yes", for that one time

    [Fact]
    public async Task With_the_users_yes_the_newest_goes_in_for_that_one_install_by_the_old_way()
    {
        var http = new FakeHttpSource();
        var neu = Elf("opl-novo");
        Publish(http, neu, Elf("wl-novo"), "2026-12-06");   // the project published over the tested files
        var center = Center(http);
        await Assert.ThrowsAsync<TestedGoneException>(() => center.InstallAsync(Stick, "opl", true, default));
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
        Assert.Equal(1, http.Requested.Count(u => u.ToString() == OplApi));   // refusing asks once whether it is the same version

        var text = await center.InstallAsync(Stick, "opl", true, default, newestIfTestedGone: true);

        Assert.StartsWith("Instalei o Open PS2 Loader (06/12/2026) no pendrive. " + AppCenter.NewestInsteadText, text);
        Assert.Equal(neu, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
        Assert.Contains(http.Requested, u => u.ToString() == OplApi);
        Assert.False(_newest);                              // the choice of Configurações is as it was

        // The list of the stick says it with the text of a build newer than the tested one, and offers no update.
        var app = Assert.Single((await center.ReadAsync(Stick, false, false, default)).OnStick);
        Assert.Equal(AppState.NewerThanTested, app.State);
        Assert.Equal("1.2.0 Beta 2271", app.NewVersion);
    }

    [Fact]
    public async Task The_yes_changes_nothing_while_the_tested_version_can_still_be_had()
    {
        var http = TestedFiles();

        var text = await Center(http).InstallAsync(Stick, "opl", false, default, newestIfTestedGone: true);

        Assert.Equal("Instalei o Open PS2 Loader (1.2.0 Beta 2271) no pendrive.", text);
        Assert.Equal(TestedOpl, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
        Assert.False(AskedTheApi(http));
    }

    [Fact]
    public async Task The_tested_version_in_the_cache_is_installed_without_a_refusal_even_after_the_source_changed()
    {
        var http = TestedFiles();
        var center = Center(http);
        await center.InstallAsync(Other, "opl", true, default);        // this computer keeps the tested build
        Publish(http, Elf("opl-novo"), Elf("wl-novo"), "2026-12-06");   // and then the project publishes another
        var before = http.GetCalls;

        var text = await center.InstallAsync(Stick, "opl", true, default);

        Assert.StartsWith("Instalei o Open PS2 Loader (1.2.0 Beta 2271) no pendrive.", text);
        Assert.Equal(TestedOpl, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
        Assert.Equal(before, http.GetCalls);
    }

    [Fact]
    public async Task Only_the_app_whose_tested_version_is_gone_gets_the_newest()
    {
        var http = TestedFiles();
        var neu = Elf("opl-novo");
        http.Respond(OplApi, 200, "{\"assets\":[" + Asset("OPNPS2LD.ELF", OplUrl, neu, "2026-12-06") + "]}");
        http.Respond(OplUrl, 200, neu);                                 // a new OPL; the language pack is still the tested one

        var e = await Assert.ThrowsAsync<TestedGoneException>(() => Center(http).InstallAsync(Stick, "opl", true, default));
        Assert.Equal(["Open PS2 Loader"], e.Apps.Select(a => a.Title).ToArray());

        var text = await Center(http).InstallAsync(Stick, "opl", true, default, newestIfTestedGone: true);

        Assert.Contains(AppCenter.NewestInsteadText, text);
        Assert.Equal(neu, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
        Assert.True(File.Exists(Path.Combine(Stick, "LNG", "lang_Portuguese_BR.lng")));
    }

    [Fact]
    public async Task The_kit_is_refused_once_naming_every_app_and_with_the_yes_takes_the_newest_of_those()
    {
        var http = new FakeHttpSource();
        var neuOpl = Elf("opl-novo");
        var neuWl = Elf("wl-novo");
        Publish(http, neuOpl, neuWl, "2026-12-06");
        var center = Center(http);

        var e = await Assert.ThrowsAsync<TestedGoneException>(() => center.BuildKitAsync(Stick, default));

        Assert.Equal(["Open PS2 Loader", "wLaunchELF"], e.Apps.Select(a => a.Title).ToArray());   // the language pack goes with its app
        Assert.Empty(Directory.GetFileSystemEntries(Stick));

        var text = await center.BuildKitAsync(Stick, default, newestIfTestedGone: true);

        Assert.Contains(string.Format(AppCenter.KitNewestText, "Open PS2 Loader, wLaunchELF"), text);
        Assert.Equal(neuOpl, File.ReadAllBytes(Path.Combine(Stick, "KIT-OPL", "BOOT", "BOOT.ELF")));
        Assert.Equal(neuWl, File.ReadAllBytes(Path.Combine(Stick, "KIT-OPL", "BOOT", "BOOT2.ELF")));
    }

    // ---- the source built the tested version again (a rolling "latest" tag): same number, other bytes, no question

    /// <summary>The OPL release as GitHub announces it after a rebuild: the file names still carry the tested version number.</summary>
    private static void PublishRebuiltOpl(FakeHttpSource http, byte[] opl)
    {
        var lang = Lang7z();
        http.Respond(OplApi, 200, "{\"assets\":[" + Asset("OPNPS2LD-v1.2.0-Beta-2271-b3a2199.7z", OplUrl + ".7z", opl, "2026-12-06") + ","
            + Asset("OPNPS2LD.ELF", OplUrl, opl, "2026-12-06") + "," + Asset("OPNPS2LD-LANGS.7z", LangUrl, lang, "2026-12-06") + "]}");
        http.Respond(OplUrl, 200, opl);
        http.Respond(LangUrl, 200, lang);
    }

    [Fact]
    public async Task The_tested_version_built_again_by_the_source_goes_in_without_a_question_and_the_user_is_told()
    {
        var http = new FakeHttpSource();
        var rebuilt = Elf("opl-recompilado");
        PublishRebuiltOpl(http, rebuilt);

        var text = await Center(http).InstallAsync(Stick, "opl", false, default);

        Assert.StartsWith("Instalei o Open PS2 Loader (1.2.0 Beta 2271) no pendrive.", text);
        Assert.Contains(string.Format(AppCenter.RebuiltText, "Open PS2 Loader"), text);
        Assert.DoesNotContain(AppCenter.NewestInsteadText, text);
        Assert.Equal(rebuilt, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
    }

    [Fact]
    public async Task The_list_stops_calling_it_tested_once_the_source_is_known_to_have_built_it_again()
    {
        var http = new FakeHttpSource();
        PublishRebuiltOpl(http, Elf("opl-recompilado"));
        var center = Center(http);
        Assert.False((await center.ReadAsync(Stick, false, false, default)).Catalog.Single(c => c.Recipe.Id == "opl").Rebuilt);   // nothing known yet

        await center.InstallAsync(Stick, "opl", false, default);

        var entry = (await center.ReadAsync(Stick, false, false, default)).Catalog.Single(c => c.Recipe.Id == "opl");
        Assert.True(entry.Tested);
        Assert.True(entry.Rebuilt);
        Assert.Equal("1.2.0 Beta 2271", entry.Latest);
    }

    [Fact]
    public async Task With_the_tested_file_kept_on_this_computer_the_list_still_says_tested()
    {
        var http = TestedFiles();
        var center = Center(http);
        await center.InstallAsync(Other, "opl", false, default);
        PublishRebuiltOpl(http, Elf("opl-recompilado"));
        _newest = true;
        await center.ReadAsync(Stick, true, true, default);   // the lookup learns of the rebuild
        _newest = false;

        Assert.False((await center.ReadAsync(Stick, false, false, default)).Catalog.Single(c => c.Recipe.Id == "opl").Rebuilt);
    }

    [Fact]
    public async Task In_the_kit_only_the_app_with_another_version_is_asked_about()
    {
        var http = new FakeHttpSource();
        var rebuilt = Elf("opl-recompilado");
        var neuWl = Elf("wl-novo");
        Publish(http, rebuilt, neuWl, "2026-12-06");
        PublishRebuiltOpl(http, rebuilt);
        var center = Center(http);

        var e = await Assert.ThrowsAsync<TestedGoneException>(() => center.BuildKitAsync(Stick, default));

        Assert.Equal(["wLaunchELF"], e.Apps.Select(a => a.Title).ToArray());   // a date is not a version number: two builds, two versions
        Assert.Empty(Directory.GetFileSystemEntries(Stick));

        var text = await center.BuildKitAsync(Stick, default, newestIfTestedGone: true);

        Assert.Contains(string.Format(AppCenter.KitNewestText, "wLaunchELF"), text);
        Assert.Contains(string.Format(AppCenter.RebuiltText, "Open PS2 Loader"), text);
        Assert.Equal(rebuilt, File.ReadAllBytes(Path.Combine(Stick, "KIT-OPL", "BOOT", "BOOT.ELF")));
        Assert.Equal(neuWl, File.ReadAllBytes(Path.Combine(Stick, "KIT-OPL", "BOOT", "BOOT2.ELF")));
    }

    [Fact]
    public async Task A_lookup_that_fails_is_not_taken_as_the_same_version()
    {
        var http = new FakeHttpSource().Respond(OplUrl, 200, Elf("opl-recompilado"));   // the API answers 404

        await Assert.ThrowsAsync<TestedGoneException>(() => Center(http).InstallAsync(Stick, "opl", false, default));

        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task Without_internet_there_is_a_network_error_with_or_without_the_yes()
    {
        var offline = FakeHttpSource.Offline();

        var e = await Assert.ThrowsAsync<AppDownloadException>(() => Center(offline).InstallAsync(Stick, "opl", false, default));
        var kit = await Assert.ThrowsAsync<AppDownloadException>(() => Center(offline).BuildKitAsync(Stick, default));

        Assert.IsNotType<TestedGoneException>(e);
        Assert.IsNotType<TestedGoneException>(kit);
        Assert.Contains("Confira a internet", e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task A_server_error_at_the_fixed_address_is_an_error_not_a_gone_version()
    {
        var http = TestedFiles().Respond(OplUrl, 503);

        var e = await Assert.ThrowsAsync<AppDownloadException>(() => Center(http).InstallAsync(Stick, "opl", false, default));

        Assert.IsNotType<TestedGoneException>(e);
        Assert.Contains("erro 503", e.Message);
    }
}
