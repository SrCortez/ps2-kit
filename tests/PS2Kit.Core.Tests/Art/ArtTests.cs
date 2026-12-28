using PS2Kit.Core.Art;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Art;

public sealed class ArtTests : IDisposable
{
    private static readonly GameCode Code = new("SLUS_203.12");
    private const string Base = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2/SLUS_203.12/SLUS_203.12_";
    private const string Fallback = "https://raw.githubusercontent.com/xlenore/ps2-covers/main/covers/default/SLUS-20312.jpg";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-art-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_root, "cache");
    private string Drive => Path.Combine(_root, "drive");

    public ArtTests() { Directory.CreateDirectory(Cache); Directory.CreateDirectory(Drive); }
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private static byte[] Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static byte[] Jpg => [0xFF, 0xD8, 0xFF, 0xE0, 1];

    private static FakeHttpSource WithScreens(int count)
    {
        var f = new FakeHttpSource();
        for (var i = 0; i < count; i++) f.Respond($"{Base}SCR_{i:00}.png", 200, Png);
        return f;
    }

    private static IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>> Opts(int scr, int bg = 1)
    {
        var d = new Dictionary<ArtType, IReadOnlyList<ArtOption>>();
        ArtOption O(ArtType s, string n) => new(s, new Uri($"{Base}{n}.png"), $"c:\\x\\{n}.png");
        if (scr > 0)
        {
            d[ArtType.SCR] = Enumerable.Range(0, scr).Select(i => O(ArtType.SCR, $"SCR_{i:00}")).ToList();
            d[ArtType.SCR2] = Enumerable.Range(0, scr).Select(i => O(ArtType.SCR2, $"SCR_{i:00}")).ToList();
        }
        if (bg > 0) d[ArtType.BG] = Enumerable.Range(0, bg).Select(i => O(ArtType.BG, $"BG_{i:00}")).ToList();
        d[ArtType.COV] = [O(ArtType.COV, "COV")];
        return d;
    }

    [Fact]
    public void Default_config_has_expected_values()
    {
        var c = ArtSourceConfig.LoadDefault();
        Assert.Equal(7, c.MaxVariations);
        Assert.Contains("{code}_{type}.png", c.FullSetPattern);
        Assert.Contains("{dashed}.jpg", c.FrontFallbackPattern);
    }

    [Fact]
    public async Task Lists_variations_that_exist()
    {
        var cat = new ArtCatalog(WithScreens(4), Cache);
        var o = await cat.GetOptionsAsync(Code, default);
        Assert.Equal(4, o[ArtType.SCR].Count);
        Assert.Equal(4, o[ArtType.SCR2].Count);
        Assert.False(o.ContainsKey(ArtType.BG));
        Assert.EndsWith("SCR_03.png", o[ArtType.SCR][3].Source.ToString());
        Assert.StartsWith(Path.Combine(Cache, "art", "SLUS_203.12"), o[ArtType.SCR][0].CachePath);
    }

    [Fact]
    public async Task Falls_back_to_xlenore_for_front_cover()
    {
        var http = new FakeHttpSource().Respond(Fallback, 200, Jpg);
        var o = await new ArtCatalog(http, Cache).GetOptionsAsync(Code, default);
        Assert.Equal(new Uri(Fallback), o[ArtType.COV].Single().Source);
    }

    [Fact]
    public async Task Full_set_cover_wins_over_fallback()
    {
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png).Respond(Fallback, 200, Png);
        var o = await new ArtCatalog(http, Cache).GetOptionsAsync(Code, default);
        Assert.EndsWith("COV.png", o[ArtType.COV].Single().Source.ToString());
    }

    [Fact]
    public async Task Offline_gives_missing_not_exception()
    {
        var http = FakeHttpSource.Offline();
        var o = await new ArtCatalog(http, Cache).GetOptionsAsync(Code, default);
        Assert.Empty(o);
        // chosen options that cannot be downloaded end up as Missing
        var chosen = Opts(2).ToDictionary(kv => kv.Key, kv => kv.Value[0]);
        var r = await new ArtInstaller(http, Cache).InstallAsync(Code, Drive, chosen, default);
        Assert.Empty(r.Installed);
        Assert.Equal(chosen.Count, r.Missing.Count);
        Assert.Equal(chosen.Count, r.Failed.Count);
    }

    [Fact]
    public async Task Offline_failures_are_not_cached_as_negatives()
    {
        await new ArtCatalog(FakeHttpSource.Offline(), Cache).GetOptionsAsync(Code, default);
        var o = await new ArtCatalog(WithScreens(2), Cache).GetOptionsAsync(Code, default);
        Assert.Equal(2, o[ArtType.SCR].Count);
    }

    [Fact]
    public async Task Second_request_uses_cache_without_network()
    {
        var http = WithScreens(3);
        var cat = new ArtCatalog(http, Cache);
        await cat.GetOptionsAsync(Code, default);
        var calls = http.ExistsCalls;
        Assert.True(calls > 0);
        var again = await cat.GetOptionsAsync(Code, default);
        Assert.Equal(calls, http.ExistsCalls);
        Assert.Equal(3, again[ArtType.SCR].Count);
    }

    [Fact]
    public async Task Expired_cache_entries_are_checked_again()
    {
        var http = WithScreens(1);
        await new ArtCatalog(http, Cache).GetOptionsAsync(Code, default);
        var file = Path.Combine(Cache, "art", "SLUS_203.12", "exists.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace(DateTime.UtcNow.Year.ToString(), "2000"));
        var calls = http.ExistsCalls;
        await new ArtCatalog(http, Cache).GetOptionsAsync(Code, default);
        Assert.True(http.ExistsCalls > calls);
    }

    [Fact]
    public void AutoPick_first_and_distinct_screens()
    {
        var all = Enum.GetValues<ArtType>().ToHashSet();
        var p = ArtInstaller.AutoPick(Opts(3, 2), ArtPickMode.First, all, new Random(1));
        Assert.EndsWith("SCR_00.png", p[ArtType.SCR].Source.ToString());
        Assert.EndsWith("SCR_01.png", p[ArtType.SCR2].Source.ToString());
        Assert.EndsWith("BG_00.png", p[ArtType.BG].Source.ToString());
        Assert.Equal(ArtType.SCR2, p[ArtType.SCR2].Slot);
    }

    [Fact]
    public void AutoPick_random_keeps_screens_distinct()
    {
        var all = Enum.GetValues<ArtType>().ToHashSet();
        for (var seed = 0; seed < 50; seed++)
        {
            var p = ArtInstaller.AutoPick(Opts(2), ArtPickMode.Random, all, new Random(seed));
            Assert.NotEqual(p[ArtType.SCR].Source, p[ArtType.SCR2].Source);
        }
    }

    [Fact]
    public void AutoPick_single_screen_gives_no_scr2()
    {
        var all = Enum.GetValues<ArtType>().ToHashSet();
        var p = ArtInstaller.AutoPick(Opts(1), ArtPickMode.First, all, new Random(1));
        Assert.True(p.ContainsKey(ArtType.SCR));
        Assert.False(p.ContainsKey(ArtType.SCR2));
    }

    [Fact]
    public void AutoPick_respects_disabled_types()
    {
        var p = ArtInstaller.AutoPick(Opts(3), ArtPickMode.First, new HashSet<ArtType> { ArtType.COV, ArtType.SCR2 }, new Random(1));
        Assert.Equal([ArtType.COV, ArtType.SCR2], p.Keys.OrderBy(k => k).ToArray());
    }

    [Fact]
    public async Task Installs_downloads_once_and_reuses_cache()
    {
        var http = WithScreens(2);
        var o = await new ArtCatalog(http, Cache).GetOptionsAsync(Code, default);
        var chosen = new Dictionary<ArtType, ArtOption> { [ArtType.SCR] = o[ArtType.SCR][0], [ArtType.SCR2] = o[ArtType.SCR2][0] };
        var inst = new ArtInstaller(http, Cache);
        var r = await inst.InstallAsync(Code, Drive, chosen, default);
        Assert.Equal(2, r.Installed.Count);
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_SCR.png")));
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_SCR2.png")));
        Assert.Equal(1, http.GetCalls); // both slots share one cached file
        await inst.InstallAsync(Code, Drive, chosen, default);
        Assert.Equal(1, http.GetCalls);
    }

    [Fact]
    public async Task Failed_download_goes_to_missing_and_others_install()
    {
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png);
        var chosen = new Dictionary<ArtType, ArtOption>
        {
            [ArtType.COV] = new(ArtType.COV, new Uri(Base + "COV.png"), Path.Combine(Cache, "COV.png")),
            [ArtType.LAB] = new(ArtType.LAB, new Uri(Base + "LAB.png"), Path.Combine(Cache, "LAB.png")),
        };
        var r = await new ArtInstaller(http, Cache).InstallAsync(Code, Drive, chosen, default);
        Assert.Equal([ArtType.COV], r.Installed);
        Assert.Equal([ArtType.LAB], r.Missing);
        Assert.Equal([ArtType.LAB], r.NotFound);   // 404: the source does not have it
        Assert.Empty(r.Failed);
    }

    [Fact]
    public async Task Lookup_tells_unreachable_slots_from_slots_the_source_lacks()
    {
        var offline = await new ArtCatalog(FakeHttpSource.Offline(), Cache).LookupAsync(Code, default);
        Assert.Empty(offline.Options);
        Assert.Equal(Enum.GetValues<ArtType>().ToHashSet(), offline.Unreachable.ToHashSet());

        var none = await new ArtCatalog(new FakeHttpSource(), Path.Combine(_root, "c2")).LookupAsync(Code, default);
        Assert.Empty(none.Options);
        Assert.Empty(none.Unreachable);

        // One screenshot found, another probe failed: SCR is known, SCR2 (needs a second one) is not.
        var http = WithScreens(1).ThrowFor($"{Base}SCR_03.png");
        var partial = await new ArtCatalog(http, Path.Combine(_root, "c3")).LookupAsync(Code, default);
        Assert.Single(partial.Options[ArtType.SCR]);
        Assert.DoesNotContain(ArtType.SCR, partial.Unreachable);
        Assert.Contains(ArtType.SCR2, partial.Unreachable);
        Assert.DoesNotContain(ArtType.BG, partial.Unreachable);
    }

    [Fact]
    public async Task User_cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var chosen = Opts(1).ToDictionary(kv => kv.Key, kv => kv.Value[0]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ArtInstaller(WithScreens(1), Cache).InstallAsync(Code, Drive, chosen, cts.Token));
    }

    [Fact]
    public async Task Installing_png_removes_old_jpg_of_same_slot()
    {
        var art = Path.Combine(Drive, "ART");
        Directory.CreateDirectory(art);
        File.WriteAllText(Path.Combine(art, "SLUS_203.12_COV.jpg"), "old");
        File.WriteAllText(Path.Combine(art, "SLUS_203.12_LAB.jpg"), "other slot");
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png);
        var chosen = new Dictionary<ArtType, ArtOption>
        {
            [ArtType.COV] = new(ArtType.COV, new Uri(Base + "COV.png"), Path.Combine(Cache, "COV.png")),
        };
        await new ArtInstaller(http, Cache).InstallAsync(Code, Drive, chosen, default);
        Assert.False(File.Exists(Path.Combine(art, "SLUS_203.12_COV.jpg")));
        Assert.True(File.Exists(Path.Combine(art, "SLUS_203.12_COV.png")));
        Assert.True(File.Exists(Path.Combine(art, "SLUS_203.12_LAB.jpg")));
    }

    [Fact]
    public async Task Fallback_jpg_is_installed_with_jpg_extension()
    {
        var http = new FakeHttpSource().Respond(Fallback, 200, Jpg);
        var o = await new ArtCatalog(http, Cache).GetOptionsAsync(Code, default);
        await new ArtInstaller(http, Cache).InstallAsync(Code, Drive, new Dictionary<ArtType, ArtOption> { [ArtType.COV] = o[ArtType.COV][0] }, default);
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_COV.jpg")));
    }

    [Fact]
    public void Import_folder_copies_only_opl_named_art()
    {
        var src = Path.Combine(_root, "src");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "SLUS_203.12_COV.jpg"), "a");
        File.WriteAllText(Path.Combine(src, "slus_203.12_BG.PNG"), "b");
        File.WriteAllText(Path.Combine(src, "foto.jpg"), "c");
        File.WriteAllText(Path.Combine(src, "SLUS_203.12_XXX.jpg"), "d");
        Assert.Equal(2, ArtInstaller.ImportFolder(src, Drive, overwrite: false));
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_COV.jpg")));
        Assert.False(File.Exists(Path.Combine(Drive, "ART", "foto.jpg")));
    }

    [Fact]
    public void Import_folder_respects_overwrite_flag()
    {
        var src = Path.Combine(_root, "src");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(Path.Combine(Drive, "ART"));
        File.WriteAllText(Path.Combine(src, "SLUS_203.12_COV.jpg"), "new");
        var dest = Path.Combine(Drive, "ART", "SLUS_203.12_COV.jpg");
        File.WriteAllText(dest, "old");
        Assert.Equal(0, ArtInstaller.ImportFolder(src, Drive, overwrite: false));
        Assert.Equal("old", File.ReadAllText(dest));
        Assert.Equal(1, ArtInstaller.ImportFolder(src, Drive, overwrite: true));
        Assert.Equal("new", File.ReadAllText(dest));
    }

    [Fact]
    public async Task InstallLocal_keeps_extension_and_rejects_others()
    {
        var img = Path.Combine(_root, "capa.JPEG");
        File.WriteAllText(img, "x");
        var inst = new ArtInstaller(new FakeHttpSource(), Cache);
        await inst.InstallLocalAsync(Code, Drive, ArtType.COV, img);
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_COV.jpg")));
        var bmp = Path.Combine(_root, "capa.bmp");
        File.WriteAllText(bmp, "x");
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => inst.InstallLocalAsync(Code, Drive, ArtType.COV, bmp));
        Assert.Contains(".jpg", ex.Message);
    }

    [Fact]
    public void Delete_art_removes_both_extensions_of_one_slot()
    {
        var art = Path.Combine(Drive, "ART");
        Directory.CreateDirectory(art);
        foreach (var n in new[] { "K_COV.png", "K_COV.jpg", "K_ICO.png" }) File.WriteAllText(Path.Combine(art, n), "x");
        Assert.Equal(2, ArtInstaller.DeleteArt(Drive, "K", ArtType.COV));
        Assert.False(File.Exists(Path.Combine(art, "K_COV.png")));
        Assert.False(File.Exists(Path.Combine(art, "K_COV.jpg")));
        Assert.True(File.Exists(Path.Combine(art, "K_ICO.png")));
    }

    [Fact]
    public void Delete_art_without_slot_removes_every_slot_of_the_key()
    {
        var art = Path.Combine(Drive, "ART");
        Directory.CreateDirectory(art);
        foreach (var n in new[] { "K_COV.png", "K_ICO.jpg", "K_SCR2.png", "Z_COV.png" }) File.WriteAllText(Path.Combine(art, n), "x");
        Assert.Equal(3, ArtInstaller.DeleteArt(Drive, "K"));
        Assert.True(File.Exists(Path.Combine(art, "Z_COV.png")));
        Assert.Single(Directory.GetFiles(art));
    }

    [Fact]
    public void Delete_art_refuses_a_key_with_a_path()
    {
        var art = Path.Combine(Drive, "ART");
        Directory.CreateDirectory(art);
        File.WriteAllText(Path.Combine(art, "K_COV.png"), "x");
        File.WriteAllText(Path.Combine(Drive, "K_COV.png"), "x");
        Assert.Equal(0, ArtInstaller.DeleteArt(Drive, @"..\K"));
        Assert.Equal(0, ArtInstaller.DeleteArt(Drive, ""));
        Assert.True(File.Exists(Path.Combine(art, "K_COV.png")));
        Assert.True(File.Exists(Path.Combine(Drive, "K_COV.png")));
    }

    private sealed class TimeoutHttp : PS2Kit.Core.Net.IHttpSource
    {
        public Task<PS2Kit.Core.Net.HttpResult> GetAsync(Uri uri, CancellationToken ct) => throw new TaskCanceledException("timeout");
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new TaskCanceledException("timeout");
    }

    private ArtOption CovOption() => new(ArtType.COV, new Uri(Base + "COV.png"), Path.Combine(Cache, "COV.png"));

    [Fact]
    public async Task Html_body_is_missing_and_nothing_written()
    {
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, "<html>captive portal</html>");
        var r = await new ArtInstaller(http, Cache).InstallAsync(Code, Drive,
            new Dictionary<ArtType, ArtOption> { [ArtType.COV] = CovOption() }, default);
        Assert.Equal([ArtType.COV], r.Missing);
        Assert.Equal([ArtType.COV], r.Failed);   // a captive portal is a network problem, not "no art"
        Assert.False(File.Exists(Path.Combine(Cache, "COV.png")));
        Assert.False(Directory.Exists(Path.Combine(Drive, "ART")) && Directory.GetFiles(Path.Combine(Drive, "ART")).Length > 0);
    }

    [Fact]
    public async Task Cached_garbage_is_downloaded_again()
    {
        var opt = CovOption();
        File.WriteAllText(opt.CachePath, "<html>old</html>");
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png);
        var r = await new ArtInstaller(http, Cache).InstallAsync(Code, Drive, new Dictionary<ArtType, ArtOption> { [ArtType.COV] = opt }, default);
        Assert.Equal([ArtType.COV], r.Installed);
        Assert.Equal(1, http.GetCalls);
        Assert.Equal(Png, File.ReadAllBytes(Path.Combine(Drive, "ART", "SLUS_203.12_COV.png")));
    }

    [Fact]
    public async Task Failing_copy_keeps_previous_art()
    {
        var art = Path.Combine(Drive, "ART");
        Directory.CreateDirectory(art);
        File.WriteAllText(Path.Combine(art, "SLUS_203.12_COV.png"), "previous");
        File.WriteAllText(Path.Combine(art, "SLUS_203.12_COV.jpg"), "previous-jpg");
        // cache file is valid at check time but the copy source is a directory => copy fails
        var opt = CovOption();
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png);
        Directory.CreateDirectory(Path.Combine(Cache, "x"));
        var bad = opt with { CachePath = Path.Combine(Cache, "x", "COV.png") };
        File.WriteAllBytes(bad.CachePath, Png);
        File.SetAttributes(bad.CachePath, FileAttributes.Normal);
        using (File.Open(Path.Combine(art, "SLUS_203.12_COV.png"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = await new ArtInstaller(http, Cache).InstallAsync(Code, Drive, new Dictionary<ArtType, ArtOption> { [ArtType.COV] = bad }, default);
            Assert.Equal([ArtType.COV], r.Missing);
        }
        Assert.Equal("previous", File.ReadAllText(Path.Combine(art, "SLUS_203.12_COV.png")));
        Assert.Equal("previous-jpg", File.ReadAllText(Path.Combine(art, "SLUS_203.12_COV.jpg")));
        Assert.Empty(Directory.GetFiles(art, "*.part"));
    }

    [Fact]
    public async Task InstallLocal_failing_copy_keeps_previous_art()
    {
        var art = Path.Combine(Drive, "ART");
        Directory.CreateDirectory(art);
        File.WriteAllText(Path.Combine(art, "SLUS_203.12_COV.jpg"), "previous");
        await Assert.ThrowsAnyAsync<IOException>(() =>
            new ArtInstaller(new FakeHttpSource(), Cache).InstallLocalAsync(Code, Drive, ArtType.COV, Path.Combine(_root, "nao-existe.png")));
        Assert.Equal("previous", File.ReadAllText(Path.Combine(art, "SLUS_203.12_COV.jpg")));
    }

    [Fact]
    public async Task Corrupt_or_null_exists_json_is_tolerated()
    {
        var dir = Path.Combine(Cache, "art", "SLUS_203.12");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "exists.json");
        File.WriteAllText(file, "{not json");
        Assert.Equal(2, (await new ArtCatalog(WithScreens(2), Cache).GetOptionsAsync(Code, default))[ArtType.SCR].Count);
        File.WriteAllText(file, "{\"" + Base + "SCR_00.png\":null}");
        Assert.Equal(2, (await new ArtCatalog(WithScreens(2), Cache).GetOptionsAsync(Code, default))[ArtType.SCR].Count);
    }

    [Fact]
    public async Task Future_checked_date_counts_as_expired()
    {
        var dir = Path.Combine(Cache, "art", "SLUS_203.12");
        Directory.CreateDirectory(dir);
        var future = DateTime.UtcNow.AddYears(5).ToString("o");
        File.WriteAllText(Path.Combine(dir, "exists.json"), "{\"" + Base + "SCR_00.png\":{\"Exists\":false,\"Checked\":\"" + future + "\"}}");
        var o = await new ArtCatalog(WithScreens(1), Cache).GetOptionsAsync(Code, default);
        Assert.Single(o[ArtType.SCR]);
    }

    [Fact]
    public async Task Timeout_is_missing_not_thrown()
    {
        Assert.Empty(await new ArtCatalog(new TimeoutHttp(), Cache).GetOptionsAsync(Code, default));
        var r = await new ArtInstaller(new TimeoutHttp(), Cache).InstallAsync(Code, Drive,
            new Dictionary<ArtType, ArtOption> { [ArtType.COV] = CovOption() }, default);
        Assert.Equal([ArtType.COV], r.Missing);
    }

    [Fact]
    public void AutoPick_scr2_only_uses_second_option_when_available()
    {
        var en = new HashSet<ArtType> { ArtType.SCR2 };
        Assert.EndsWith("SCR_01.png", ArtInstaller.AutoPick(Opts(3), ArtPickMode.First, en, new Random(1))[ArtType.SCR2].Source.ToString());
        Assert.EndsWith("SCR_00.png", ArtInstaller.AutoPick(Opts(1), ArtPickMode.First, en, new Random(1))[ArtType.SCR2].Source.ToString());
    }

    [Fact]
    public void Import_without_overwrite_keeps_a_slot_present_with_the_other_extension()
    {
        // "As que já existem no pendrive são mantidas": a .jpg on the drive is not replaced by a .png from the folder.
        var src = Path.Combine(_root, "src");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(Path.Combine(Drive, "ART"));
        File.WriteAllText(Path.Combine(src, "SLUS_203.12_COV.png"), "new");
        File.WriteAllText(Path.Combine(src, "SLUS_203.12_BG.png"), "bg");
        var old = Path.Combine(Drive, "ART", "SLUS_203.12_COV.jpg");
        File.WriteAllText(old, "old");

        Assert.Equal(1, ArtInstaller.ImportFolder(src, Drive, overwrite: false));

        Assert.Equal("old", File.ReadAllText(old));
        Assert.False(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_COV.png")));
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_BG.png")));
    }

    [Fact]
    public void Import_of_a_slot_with_both_extensions_copies_the_png_once()
    {
        var src = Path.Combine(_root, "src");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "SLUS_203.12_COV.jpg"), "jpg");
        File.WriteAllText(Path.Combine(src, "SLUS_203.12_COV.png"), "png");

        foreach (var overwrite in new[] { false, true })
        {
            Assert.Equal(1, ArtInstaller.ImportFolder(src, Drive, overwrite));
            Assert.Equal("png", File.ReadAllText(Path.Combine(Drive, "ART", "SLUS_203.12_COV.png")));
            Assert.False(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_COV.jpg")));
            Directory.Delete(Path.Combine(Drive, "ART"), true);
        }
    }

    [Fact]
    public void Import_folder_replaces_other_extension_of_same_slot()
    {
        var src = Path.Combine(_root, "src");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(Path.Combine(Drive, "ART"));
        File.WriteAllText(Path.Combine(src, "SLUS_203.12_COV.png"), "n");
        File.WriteAllText(Path.Combine(Drive, "ART", "SLUS_203.12_COV.jpg"), "o");
        Assert.Equal(1, ArtInstaller.ImportFolder(src, Drive, overwrite: true));
        Assert.False(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_COV.jpg")));
    }

    [Fact]
    public async Task Download_to_cache_fetches_once_and_reports_failures()
    {
        var http = new FakeHttpSource().Respond(Base + "COV.png", 200, Png);
        var installer = new ArtInstaller(http, Cache);
        var opt = CovOption();
        Assert.True(await installer.DownloadToCacheAsync(opt, default));
        Assert.Equal(Png, File.ReadAllBytes(opt.CachePath));
        Assert.True(await installer.DownloadToCacheAsync(opt, default));
        Assert.Equal(1, http.GetCalls);
        Assert.False(Directory.Exists(Path.Combine(Drive, "ART")));

        var missing = new ArtOption(ArtType.BG, new Uri(Base + "BG_00.png"), Path.Combine(Cache, "BG_00.png"));
        Assert.False(await installer.DownloadToCacheAsync(missing, default));
        Assert.False(await new ArtInstaller(FakeHttpSource.Offline(), Cache).DownloadToCacheAsync(missing, default));
        Assert.False(await new ArtInstaller(new TimeoutHttp(), Cache).DownloadToCacheAsync(missing, default));
        Assert.False(File.Exists(missing.CachePath));
    }

    [Fact]
    public async Task Art_the_drive_did_not_keep_is_not_installed()
    {
        var http = WithScreens(2);
        var o = await new ArtCatalog(http, Cache).GetOptionsAsync(Code, default);
        var chosen = new Dictionary<ArtType, ArtOption> { [ArtType.SCR] = o[ArtType.SCR][0] };
        PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = path => { var b = File.ReadAllBytes(path); b[0] ^= 0xFF; return new MemoryStream(b); };
        try
        {
            var r = await new ArtInstaller(http, Cache).InstallAsync(Code, Drive, chosen, default);
            Assert.Empty(r.Installed);
            Assert.Equal([ArtType.SCR], r.Failed);
        }
        finally { PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = null; }
        Assert.Empty(Directory.GetFiles(Path.Combine(Drive, "ART")));
    }
}
