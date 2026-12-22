using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Net;
using PS2Kit.Core.Packages;
using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

/// <summary>The catalogue and the patches over a fake internet and a temporary cache: no network, no ROM of a real game.</summary>
public sealed class TranslationsTests : IDisposable
{
    private const string PatchUrl = "https://github.com/SrCortez/traducoes-snes/releases/download/v1/jogo.ips";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-trad-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_dir, "cache");

    public TranslationsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>A fake internet: an answer per address, with the address that "really answered" (a redirect) when asked.</summary>
    private sealed class Http : IHttpSource
    {
        public Dictionary<string, Func<HttpResult>> Answers { get; } = new();
        public List<Uri> Asked { get; } = new();
        public bool Offline { get; set; }

        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct)
        {
            lock (Asked) Asked.Add(uri);
            if (Offline) throw new HttpRequestException("sem rede (falso)");
            return Task.FromResult(Answers.TryGetValue(uri.AbsoluteUri, out var a) ? a() : new HttpResult(404, null));
        }

        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new NotSupportedException();

        public Http Serve(string url, byte[] body, Uri? final = null)
        {
            Answers[url] = () => new HttpResult(200, body, null, final ?? new Uri(url));
            return this;
        }
    }

    private static byte[] Ips(params (int Offset, byte[] Data)[] records) =>
        [.. "PATCH"u8, .. records.SelectMany(r => (byte[])[(byte)(r.Offset >> 16), (byte)(r.Offset >> 8), (byte)r.Offset,
            (byte)(r.Data.Length >> 8), (byte)r.Data.Length, .. r.Data]), .. "EOF"u8];

    private static readonly byte[] SomePatch = Ips((0x100, [1, 2, 3, 4]));

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private static CatalogTranslation Entry(byte[] body, string kind = "ips", string url = PatchUrl, long? bytes = null, string? sha = null,
        uint crc = 0x1A2B3C4D) =>
        new("Jogo", crc, "Grupo", "1.0", 100, null, "própria",
            new TranslationDownload(new Uri(url), bytes ?? body.LongLength, sha ?? Sha(body), kind, TranslationCatalog.AllowedHosts));

    private static byte[] Zip(params (string Name, byte[] Bytes)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in entries)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(bytes);
            }
        return buffer.ToArray();
    }

    private Translations Make(Http http) => new(http, Cache);

    // ---- the patch

    [Fact]
    public async Task Downloads_a_patch_and_checks_it()
    {
        var http = new Http().Serve(PatchUrl, SomePatch);
        var reported = new List<double>();

        var file = await Make(http).DownloadAsync(Entry(SomePatch), new Inline(reported.Add), default);

        Assert.Equal(SomePatch, File.ReadAllBytes(file.PatchPath));
        Assert.Equal(".ips", Path.GetExtension(file.PatchPath));
        Assert.StartsWith(Path.Combine(Cache, "traducoes"), file.PatchPath);
        Assert.Null(file.ReadMe);
        Assert.Equal(1.0, reported[^1]);
    }

    [Fact]
    public async Task A_wrong_sha_is_refused_and_nothing_is_kept()
    {
        var http = new Http().Serve(PatchUrl, SomePatch);
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(SomePatch, sha: new string('0', 64)), null, default));
        Assert.Contains("Tente de novo", e.Message);
        Assert.False(Directory.Exists(Path.Combine(Cache, "traducoes")) && Directory.EnumerateFiles(Path.Combine(Cache, "traducoes")).Any());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task A_wrong_size_is_refused(int delta)
    {
        var http = new Http().Serve(PatchUrl, SomePatch);
        await Assert.ThrowsAsync<TranslationException>(() =>
            Make(http).DownloadAsync(Entry(SomePatch, bytes: SomePatch.Length + delta), null, default));
    }

    [Fact]
    public async Task A_file_of_another_kind_is_refused()
    {
        var notAPatch = Encoding.ASCII.GetBytes("MZ isto seria um programa");
        var http = new Http().Serve(PatchUrl, notAPatch);
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(notAPatch), null, default));
        Assert.Equal(Texts.Translations_WrongKind, e.Message);
        // A bps that says it is an ips is not taken either.
        var bps = "BPS1 qualquer coisa"u8.ToArray();
        var other = new Http().Serve(PatchUrl, bps);
        await Assert.ThrowsAsync<TranslationException>(() => Make(other).DownloadAsync(Entry(bps, kind: "ips"), null, default));
    }

    [Fact]
    public async Task A_zip_with_one_patch_and_a_readme()
    {
        var zip = Zip(("traducao/jogo.ips", SomePatch), ("traducao/LEIA-ME.txt", Encoding.UTF8.GetBytes("Tradução feita com carinho.\r\nVersão 1.0")));
        var http = new Http().Serve(PatchUrl, zip);

        var file = await Make(http).DownloadAsync(Entry(zip, kind: "zip"), null, default);

        Assert.Equal(SomePatch, File.ReadAllBytes(file.PatchPath));
        Assert.Equal(".ips", Path.GetExtension(file.PatchPath));
        Assert.Equal("Tradução feita com carinho.\nVersão 1.0", file.ReadMe);
    }

    [Fact]
    public async Task A_zip_with_two_patches_is_refused()
    {
        var zip = Zip(("a.ips", SomePatch), ("b.bps", SomePatch));
        var http = new Http().Serve(PatchUrl, zip);
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(zip, kind: "zip"), null, default));
        Assert.Equal(Texts.Translations_ZipManyPatches, e.Message);
    }

    [Fact]
    public async Task A_zip_without_patch_is_refused()
    {
        var zip = Zip(("leia-me.txt", "nada"u8.ToArray()), ("jogo.exe", "MZ"u8.ToArray()));
        var http = new Http().Serve(PatchUrl, zip);
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(zip, kind: "zip"), null, default));
        Assert.Equal(Texts.Translations_ZipNoPatch, e.Message);
    }

    [Theory]
    [InlineData("../jogo.ips")]
    [InlineData("pasta/../../jogo.ips")]
    [InlineData("..\\jogo.ips")]
    [InlineData("/jogo.ips")]
    [InlineData("C:/jogo.ips")]
    public async Task A_zip_with_a_parent_path_is_refused(string name)
    {
        var zip = Zip((name, SomePatch));
        var http = new Http().Serve(PatchUrl, zip);
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(zip, kind: "zip"), null, default));
        Assert.Equal(Texts.Translations_ZipPath, e.Message);
    }

    [Fact]
    public async Task A_suspicious_path_anywhere_in_the_zip_is_refused_too()
    {
        var zip = Zip(("jogo.ips", SomePatch), ("../leia-me.txt", "x"u8.ToArray()));
        var http = new Http().Serve(PatchUrl, zip);
        await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(zip, kind: "zip"), null, default));
    }

    [Fact]
    public async Task A_damaged_zip_is_refused_with_what_to_do()
    {
        var bad = "PK\u0003\u0004 quebrado"u8.ToArray();
        var http = new Http().Serve(PatchUrl, bad);
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(bad, kind: "zip"), null, default));
        Assert.Equal(Texts.Translations_BadZip, e.Message);
    }

    [Fact]
    public async Task A_patch_in_the_zip_bigger_than_the_limit_is_refused()
    {
        // Compresses to almost nothing: the size the zip declares is not trusted, the bytes are counted.
        var huge = new byte[RomPatch.MaxPatchBytes + 10];
        "PATCH"u8.CopyTo(huge);
        var zip = Zip(("jogo.ips", huge));
        var http = new Http().Serve(PatchUrl, zip);
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(zip, kind: "zip"), null, default));
        Assert.Equal(RomPatch.TooBigText, e.Message);
    }

    [Fact]
    public async Task A_corrupted_cache_is_downloaded_again()
    {
        var http = new Http().Serve(PatchUrl, SomePatch);
        var translations = Make(http);
        var first = await translations.DownloadAsync(Entry(SomePatch), null, default);
        Assert.Single(http.Asked);

        // Same again: comes from the cache, checked.
        var second = await translations.DownloadAsync(Entry(SomePatch), null, default);
        Assert.Single(http.Asked);
        Assert.Equal(first.PatchPath, second.PatchPath);

        // Somebody (or a bad disk) changed the files of the cache: both are checked and made again.
        foreach (var f in Directory.GetFiles(Path.Combine(Cache, "traducoes"))) File.WriteAllBytes(f, [9, 9, 9]);
        var third = await translations.DownloadAsync(Entry(SomePatch), null, default);
        Assert.Equal(2, http.Asked.Count);
        Assert.Equal(SomePatch, File.ReadAllBytes(third.PatchPath));
    }

    [Theory]
    [InlineData("https://example.com/jogo.ips")]
    [InlineData("http://github.com/jogo.ips")]
    [InlineData("https://raw.githubusercontent.com.example.com/jogo.ips")]
    public async Task A_redirect_to_a_host_outside_is_refused_and_never_reaches_the_disk(string final)
    {
        var http = new Http().Serve(PatchUrl, SomePatch, new Uri(final));
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(http).DownloadAsync(Entry(SomePatch), null, default));
        Assert.Equal(Texts.Translations_Elsewhere, e.Message);
        Assert.False(Directory.Exists(Path.Combine(Cache, "traducoes")) && Directory.EnumerateFiles(Path.Combine(Cache, "traducoes")).Any());
    }

    [Fact]
    public async Task A_redirect_inside_the_list_is_fine()
    {
        var http = new Http().Serve(PatchUrl, SomePatch, new Uri("https://release-assets.githubusercontent.com/abc/jogo.ips?token=x"));
        var file = await Make(http).DownloadAsync(Entry(SomePatch), null, default);
        Assert.True(File.Exists(file.PatchPath));
    }

    [Fact]
    public async Task A_download_entry_outside_the_list_is_never_asked_for()
    {
        var http = new Http().Serve("https://example.com/jogo.ips", SomePatch);
        await Assert.ThrowsAsync<TranslationException>(() =>
            Make(http).DownloadAsync(Entry(SomePatch, url: "https://example.com/jogo.ips"), null, default));
        Assert.Empty(http.Asked);
    }

    [Fact]
    public async Task A_patch_that_is_gone_says_to_open_the_group_site()
    {
        var e = await Assert.ThrowsAsync<TranslationException>(() => Make(new Http()).DownloadAsync(Entry(SomePatch), null, default));
        Assert.Contains("404", e.Message);
    }

    [Fact]
    public async Task Without_internet_the_download_says_what_to_do()
    {
        var e = await Assert.ThrowsAsync<TranslationException>(() =>
            Make(new Http { Offline = true }).DownloadAsync(Entry(SomePatch), null, default));
        Assert.Equal(Texts.Translations_Offline, e.Message);
    }

    [Fact]
    public async Task The_person_can_cancel()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var http = new CancellingHttp();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Make(new Http()).DownloadAsync(Entry(SomePatch), null, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Translations(http, Cache).DownloadAsync(Entry(SomePatch), null, cts.Token));
    }

    private sealed class CancellingHttp : IHttpSource
    {
        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct) => Task.FromCanceled<HttpResult>(ct);
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_readme_in_1252_is_read_without_broken_characters()
    {
        var latin = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes("Tradução: João — versão final");
        var zip = Zip(("jogo.ips", SomePatch), ("leiame.txt", latin));
        var http = new Http().Serve(PatchUrl, zip);
        var file = await Make(http).DownloadAsync(Entry(zip, kind: "zip"), null, default);
        Assert.Equal("Tradução: João — versão final", file.ReadMe);
    }

    [Fact]
    public async Task A_readme_loses_control_characters_and_is_cut_when_huge()
    {
        var text = "Olá\u0007\u001B[31m mundo\u202E" + new string('a', 100_000);
        var zip = Zip(("jogo.ips", SomePatch), ("readme.txt", Encoding.UTF8.GetBytes(text)));
        var http = new Http().Serve(PatchUrl, zip);
        var file = await Make(http).DownloadAsync(Entry(zip, kind: "zip"), null, default);
        Assert.StartsWith("Olá[31m mundoaaa", file.ReadMe);
        Assert.True(file.ReadMe!.Length <= Translations.MaxReadMeChars + 1);
        Assert.EndsWith("…", file.ReadMe);
    }

    // ---- the list

    private static byte[] OneEntryCatalog() => TranslationCatalogTests.Catalog(TranslationCatalogTests.Entry());

    [Fact]
    public async Task The_list_is_read_and_kept_for_a_day()
    {
        var http = new Http().Serve(TranslationCatalog.Address.AbsoluteUri, OneEntryCatalog());
        var list = await Make(http).ListAsync(default);
        Assert.Equal(TranslationListState.Ok, list.State);
        Assert.Single(list.Entries);
        Assert.Null(list.Notice);

        // Another run of the program: the cache answers, nothing is asked.
        var again = await Make(http).ListAsync(default);
        Assert.Single(again.Entries);
        Assert.Single(http.Asked);

        // A day later it is asked again.
        File.SetLastWriteTimeUtc(Path.Combine(Cache, "traducoes", "catalogo.json"), DateTime.UtcNow.AddDays(-2));
        await Make(http).ListAsync(default);
        Assert.Equal(2, http.Asked.Count);
    }

    [Fact]
    public async Task Without_internet_the_list_is_empty_and_says_why_without_a_notice()
    {
        var list = await Make(new Http { Offline = true }).ListAsync(default);
        Assert.Empty(list.Entries);
        Assert.Equal(TranslationListState.Unavailable, list.State);
        Assert.Null(list.Notice);
    }

    [Fact]
    public async Task A_404_while_the_catalogue_is_private_is_silent()
    {
        var list = await Make(new Http()).ListAsync(default);
        Assert.Empty(list.Entries);
        Assert.Equal(TranslationListState.Unavailable, list.State);
        Assert.Null(list.Notice);
        Assert.False(File.Exists(Path.Combine(Cache, "traducoes", "catalogo.json")));
    }

    [Fact]
    public async Task Without_internet_an_old_list_is_used()
    {
        var http = new Http().Serve(TranslationCatalog.Address.AbsoluteUri, OneEntryCatalog());
        await Make(http).ListAsync(default);
        File.SetLastWriteTimeUtc(Path.Combine(Cache, "traducoes", "catalogo.json"), DateTime.UtcNow.AddDays(-5));
        http.Offline = true;
        var list = await Make(http).ListAsync(default);
        Assert.Single(list.Entries);
        Assert.Equal(TranslationListState.Ok, list.State);
    }

    [Fact]
    public async Task A_broken_list_does_not_take_away_the_one_of_before()
    {
        await Make(new Http().Serve(TranslationCatalog.Address.AbsoluteUri, OneEntryCatalog())).ListAsync(default);
        File.SetLastWriteTimeUtc(Path.Combine(Cache, "traducoes", "catalogo.json"), DateTime.UtcNow.AddDays(-5));
        var list = await Make(new Http().Serve(TranslationCatalog.Address.AbsoluteUri, "{"u8.ToArray())).ListAsync(default);
        Assert.Single(list.Entries);
        Assert.Null(list.Notice);
    }

    [Fact]
    public async Task A_broken_or_newer_list_gives_a_notice_and_is_not_kept()
    {
        var broken = new Http().Serve(TranslationCatalog.Address.AbsoluteUri, "<html>wi-fi do hotel</html>"u8.ToArray());
        var list = await Make(broken).ListAsync(default);
        Assert.Equal(TranslationListState.Broken, list.State);
        Assert.Equal(TranslationCatalog.UnreadableText, list.Notice);
        Assert.False(File.Exists(Path.Combine(Cache, "traducoes", "catalogo.json")));

        var newer = new Http().Serve(TranslationCatalog.Address.AbsoluteUri, TranslationCatalogTests.Catalog(2, "[]"));
        var later = await Make(newer).ListAsync(default);
        Assert.Equal(TranslationListState.TooNew, later.State);
        Assert.Contains("Atualize o PS2 Kit", later.Notice);
    }

    [Fact]
    public async Task A_list_that_ended_on_another_host_is_not_used()
    {
        var http = new Http().Serve(TranslationCatalog.Address.AbsoluteUri, OneEntryCatalog(), new Uri("https://example.com/catalogo.json"));
        var list = await Make(http).ListAsync(default);
        Assert.Empty(list.Entries);
        Assert.False(File.Exists(Path.Combine(Cache, "traducoes", "catalogo.json")));
    }

    [Fact]
    public async Task A_cached_list_that_got_damaged_is_asked_again()
    {
        Directory.CreateDirectory(Path.Combine(Cache, "traducoes"));
        File.WriteAllText(Path.Combine(Cache, "traducoes", "catalogo.json"), "{ quebrado");
        var http = new Http().Serve(TranslationCatalog.Address.AbsoluteUri, OneEntryCatalog());
        Assert.Single((await Make(http).ListAsync(default)).Entries);
        Assert.Single(http.Asked);
    }

    // ---- T5 and T6: the ROM found by its CRC and written translated, the original untouched

    [Fact]
    public async Task A_rom_with_a_copier_header_matches_by_the_crc_without_it()
    {
        var image = SnesTestRoms.LoRom("JOGO DE TESTE");
        var plain = SnesRom.Read(SnesTestRoms.Write(Path.Combine(_dir, "roms"), "a.sfc", image));
        var headed = SnesRom.Read(SnesTestRoms.Write(Path.Combine(_dir, "roms"), "b.smc", SnesTestRoms.WithCopierHeader(image)));
        var list = new[] { Entry(SomePatch, crc: Crc32.Compute(image)) };

        Assert.Single(TranslationCatalog.For(list, plain.Crc32));
        Assert.Single(TranslationCatalog.For(list, headed.Crc32));
        Assert.Empty(TranslationCatalog.For(list, plain.Crc32 ^ 1));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Translating_writes_the_translated_rom_and_never_changes_the_original()
    {
        var image = SnesTestRoms.LoRom("JOGO DE TESTE");
        var romPath = SnesTestRoms.Write(Path.Combine(_dir, "roms"), "Jogo (USA).smc", SnesTestRoms.WithCopierHeader(image));
        var before = SHA256.HashData(File.ReadAllBytes(romPath));
        var rom = SnesRom.Read(romPath);
        var http = new Http().Serve(PatchUrl, SomePatch);

        var file = await Make(http).DownloadAsync(Entry(SomePatch, crc: rom.Crc32), null, default);
        Assert.True(RomPatch.Check(file.PatchPath, rom).Ok);

        var stick = Path.Combine(_dir, "stick");
        Directory.CreateDirectory(stick);
        var elf = Path.Combine(_dir, "emulador.elf");
        File.WriteAllBytes(elf, [0x7F, 0x45, 0x4C, 0x46, 1, 2, 3]);
        var done = await SnesInstaller.InstallAsync(new SnesGame(rom, "Jogo (traduzido)", file.PatchPath), stick, elf, null, default);

        var expected = (byte[])image.Clone();
        new byte[] { 1, 2, 3, 4 }.CopyTo(expected, 0x100);
        Assert.Equal(expected, File.ReadAllBytes(done.RomPath));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(romPath)));
        Assert.DoesNotContain(Directory.GetFiles(stick, "*", SearchOption.AllDirectories), f => f.EndsWith(".part", StringComparison.Ordinal));
    }

    private sealed class Inline(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
