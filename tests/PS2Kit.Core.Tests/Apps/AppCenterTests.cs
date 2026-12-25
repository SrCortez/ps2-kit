using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Apps;

public class AppCenterTests : IDisposable
{
    private const string OplApi = "https://api.github.com/repos/ps2homebrew/Open-PS2-Loader/releases/tags/latest";
    private const string WlApi = "https://api.github.com/repos/ps2homebrew/wLaunchELF/releases/tags/latest";
    private const string OplUrl = "https://github.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/OPNPS2LD.ELF";
    private const string LangUrl = "https://github.com/ps2homebrew/Open-PS2-Loader/releases/download/latest/OPNPS2LD-LANGS.7z";
    private const string WlUrl = "https://github.com/ps2homebrew/wLaunchELF/releases/download/latest/BOOT.ELF";
    private const string IsrApi = "https://api.github.com/repos/israpps/wLaunchELF_ISR/releases/tags/latest";
    private const string IsrUrl = "https://github.com/israpps/wLaunchELF_ISR/releases/download/latest/BOOT-EXFAT.ELF";

    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "stick");
    private string Other => Path.Combine(_dir, "outro");
    private string Cache => Path.Combine(_dir, "cache", "apps");

    public AppCenterTests()
    {
        Directory.CreateDirectory(Stick);
        Directory.CreateDirectory(Other);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static byte[] Elf(string tag) => [0x7F, 0x45, 0x4C, 0x46, .. Encoding.ASCII.GetBytes(tag)];
    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    private static byte[] Lang7z()
    {
        using var r = typeof(AppCenterTests).Assembly.GetManifestResourceStream("apps/langs-sample.7z")!;
        using var ms = new MemoryStream();
        r.CopyTo(ms);
        return ms.ToArray();
    }

    private static string Asset(string name, string url, byte[] body, string date) =>
        $$"""{"name":"{{name}}","size":{{body.Length}},"browser_download_url":"{{url}}","digest":"sha256:{{Sha(body).ToLowerInvariant()}}","updated_at":"{{date}}T00:00:00Z"}""";

    /// <summary>Publishes an OPL release (with the language pack), a wLaunchELF release and a wLaunchELF ISR release on the fake server.</summary>
    private static void Publish(FakeHttpSource http, byte[] opl, string date)
    {
        var lang = Lang7z();
        http.Respond(OplApi, 200, "{\"assets\":[" + Asset("OPNPS2LD.ELF", OplUrl, opl, date) + "," + Asset("OPNPS2LD-LANGS.7z", LangUrl, lang, date) + "]}");
        http.Respond(OplUrl, 200, opl);
        http.Respond(LangUrl, 200, lang);
        var wl = Elf("wl");
        http.Respond(WlApi, 200, "{\"assets\":[" + Asset("BOOT.ELF", WlUrl, wl, date) + "]}");
        http.Respond(WlUrl, 200, wl);
        var isr = Elf("isr");
        http.Respond(IsrApi, 200, "{\"assets\":[" + Asset("BOOT-EXFAT.ELF", IsrUrl, isr, date) + "]}");
        http.Respond(IsrUrl, 200, isr);
    }

    // These tests are about the newest-version way (lookup, cache, ETag); the tested-version way is in TestedVersionTests.
    private AppCenter Center(FakeHttpSource http) => new(http, Cache, () => Now, newest: () => true);

    private void PutOnStick(byte[] elf)
    {
        var dir = Path.Combine(Stick, "APPS", "OPL");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "OPNPS2LD.ELF"), elf);
        File.WriteAllText(Path.Combine(dir, "title.cfg"), "title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n");
    }

    [Fact]
    public async Task Snapshot_marks_installed_opl_up_to_date()
    {
        var http = new FakeHttpSource();
        var elf = Elf("v2");
        Publish(http, elf, "2026-12-03");
        PutOnStick(elf);

        var snap = await Center(http).ReadAsync(Stick, true, false, default);

        var app = Assert.Single(snap.OnStick);
        Assert.Equal(AppState.UpToDate, app.State);
        Assert.Equal("opl", app.AppId);
        Assert.Equal("03/12/2026", app.InstalledVersion);
        Assert.Null(snap.Notice);
        Assert.Equal(["opl", "wlaunchelf", "wlaunchelf-isr", "nhddl", "cheatdevice"], snap.Catalog.Select(c => c.Recipe.Id).ToArray());
        Assert.True(snap.Catalog[0].OnStick);
        Assert.Equal("03/12/2026", snap.Catalog[0].Version);
        Assert.False(snap.Catalog[1].OnStick);
        Assert.Null(snap.Catalog[1].Version);
    }

    [Fact]
    public async Task Snapshot_after_new_release_shows_update()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v1"), "2026-12-01");
        var center = Center(http);
        await center.InstallAsync(Stick, "opl", false, default);   // cache keeps v1, stick gets v1

        Publish(http, Elf("v2"), "2026-12-03");
        var snap = await center.ReadAsync(Stick, true, true, default);

        var app = Assert.Single(snap.OnStick);
        Assert.Equal(AppState.UpdateAvailable, app.State);
        Assert.Equal("01/12/2026", app.InstalledVersion);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), app.InstalledDate);
        Assert.Equal("03/12/2026", app.NewVersion);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero), app.NewDate);
    }

    [Fact]
    public async Task Snapshot_without_check_makes_no_request()
    {
        var first = new FakeHttpSource();
        var elf = Elf("v2");
        Publish(first, elf, "2026-12-03");
        PutOnStick(elf);
        await Center(first).ReadAsync(Stick, true, false, default);   // fills releases.json

        var silent = new FakeHttpSource();
        var snap = await Center(silent).ReadAsync(Stick, false, false, default);

        Assert.Equal(0, silent.GetCalls);
        Assert.Equal(AppState.UpToDate, Assert.Single(snap.OnStick).State);
        Assert.Null(snap.Notice);
    }

    [Fact]
    public async Task Snapshot_keeps_a_single_notice_when_offline()
    {
        var snap = await Center(FakeHttpSource.Offline()).ReadAsync(Stick, true, false, default);
        Assert.Equal(ReleaseClient.OfflineText, snap.Notice);
        Assert.Equal(5, snap.Catalog.Count);
    }

    /// <summary>A network that accepts the request and never answers: every GET waits until somebody gives up.</summary>
    private sealed class SilentHttp : PS2Kit.Core.Net.IHttpSource
    {
        private int _calls;
        public int Calls => _calls;

        public async Task<PS2Kit.Core.Net.HttpResult> GetAsync(Uri uri, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("nunca chega aqui");
        }

        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => Task.FromResult(true);
    }

    [Fact]
    public async Task A_lookup_with_no_answer_gives_up_after_its_time_and_shows_what_is_known()
    {
        var opl = Elf("opl-1");
        var first = new FakeHttpSource();
        Publish(first, opl, "2026-12-01");
        await Center(first).InstallAsync(Stick, "opl", false, default);   // fills the cache and the stick

        var silent = new SilentHttp();
        var later = new AppCenter(silent, Cache, () => Now.AddDays(2), newest: () => true) { LookupBudget = TimeSpan.FromMilliseconds(40) };
        var snap = await later.ReadAsync(Stick, true, false, default);

        Assert.Equal(ReleaseClient.OfflineText, snap.Notice);
        Assert.Equal(1, silent.Calls);   // the time is for the whole lookup: the second app is not asked about
        Assert.Equal(5, snap.Catalog.Count);
        Assert.Equal(AppState.UpToDate, Assert.Single(snap.OnStick).State);   // the stick is still read, with the saved answer
    }

    [Fact]
    public async Task A_cancel_from_the_caller_during_the_lookup_stays_a_cancel()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(40));
        var center = new AppCenter(new SilentHttp(), Cache, () => Now, newest: () => true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => center.ReadAsync(Stick, true, false, cts.Token));
    }

    [Fact]
    public async Task Install_opl_with_language_writes_both()
    {
        var http = new FakeHttpSource();
        var elf = Elf("v2");
        Publish(http, elf, "2026-12-03");

        var text = await Center(http).InstallAsync(Stick, "opl", true, default);

        Assert.StartsWith("Instalei o Open PS2 Loader (03/12/2026) no pendrive.", text);
        Assert.EndsWith(" No OPL, escolha o idioma em Configurações de Tela (Display Settings) > Idioma (Language).", text);
        Assert.Equal(elf, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
        Assert.True(File.Exists(Path.Combine(Stick, "LNG", "lang_Portuguese_BR.lng")));
        Assert.True(File.Exists(Path.Combine(Stick, "LNG", "font_Portuguese_BR.ttf")));
    }

    [Fact]
    public async Task Rolling_tag_reuploaded_after_the_lookup_was_cached_is_looked_up_again_and_installs()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("antigo"), "2026-12-01");
        await Center(http).ReadAsync(Other, true, false, default);   // GitHub's answer (digest A) is now cached for 24 h
        var neu = Elf("novo");
        Publish(http, neu, "2026-12-04");                             // same tag and URL, new bytes and digest B

        var text = await Center(http).InstallAsync(Stick, "opl", false, default);

        Assert.Equal("Instalei o Open PS2 Loader (04/12/2026) no pendrive.", text);
        Assert.Equal(neu, File.ReadAllBytes(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
    }

    [Fact]
    public async Task Mismatch_that_the_lookup_cannot_explain_keeps_the_message_and_does_not_download_twice()
    {
        var http = new FakeHttpSource();
        var good = Elf("bom");
        var json = "{\"assets\":[" + Asset("OPNPS2LD.ELF", OplUrl, good, "2026-12-03") + "]}";
        http.RespondWithETag(OplApi, json, "W/\"abc\"");
        http.Respond(OplUrl, 200, Elf("outro"));   // the server hands out other bytes than the digest says; the lookup answers 304
        var center = Center(http);
        await center.ReadAsync(Other, true, false, default);

        var e = await Assert.ThrowsAsync<AppDownloadException>(() => center.InstallAsync(Stick, "opl", false, default));

        Assert.Contains("baixado não é o esperado", e.Message);
        Assert.Equal(1, http.Requested.Count(u => u.ToString() == OplUrl));
        Assert.Equal("W/\"abc\"", http.LastHeaders["If-None-Match"]);   // the forced lookup asked with the ETag, verbatim
        Assert.False(Directory.Exists(Path.Combine(Stick, "APPS")));
    }

    [Fact]
    public async Task Catalog_entry_carries_the_version_that_install_will_bring()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        var snap = await Center(http).ReadAsync(Stick, true, false, default);
        var opl = snap.Catalog.First(c => c.Recipe.Id == "opl");
        Assert.False(opl.OnStick);
        Assert.Equal("03/12/2026", opl.Latest);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero), opl.LatestDate);
        Assert.Equal("1.7.5", snap.Catalog.First(c => c.Recipe.Id == "cheatdevice").Latest);
    }

    [Fact]
    public async Task Install_without_language_says_nothing_about_it()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        var text = await Center(http).InstallAsync(Stick, "opl", false, default);
        Assert.Equal("Instalei o Open PS2 Loader (03/12/2026) no pendrive.", text);
        Assert.False(Directory.Exists(Path.Combine(Stick, "LNG")));
    }

    [Fact]
    public async Task Install_offline_from_cache_says_the_date()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        await Center(http).InstallAsync(Other, "opl", false, default);
        File.Delete(Path.Combine(Cache, "releases.json"));   // forget what GitHub said; keep the downloaded files

        var text = await Center(FakeHttpSource.Offline()).InstallAsync(Stick, "opl", false, default);

        Assert.Equal("Sem internet: instalei a versão que já estava baixada (de 03/12/2026).", text);
        Assert.True(File.Exists(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
    }

    [Fact]
    public async Task Install_when_github_fails_says_the_error_not_no_internet()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        await Center(http).InstallAsync(Other, "opl", false, default);
        File.Delete(Path.Combine(Cache, "releases.json"));

        Publish(http, Elf("v3"), "2026-12-04");   // a newer release exists, but its file is not served
        http.Respond(OplUrl, 503);
        var text = await Center(http).InstallAsync(Stick, "opl", false, default);

        Assert.Contains("erro 503", text);
        Assert.DoesNotContain("Sem internet", text);
        Assert.Contains("(de 03/12/2026)", text);
    }

    [Fact]
    public async Task Failed_download_writes_nothing_on_the_stick()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        http.Respond(OplUrl, 200, Elf("outro"));   // does not match the digest
        await Assert.ThrowsAsync<AppDownloadException>(() => Center(http).InstallAsync(Stick, "opl", true, default));
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task Failed_language_download_writes_nothing_even_for_the_app()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        http.Respond(LangUrl, 404);
        await Assert.ThrowsAsync<AppDownloadException>(() => Center(http).InstallAsync(Stick, "opl", true, default));
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task Install_with_stick_gone_writes_nothing()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        var gone = Path.Combine(_dir, "sumiu");
        var e = await Assert.ThrowsAsync<StickEditException>(() => Center(http).InstallAsync(gone, "opl", true, default));
        Assert.Equal(StickGameEdits.StickMissingText, e.Message);
        Assert.False(Directory.Exists(gone));
    }

    [Fact]
    public async Task Unknown_or_non_app_id_is_refused()
    {
        var center = Center(new FakeHttpSource());
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.InstallAsync(Stick, "nao-existe", false, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.InstallAsync(Stick, "opl-lang", false, default));
    }

    [Fact]
    public async Task Install_local_and_remove_round_trip()
    {
        var elf = Path.Combine(_dir, "meu.ELF");
        File.WriteAllBytes(elf, Elf("meu"));
        var center = Center(new FakeHttpSource());
        var text = await center.InstallLocalAsync(Stick, elf, "Meu Programa", default);
        Assert.Equal("Instalei o Meu Programa no pendrive.", text);

        var snap = await center.ReadAsync(Stick, false, false, default);
        var app = Assert.Single(snap.OnStick);
        Assert.Equal(AppState.OwnApp, app.State);
        center.Remove(Stick, app);
        Assert.False(Directory.Exists(app.Folder));
    }

    [Fact]
    public async Task Build_kit_writes_the_folder_and_says_so()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        var text = await Center(http).BuildKitAsync(Stick, default);
        Assert.Equal("Kit do OPL gravado na pasta KIT-OPL do pendrive. O passo a passo está no arquivo LEIA-ME-ATUALIZAR.txt.", text);
        Assert.True(File.Exists(Path.Combine(Stick, "KIT-OPL", "BOOT", "BOOT2.ELF")));
        Assert.True(File.Exists(Path.Combine(Stick, "KIT-OPL", "OPL", "font_Portuguese_BR.ttf")));
    }

    [Fact]
    public async Task Build_kit_without_language_does_not_download_it()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        http.Respond(LangUrl, 503);   // would fail the kit if it were asked for
        var reports = new List<double>();

        await Center(http).BuildKitAsync(Stick, default, new Reports(reports.Add), withLanguage: false);

        Assert.True(File.Exists(Path.Combine(Stick, "KIT-OPL", "BOOT", "BOOT2.ELF")));
        Assert.False(File.Exists(Path.Combine(Stick, "KIT-OPL", "OPL", "font_Portuguese_BR.ttf")));
        Assert.Equal(reports.OrderBy(r => r), reports);
        Assert.Equal(1.0, reports[^1]);
    }

    private async Task SeedCacheThenForgetReleases()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        await Center(http).InstallAsync(Other, "opl", false, default);
        File.Delete(Path.Combine(Cache, "releases.json"));
    }

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    public async Task Rate_limited_lookup_says_the_limit_not_no_internet(int status)
    {
        await SeedCacheThenForgetReleases();
        var http = new FakeHttpSource().Respond(OplApi, status);
        var text = await Center(http).InstallAsync(Stick, "opl", false, default);
        Assert.StartsWith("O GitHub limitou as consultas por agora", text);
        Assert.Contains("(de 03/12/2026)", text);
        Assert.DoesNotContain("Sem internet", text);
    }

    [Fact]
    public async Task Rate_limited_lookup_without_cache_says_the_limit()
    {
        var http = new FakeHttpSource().Respond(OplApi, 429);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => Center(http).InstallAsync(Stick, "opl", false, default));
        Assert.Contains(ReleaseClient.LimitedText, e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task Github_error_on_lookup_says_the_code_not_no_internet()
    {
        await SeedCacheThenForgetReleases();
        var http = new FakeHttpSource().Respond(OplApi, 500);
        var text = await Center(http).InstallAsync(Stick, "opl", false, default);
        Assert.Contains("erro 500", text);
        Assert.Contains("(de 03/12/2026)", text);
        Assert.DoesNotContain("Sem internet", text);
    }

    [Fact]
    public async Task Github_error_on_lookup_without_cache_says_the_code()
    {
        var http = new FakeHttpSource().Respond(OplApi, 502);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => Center(http).InstallAsync(Stick, "opl", false, default));
        Assert.Contains("erro 502", e.Message);
        Assert.DoesNotContain("internet", e.Message);
    }

    [Fact]
    public async Task Only_the_language_from_cache_is_said_so()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        await Center(http).InstallAsync(Other, "opl", true, default);   // caches the app and the language
        // New release: app downloads fine, but the new language file is not served.
        Publish(http, Elf("v3"), "2026-12-04");
        http.Respond(LangUrl, 503);
        File.Delete(Path.Combine(Cache, "releases.json"));   // the day-old answer would still say v2

        var text = await Center(http).InstallAsync(Stick, "opl", true, default);

        Assert.StartsWith("Instalei o Open PS2 Loader (04/12/2026) no pendrive.", text);
        Assert.Contains("O idioma veio da cópia já baixada (de 03/12/2026), porque o GitHub não respondeu direito agora (erro 503).", text);
        Assert.DoesNotContain(") (", text);
        Assert.DoesNotContain("Sem internet: instalei", text);
        Assert.EndsWith(" No OPL, escolha o idioma em Configurações de Tela (Display Settings) > Idioma (Language).", text);
    }

    [Fact]
    public async Task Write_failure_on_the_stick_is_explained()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        File.WriteAllText(Path.Combine(Stick, "APPS"), "um arquivo no lugar da pasta");
        var e = await Assert.ThrowsAsync<StickEditException>(() => Center(http).InstallAsync(Stick, "opl", false, default));
        Assert.Contains("protegido contra gravação", e.Message);
    }

    [Fact]
    public async Task Local_install_write_failure_is_explained()
    {
        var elf = Path.Combine(_dir, "meu.ELF");
        File.WriteAllBytes(elf, Elf("meu"));
        File.WriteAllText(Path.Combine(Stick, "APPS"), "x");
        var e = await Assert.ThrowsAsync<StickEditException>(() => Center(new FakeHttpSource()).InstallLocalAsync(Stick, elf, "Meu", default));
        Assert.Contains("protegido contra gravação", e.Message);
    }

    [Fact]
    public async Task Remove_failure_is_explained()
    {
        var elf = Path.Combine(_dir, "meu.ELF");
        File.WriteAllBytes(elf, Elf("meu"));
        var center = Center(new FakeHttpSource());
        await center.InstallLocalAsync(Stick, elf, "Meu", default);
        var app = Assert.Single((await center.ReadAsync(Stick, false, false, default)).OnStick);
        using (new FileStream(Path.Combine(app.Folder!, "meu.ELF"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var e = Assert.Throws<StickEditException>(() => center.Remove(Stick, app));
            Assert.Contains("Não consegui apagar", e.Message);
        }
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Center(http).InstallAsync(Stick, "opl", false, cts.Token));
    }

    [Fact]
    public async Task Install_reports_progress_up_to_one_with_the_language_pack_in_the_last_slice()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        var reports = new List<double>();

        await Center(http).InstallAsync(Stick, "opl", true, default, new Reports(reports.Add));

        Assert.NotEmpty(reports);
        Assert.Equal(reports.OrderBy(r => r), reports);
        Assert.Equal(1.0, reports[^1]);
        Assert.Contains(reports, r => r is > 0.8 and <= 0.95);   // the language pack fills 85-95 %
    }

    [Fact]
    public async Task Kit_reports_progress_up_to_one()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        var reports = new List<double>();

        await Center(http).BuildKitAsync(Stick, default, new Reports(reports.Add));

        Assert.Equal(reports.OrderBy(r => r), reports);
        Assert.Equal(1.0, reports[^1]);
    }

    private sealed class Reports(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    [Fact]
    public async Task Cancelling_once_the_downloads_are_done_does_not_stop_the_writing_on_the_stick()
    {
        var http = new FakeHttpSource();
        Publish(http, Elf("v2"), "2026-12-03");
        using var cts = new CancellationTokenSource();
        var progress = new Reports(f => { if (f >= AppCenter.DownloadShare - 1e-9) cts.Cancel(); });

        var text = await Center(http).InstallAsync(Stick, "opl", false, cts.Token, progress);

        Assert.True(cts.IsCancellationRequested);
        Assert.Contains("Instalei", text);
        Assert.True(File.Exists(Path.Combine(Stick, "APPS", "OPL", "OPNPS2LD.ELF")));
        Assert.True(File.Exists(Path.Combine(Stick, "APPS", "OPL", "title.cfg")));
    }
}
