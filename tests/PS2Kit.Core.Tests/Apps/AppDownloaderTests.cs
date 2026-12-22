using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Net;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Apps;

public class AppDownloaderTests : IDisposable
{
    private const string OplUrl = "https://example.test/OPNPS2LD.ELF";
    private static readonly DateTimeOffset D1 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset D2 = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_dir, "apps");
    private static AppRecipe Opl => AppRecipeSet.LoadDefault().Get("opl");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static byte[] Elf(string tag) => [0x7F, 0x45, 0x4C, 0x46, .. Encoding.ASCII.GetBytes(tag)];
    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    private static ReleaseInfo Release(string version, DateTimeOffset date, byte[] body, string? sha, long? size = null) =>
        new(version, date, [new ReleaseAsset("OPNPS2LD.ELF", size ?? body.Length, sha, new Uri(OplUrl), date)]);

    private static ReleaseInfo Good(string version, DateTimeOffset date, byte[] body) => Release(version, date, body, Sha(body));

    private int CacheFiles() => Directory.Exists(Cache) ? Directory.GetFiles(Cache, "*", SearchOption.AllDirectories).Length : 0;

    [Fact]
    public async Task Downloads_checks_and_writes_versao_json()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var pkg = await new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0 Beta 2271", D2, body), default);

        Assert.False(pkg.FromCache);
        Assert.Equal("opl", pkg.AppId);
        Assert.Equal("1.2.0 Beta 2271", pkg.Version);
        Assert.Equal(body, File.ReadAllBytes(pkg.Files["OPNPS2LD.ELF"]));
        Assert.StartsWith(Path.Combine(Cache, "opl"), pkg.Files["OPNPS2LD.ELF"]);
        var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(pkg.Files["OPNPS2LD.ELF"])!, "versao.json")));
        Assert.Equal(Sha(body), json.RootElement.GetProperty("Sha256").GetProperty("OPNPS2LD.ELF").GetString());
        Assert.Equal("1.2.0 Beta 2271", json.RootElement.GetProperty("Version").GetString());
        Assert.Empty(Directory.GetDirectories(Path.Combine(Cache, "opl"), "*.tmp-*"));
    }

    [Fact]
    public async Task Wrong_sha_of_a_file_fixed_in_the_recipe_does_not_tell_to_wait()
    {
        // Cheat Device: address, size and checksum live in the program, so trying again later can never work.
        var recipe = AppRecipeSet.LoadDefault().Get("cheatdevice");
        byte[] body = [1, 2, 3];
        var release = new ReleaseInfo("1.7.5", null, [new ReleaseAsset(recipe.Asset, body.Length, new string('A', 64), new Uri(recipe.Url!), DateTimeOffset.MinValue)]);
        var http = new FakeHttpSource().Respond(recipe.Url!, 200, body);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => new AppDownloader(http, Cache).EnsureAsync(recipe, release, default));
        Assert.Equal($"O arquivo {recipe.Asset} baixado não é o esperado e foi apagado. Se a internet deste computador está funcionando, "
            + "a fonte mudou o arquivo: procure uma versão mais nova do PS2 Kit.", e.Message);
        Assert.DoesNotContain("minutos", e.Message);
        Assert.Equal(0, CacheFiles());
    }

    [Fact]
    public async Task A_body_larger_than_announced_is_refused_as_not_the_expected_file()
    {
        var body = Elf("v1");
        var http = new CeilingSpy(new byte[body.Length + 1]);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default));
        Assert.True(e.ChecksumMismatch);
        Assert.Contains("baixado não é o esperado", e.Message);
        Assert.Equal(body.Length, http.Ceiling);   // the announced size is the ceiling the source reads up to
        Assert.Equal(0, CacheFiles());
    }

    [Fact]
    public async Task Without_an_announced_size_the_ceiling_is_the_general_one()
    {
        var body = Elf("v1");
        var http = new CeilingSpy(body);
        await new AppDownloader(http, Cache).EnsureAsync(Opl, Release("1.2.0", D2, body, Sha(body), size: 0), default);
        Assert.Equal(AppDownloader.MaxDownloadBytes, http.Ceiling);
        var huge = new CeilingSpy(body);
        await Assert.ThrowsAsync<AppDownloadException>(() => new AppDownloader(huge, Path.Combine(_dir, "outro"))
            .EnsureAsync(Opl, Release("1.2.0", D2, body, Sha(body), size: long.MaxValue), default));
        Assert.Equal(AppDownloader.MaxDownloadBytes, huge.Ceiling);   // a huge announced size does not raise the ceiling
    }

    /// <summary>Remembers the ceiling it was asked to respect and refuses a body over it, as the real source does.</summary>
    private sealed class CeilingSpy(byte[] body) : IHttpSource
    {
        public long? Ceiling { get; private set; }

        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct) => Task.FromResult(new HttpResult(200, body));

        public Task<HttpResult> GetAsync(Uri uri, long maxBytes, CancellationToken ct, IProgress<long>? progress = null,
            IReadOnlyDictionary<string, string>? headers = null)
        {
            Ceiling = maxBytes;
            if (body.LongLength > maxBytes) throw new HttpTooLargeException(uri.Host);
            return Task.FromResult(new HttpResult(200, body));
        }

        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => Task.FromResult(true);
    }

    [Fact]
    public async Task Zip_asset_is_extracted_by_recipe_names()
    {
        var elf = Elf("cd");
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (n, d) in new[] { ("pasta/cheatdevice.elf", elf), ("pasta/CheatDatabase.zip", [1, 2]), ("pasta/CheatDevicePS2.ini", [3]), ("pasta/LICENSE", [4]) })
            {
                using var s = z.CreateEntry(n).Open();
                s.Write(d);
            }
        }
        var zip = ms.ToArray();
        var recipe = AppRecipeSet.LoadDefault().Get("cheatdevice");
        var url = new Uri(recipe.Url!);
        var http = new FakeHttpSource().Respond(recipe.Url!, 200, zip);
        var release = new ReleaseInfo("1.7.5", null, [new ReleaseAsset(recipe.Asset, zip.Length, Sha(zip), url, DateTimeOffset.MinValue)]);
        var pkg = await new AppDownloader(http, Cache).EnsureAsync(recipe, release, default);

        Assert.Equal(["CheatDatabase.zip", "CheatDevicePS2.ini", "cheatdevice.elf"], pkg.Files.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(elf, File.ReadAllBytes(pkg.Files["cheatdevice.elf"]));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(pkg.Files["cheatdevice.elf"])!, recipe.Asset)));   // the archive is not kept, only what came out of it
    }

    [Fact]
    public async Task Second_ensure_uses_the_cache_without_http()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var dl = new AppDownloader(http, Cache);
        var rel = Good("1.2.0", D2, body);
        await dl.EnsureAsync(Opl, rel, default);
        var again = await dl.EnsureAsync(Opl, rel, default);
        Assert.Equal(1, http.GetCalls);
        Assert.False(again.FromCache);
        Assert.Equal(body, File.ReadAllBytes(again.Files["OPNPS2LD.ELF"]));
    }

    [Fact]
    public async Task Cached_file_that_was_changed_is_downloaded_again()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var dl = new AppDownloader(http, Cache);
        var rel = Good("1.2.0", D2, body);
        var first = await dl.EnsureAsync(Opl, rel, default);
        File.WriteAllBytes(first.Files["OPNPS2LD.ELF"], Elf("estragado"));
        var again = await dl.EnsureAsync(Opl, rel, default);
        Assert.Equal(2, http.GetCalls);
        Assert.Equal(body, File.ReadAllBytes(again.Files["OPNPS2LD.ELF"]));
    }

    [Fact]
    public async Task Wrong_sha_is_deleted_and_explained()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var rel = Release("1.2.0", D2, body, new string('A', 64));
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => new AppDownloader(http, Cache).EnsureAsync(Opl, rel, default));
        Assert.Equal("O arquivo OPNPS2LD.ELF baixado não é o esperado e foi apagado. Tente de novo daqui a alguns minutos.", e.Message);
        Assert.Equal(0, CacheFiles());
    }

    [Fact]
    public async Task Wrong_size_is_deleted_and_explained()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var rel = Release("1.2.0", D2, body, Sha(body), body.Length + 5);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => new AppDownloader(http, Cache).EnsureAsync(Opl, rel, default));
        Assert.Contains("foi apagado", e.Message);
        Assert.Equal(0, CacheFiles());
    }

    [Fact]
    public async Task Asset_without_digest_is_refused()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() =>
            new AppDownloader(http, Cache).EnsureAsync(Opl, Release("1.2.0", D2, body, null), default));
        Assert.Equal("O GitHub não informou a soma de conferência de OPNPS2LD.ELF, então não usei o arquivo. Tente de novo mais tarde.", e.Message);
        Assert.Equal(0, CacheFiles());
    }

    [Fact]
    public async Task Downloaded_elf_without_header_is_refused()
    {
        var body = Encoding.ASCII.GetBytes("MZ isto nao e um programa do PS2");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() =>
            new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default));
        Assert.Equal("O arquivo OPNPS2LD.ELF baixado não é um programa do PS2 e foi apagado. Tente de novo mais tarde.", e.Message);
        Assert.Equal(0, CacheFiles());
    }

    [Fact]
    public async Task Offline_uses_newest_cached_version()
    {
        var old = Elf("old");
        var neu = Elf("new");
        var seed = new FakeHttpSource().Respond(OplUrl, 200, old);
        await new AppDownloader(seed, Cache).EnsureAsync(Opl, Good("1.1.0", D1, old), default);
        seed.Respond(OplUrl, 200, neu);
        await new AppDownloader(seed, Cache).EnsureAsync(Opl, Good("1.2.0", D2, neu), default);

        var dl = new AppDownloader(FakeHttpSource.Offline(), Cache);
        var viaNull = await dl.EnsureAsync(Opl, null, default);
        Assert.True(viaNull.FromCache);
        Assert.Equal("1.2.0", viaNull.Version);
        var viaFailure = await dl.EnsureAsync(Opl, Good("1.3.0", D2.AddDays(1), neu), default);
        Assert.True(viaFailure.FromCache);
        Assert.Equal("1.2.0", viaFailure.Version);
        Assert.Equal(neu, File.ReadAllBytes(viaFailure.Files["OPNPS2LD.ELF"]));
    }

    [Fact]
    public async Task Offline_without_cache_says_what_to_do()
    {
        var body = Elf("v1");
        var e = await Assert.ThrowsAsync<AppDownloadException>(() =>
            new AppDownloader(FakeHttpSource.Offline(), Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default));
        Assert.Equal("Não consegui baixar o Open PS2 Loader. Confira a internet deste computador e tente de novo.", e.Message);
        var e2 = await Assert.ThrowsAsync<AppDownloadException>(() =>
            new AppDownloader(FakeHttpSource.Offline(), Cache).EnsureAsync(Opl, null, default));
        Assert.Equal(e.Message, e2.Message);
    }

    [Fact]
    public async Task Lookup_failure_reason_is_carried_to_the_package()
    {
        var body = Elf("v1");
        var seed = new FakeHttpSource().Respond(OplUrl, 200, body);
        await new AppDownloader(seed, Cache).EnsureAsync(Opl, Good("1.1.0", D1, body), default);
        var dl = new AppDownloader(FakeHttpSource.Offline(), Cache);

        var limited = await dl.EnsureAsync(Opl, null, default, new ReleaseCheck(null, ReleaseClient.LimitedText, FallbackKind.RateLimited, 429));
        Assert.Equal(FallbackKind.RateLimited, limited.Kind);
        Assert.Contains(ReleaseClient.LimitedText, limited.FallbackReason);

        var err = await dl.EnsureAsync(Opl, null, default, new ReleaseCheck(null, "x", FallbackKind.GitHubError, 500));
        Assert.Equal(FallbackKind.GitHubError, err.Kind);
        Assert.Equal(500, err.HttpStatus);

        var off = await dl.EnsureAsync(Opl, null, default);
        Assert.Equal(FallbackKind.NoInternet, off.Kind);

        var empty = Path.Combine(_dir, "vazio");
        var e = await Assert.ThrowsAsync<AppDownloadException>(() =>
            new AppDownloader(FakeHttpSource.Offline(), empty).EnsureAsync(Opl, null, default, new ReleaseCheck(null, ReleaseClient.LimitedText, FallbackKind.RateLimited, 429)));
        Assert.Contains(ReleaseClient.LimitedText, e.Message);
    }

    [Fact]
    public async Task Known_lists_versions_newest_first()
    {
        var a = Elf("a");
        var b = Elf("b");
        var http = new FakeHttpSource().Respond(OplUrl, 200, a);
        var dl = new AppDownloader(http, Cache);
        Assert.Empty(dl.Known("opl"));
        await dl.EnsureAsync(Opl, Good("1.1.0", D1, a), default);
        http.Respond(OplUrl, 200, b);
        await dl.EnsureAsync(Opl, Good("1.2.0/x", D2, b), default);

        var known = dl.Known("opl");
        Assert.Equal(["1.2.0/x", "1.1.0"], known.Select(k => k.Version).ToArray());
        Assert.Equal(D2, known[0].Date);
        Assert.Equal(Sha(b), known[0].Sha256["OPNPS2LD.ELF"]);
        Assert.True(Directory.Exists(Path.Combine(Cache, "opl", "1.2.0-x")));
    }

    [Fact]
    public async Task Http_error_is_not_reported_as_no_internet()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 503);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() =>
            new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default));
        Assert.Equal("O GitHub não respondeu direito agora (erro 503). Tente de novo mais tarde.", e.Message);

        var seed = new FakeHttpSource().Respond(OplUrl, 200, body);
        await new AppDownloader(seed, Cache).EnsureAsync(Opl, Good("1.1.0", D1, body), default);
        var pkg = await new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default);
        Assert.True(pkg.FromCache);
        Assert.Contains("O GitHub não respondeu direito agora (erro 503).", pkg.FallbackReason);

        var off = await new AppDownloader(FakeHttpSource.Offline(), Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default);
        Assert.True(off.FromCache);
        Assert.StartsWith("Sem internet", off.FallbackReason);
    }

    [Fact]
    public async Task Fresh_download_has_no_fallback_reason()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var pkg = await new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default);
        Assert.Null(pkg.FallbackReason);
    }

    [Fact]
    public async Task Plain_file_recipe_with_several_files_is_a_clear_error()
    {
        var body = Elf("v1");
        var recipe = Opl with { Files = ["OPNPS2LD.ELF", "outro.bin"] };
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AppDownloader(http, Cache).EnsureAsync(recipe, Good("1.2.0", D2, body), default));
        Assert.EndsWith("reinstale o PS2 Kit.", e.Message);
        Assert.Equal(0, CacheFiles());
    }

    [Fact]
    public async Task Same_version_name_with_another_digest_is_not_a_cache_hit_and_gets_its_own_folder()
    {
        var first = Elf("build1");
        var second = Elf("build2");
        var http = new FakeHttpSource().Respond(OplUrl, 200, first);
        var dl = new AppDownloader(http, Cache);
        var p1 = await dl.EnsureAsync(Opl, Good("05/12/2026", D2, first), default);

        http.Respond(OplUrl, 200, second);
        var p2 = await dl.EnsureAsync(Opl, Good("05/12/2026", D2, second), default);

        Assert.Equal(2, http.GetCalls);
        Assert.False(p2.FromCache);
        Assert.Equal(second, File.ReadAllBytes(p2.Files["OPNPS2LD.ELF"]));
        Assert.NotEqual(Path.GetDirectoryName(p1.Files["OPNPS2LD.ELF"]), Path.GetDirectoryName(p2.Files["OPNPS2LD.ELF"]));
        Assert.Equal(first, File.ReadAllBytes(p1.Files["OPNPS2LD.ELF"]));   // the other build stays untouched

        var again = await dl.EnsureAsync(Opl, Good("05/12/2026", D2, first), default);   // each digest finds its own folder
        Assert.Equal(2, http.GetCalls);
        Assert.Equal(first, File.ReadAllBytes(again.Files["OPNPS2LD.ELF"]));
        var againSecond = await dl.EnsureAsync(Opl, Good("05/12/2026", D2, second), default);
        Assert.Equal(2, http.GetCalls);
        Assert.Equal(second, File.ReadAllBytes(againSecond.Files["OPNPS2LD.ELF"]));
    }

    [Fact]
    public async Task Versao_json_remembers_the_asset_digest_and_a_cache_without_it_is_downloaded_again()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var dl = new AppDownloader(http, Cache);
        var pkg = await dl.EnsureAsync(Opl, Good("1.2.0", D2, body), default);
        var file = Path.Combine(Path.GetDirectoryName(pkg.Files["OPNPS2LD.ELF"])!, "versao.json");
        Assert.Equal(Sha(body), JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("AssetSha256").GetString());

        // A versao.json from an older PS2 Kit (no digest of the asset): never trusted as a hit.
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"AssetSha256\"", "\"Outro\""));
        await dl.EnsureAsync(Opl, Good("1.2.0", D2, body), default);
        Assert.Equal(2, http.GetCalls);
    }

    [Fact]
    public async Task Archive_is_not_kept_and_versions_older_than_the_newest_two_keep_only_versao_json()
    {
        var http = new FakeHttpSource();
        var dl = new AppDownloader(http, Cache);
        var bodies = new[] { Elf("a"), Elf("b"), Elf("c") };
        var dates = new[] { D1, D2, D2.AddDays(1) };
        var names = new[] { "1.0.0", "1.1.0", "1.2.0" };
        for (var i = 0; i < 3; i++)
        {
            http.Respond(OplUrl, 200, bodies[i]);
            await dl.EnsureAsync(Opl, Good(names[i], dates[i], bodies[i]), default);
        }

        var oldest = Path.Combine(Cache, "opl", "1.0.0");
        Assert.Equal(["versao.json"], Directory.GetFiles(oldest).Select(f => Path.GetFileName(f)!).ToArray());
        Assert.True(File.Exists(Path.Combine(Cache, "opl", "1.1.0", "OPNPS2LD.ELF")));
        Assert.True(File.Exists(Path.Combine(Cache, "opl", "1.2.0", "OPNPS2LD.ELF")));
        Assert.Equal(["1.2.0", "1.1.0", "1.0.0"], dl.Known("opl").Select(k => k.Version).ToArray());   // still known, for "new version available"

        // Offline: the pruned version is not a candidate; the newest cached one is used.
        var off = await new AppDownloader(FakeHttpSource.Offline(), Cache).EnsureAsync(Opl, null, default);
        Assert.Equal("1.2.0", off.Version);
    }

    [Fact]
    public async Task Cache_hit_of_an_archive_app_never_needs_the_archive()
    {
        var elf = Elf("cd");
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (n, d) in new[] { ("cheatdevice.elf", elf), ("CheatDatabase.zip", [1, 2]), ("CheatDevicePS2.ini", [3]) })
            {
                using var s = z.CreateEntry(n).Open();
                s.Write(d);
            }
        }
        var zip = ms.ToArray();
        var recipe = AppRecipeSet.LoadDefault().Get("cheatdevice");
        var release = new ReleaseInfo("1.7.5", null, [new ReleaseAsset(recipe.Asset, zip.Length, Sha(zip), new Uri(recipe.Url!), DateTimeOffset.MinValue)]);
        var http = new FakeHttpSource().Respond(recipe.Url!, 200, zip);
        var dl = new AppDownloader(http, Cache);
        await dl.EnsureAsync(recipe, release, default);

        var again = await dl.EnsureAsync(recipe, release, default);

        Assert.Equal(1, http.GetCalls);
        Assert.False(again.FromCache);
        Assert.Equal(elf, File.ReadAllBytes(again.Files["cheatdevice.elf"]));
    }

    [Fact]
    public async Task Mismatch_is_flagged_so_the_caller_can_look_the_release_up_again()
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() =>
            new AppDownloader(http, Cache).EnsureAsync(Opl, Release("1.2.0", D2, body, new string('A', 64)), default));
        Assert.True(e.ChecksumMismatch);
    }

    [Theory]
    [InlineData("""{"Version":"1.2.0","Date":null,"Sha256":null,"AssetSha256":"AA"}""")]
    [InlineData("""{"Version":null,"Date":null,"Sha256":{},"AssetSha256":"AA"}""")]
    [InlineData("""{"Version":"1.2.0","Date":null,"Sha256":{"OPNPS2LD.ELF":null},"AssetSha256":"AA"}""")]
    [InlineData("null")]
    public async Task A_well_formed_versao_json_with_nulls_inside_counts_as_no_cache(string json)
    {
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        var dl = new AppDownloader(http, Cache);
        var first = await dl.EnsureAsync(Opl, Good("1.2.0", D2, body), default);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(first.Files["OPNPS2LD.ELF"])!, "versao.json"), json);

        Assert.Empty(dl.Known("opl"));   // read at every look at the Apps tab: must not throw
        var again = await dl.EnsureAsync(Opl, Good("1.2.0", D2, body), default);
        Assert.Equal(2, http.GetCalls);   // downloaded again, and the folder is good again
        Assert.Equal("1.2.0", Assert.Single(dl.Known("opl")).Version);
        Assert.Equal(body, File.ReadAllBytes(again.Files["OPNPS2LD.ELF"]));
    }

    [Fact]
    public async Task Orphan_tmp_folders_are_swept()
    {
        var orphan = Path.Combine(Cache, "opl", "1.2.0.tmp-abc");
        Directory.CreateDirectory(orphan);
        File.WriteAllText(Path.Combine(orphan, "x"), "x");
        var body = Elf("v1");
        var http = new FakeHttpSource().Respond(OplUrl, 200, body);
        await new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default);
        Assert.False(Directory.Exists(orphan));
    }

    /// <summary>A server that hands the body over in pieces, like the real one: reports the bytes so far and stops when cancelled.</summary>
    private sealed class PiecewiseHttp(byte[] body, int pieces, Action<int>? afterPiece = null) : IHttpSource
    {
        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct) => GetAsync(uri, null, ct);

        public async Task<HttpResult> GetAsync(Uri uri, IProgress<long>? progress, CancellationToken ct)
        {
            var step = body.Length / pieces;
            for (var i = 1; i <= pieces; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(i == pieces ? body.Length : step * i);
                afterPiece?.Invoke(i);
                await Task.Yield();
            }
            return new HttpResult(200, body);
        }

        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => Task.FromResult(true);
    }

    [Fact]
    public async Task Download_reports_the_fraction_of_the_announced_size_up_to_one()
    {
        var body = Elf("v1-" + new string('x', 96));
        var reports = new List<double>();
        var http = new PiecewiseHttp(body, 4);

        await new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), default, null, new SyncProgress(reports.Add));

        Assert.Equal(4, reports.Count);
        Assert.Equal(reports.OrderBy(r => r), reports);
        Assert.InRange(reports[0], 0.2, 0.3);
        Assert.Equal(1.0, reports[^1]);
    }

    [Fact]
    public async Task Cancelling_stops_the_download_and_leaves_nothing_in_the_cache()
    {
        var body = Elf("v1-" + new string('x', 96));
        using var cts = new CancellationTokenSource();
        var http = new PiecewiseHttp(body, 4, afterPiece: i => { if (i == 2) cts.Cancel(); });
        var reports = new List<double>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new AppDownloader(http, Cache).EnsureAsync(Opl, Good("1.2.0", D2, body), cts.Token, null, new SyncProgress(reports.Add)));

        Assert.Equal(2, reports.Count);   // the third piece was never read
        Assert.Equal(0, CacheFiles());
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    // ---- a package whose recipe names have a folder

    private static readonly AppRecipe Motor = new("motor", AppKind.App, "Motor", "Abre.", "fonte", "Motor", null, null, "motor.7z.zip",
        "https://example.test/motor.zip", null, null, "2.0", null, ["motor.elf", "config/a.toml"], null);

    private static (AppRecipe Recipe, ReleaseInfo Release, byte[] Zip) MotorZip()
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (n, d) in new[] { ("motor.elf", Elf("motor")), ("config/a.toml", Encoding.ASCII.GetBytes("a=1")), ("udpfs_server/x.py", [9]) })
            {
                using var s = z.CreateEntry(n).Open();
                s.Write(d);
            }
        }
        var zip = ms.ToArray();
        var recipe = Motor with { Asset = "motor.zip", Size = zip.Length, Sha256 = Sha(zip) };
        var release = new ReleaseInfo("2.0", null, [new ReleaseAsset("motor.zip", zip.Length, Sha(zip), new Uri(recipe.Url!), DateTimeOffset.MinValue)]);
        return (recipe, release, zip);
    }

    [Fact]
    public async Task A_package_with_folders_is_cached_and_reused()
    {
        var (recipe, release, zip) = MotorZip();
        var http = new FakeHttpSource().Respond(recipe.Url!, 200, zip);
        var pkg = await new AppDownloader(http, Cache).EnsureAsync(recipe, release, default);

        Assert.Equal("a=1", File.ReadAllText(pkg.Files["config/a.toml"]));
        Assert.Equal("config", Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(pkg.Files["config/a.toml"]))));
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(pkg.Files["motor.elf"])!, "udpfs_server")));   // not in the recipe: never leaves the package

        var off = await new AppDownloader(FakeHttpSource.Offline(), Cache).EnsureAsync(recipe, null, default);
        Assert.True(off.FromCache);
        Assert.Equal("a=1", File.ReadAllText(off.Files["config/a.toml"]));
    }

    [Fact]
    public async Task A_changed_file_inside_a_folder_of_the_cache_is_not_used()
    {
        var (recipe, release, zip) = MotorZip();
        var http = new FakeHttpSource().Respond(recipe.Url!, 200, zip);
        var dl = new AppDownloader(http, Cache);
        var first = await dl.EnsureAsync(recipe, release, default);
        File.WriteAllText(first.Files["config/a.toml"], "a=2");

        var again = await dl.EnsureAsync(recipe, release, default);

        Assert.Equal(2, http.GetCalls);   // downloaded again instead of trusting the changed copy
        Assert.Equal("a=1", File.ReadAllText(again.Files["config/a.toml"]));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(410)]
    public async Task A_fixed_file_that_is_gone_asks_for_a_newer_ps2_kit(int status)
    {
        // Address fixed in the program and nothing there any more: trying later never helps, a newer PS2 Kit knows the new address.
        var recipe = AppRecipeSet.LoadDefault().Get("cheatdevice");
        var release = new ReleaseInfo("1.7.5", null, [new ReleaseAsset(recipe.Asset, recipe.Size!.Value, recipe.Sha256, new Uri(recipe.Url!), DateTimeOffset.MinValue)]);
        var http = new FakeHttpSource().Respond(recipe.Url!, status);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => new AppDownloader(http, Cache).EnsureAsync(recipe, release, default));
        Assert.Equal(AppDownloader.FixedSourceGoneText(recipe), e.Message);
        Assert.Equal("O arquivo do Cheat Device não está mais no endereço de onde o PS2 Kit baixa. Procure uma versão mais nova do PS2 Kit.", e.Message);
    }

    [Fact]
    public async Task A_fixed_file_with_a_server_error_still_says_to_try_later()
    {
        var recipe = AppRecipeSet.LoadDefault().Get("cheatdevice");
        var release = new ReleaseInfo("1.7.5", null, [new ReleaseAsset(recipe.Asset, recipe.Size!.Value, recipe.Sha256, new Uri(recipe.Url!), DateTimeOffset.MinValue)]);
        var http = new FakeHttpSource().Respond(recipe.Url!, 500);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => new AppDownloader(http, Cache).EnsureAsync(recipe, release, default));
        Assert.Equal(ReleaseClient.GitHubErrorText(500), e.Message);
    }

    [Fact]
    public async Task A_fixed_file_that_is_gone_still_uses_the_copy_of_this_computer()
    {
        var (recipe, release, zip) = MotorZip();
        await new AppDownloader(new FakeHttpSource().Respond(recipe.Url!, 200, zip), Cache).EnsureAsync(recipe, release, default);

        var gone = new FakeHttpSource().Respond(recipe.Url!, 404);
        var pkg = await new AppDownloader(gone, Cache).EnsureAsync(recipe, release, default);

        Assert.Equal(0, gone.GetCalls);   // the checked copy is the very file: the address is not even asked
        Assert.Equal("a=1", File.ReadAllText(pkg.Files["config/a.toml"]));
    }

    [Fact]
    public void Swap_puts_the_new_folder_in_place_and_removes_the_old_one()
    {
        var folder = Path.Combine(_dir, "v1");
        var fresh = Path.Combine(_dir, "v1.tmp-x");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "velho");
        Directory.CreateDirectory(fresh);
        File.WriteAllText(Path.Combine(fresh, "a.txt"), "novo");

        AppDownloader.Swap(fresh, folder);

        Assert.Equal("novo", File.ReadAllText(Path.Combine(folder, "a.txt")));
        Assert.Equal([folder], Directory.GetDirectories(_dir));
    }

    [Fact]
    public void Swap_that_cannot_bring_the_new_folder_in_keeps_the_old_one()
    {
        var folder = Path.Combine(_dir, "v1");
        var fresh = Path.Combine(_dir, "v1.tmp-x");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "velho");
        Directory.CreateDirectory(fresh);

        Assert.Throws<IOException>(() => AppDownloader.Swap(fresh, folder, (_, _) => throw new IOException("antivírus")));

        Assert.Equal("velho", File.ReadAllText(Path.Combine(folder, "a.txt")));
    }
}
