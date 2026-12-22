using PS2Kit.Core.Art;
using PS2Kit.Core.Check;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Art;

/// <summary>OPL reads only PNG since October 2024: what PS2 Kit writes, and what "Corrigir" does with the old ones.</summary>
public sealed class ArtConvertTests : IDisposable
{
    private static readonly GameCode Code = new("SLUS_203.12");
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-png-" + Guid.NewGuid().ToString("N"));
    private readonly FakeArtConverter _converter = new();
    private string Drive => Path.Combine(_tmp, "drive");
    private string Art(string name) => Path.Combine(Drive, "ART", name);

    public ArtConvertTests() => Directory.CreateDirectory(Path.Combine(Drive, "ART"));
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (IOException) { } }

    private string Put(string relative, byte[] bytes)
    {
        var p = Path.Combine(_tmp, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    private ArtInstaller Installer() => new(new FakeHttpSource(), Path.Combine(_tmp, "cache"), _converter);
    private string[] InArt() => Directory.GetFiles(Path.Combine(Drive, "ART")).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal).ToArray();

    // ---- writing

    [Fact]
    public async Task A_jpeg_of_the_computer_is_saved_as_png_and_the_old_jpeg_goes()
    {
        Put(@"drive\ART\SLUS_203.12_COV.jpg", TestImages.Jpeg(1, 1));
        var mine = Put("minha.jpg", TestImages.Jpeg(3000, 4000));

        await Installer().InstallLocalAsync(Code, Drive, ArtType.COV, mine);

        Assert.Equal(["SLUS_203.12_COV.png"], InArt());
        Assert.Equal(FakeArtConverter.Output, File.ReadAllBytes(Art("SLUS_203.12_COV.png")));
        Assert.Equal(TestImages.Jpeg(3000, 4000), File.ReadAllBytes(mine));
    }

    [Fact]
    public async Task A_png_that_opl_shows_is_copied_as_it_is()
    {
        var png = TestImages.Png(300, 400, 8, PngColor.Rgb);
        await Installer().InstallLocalAsync(Code, Drive, ArtType.COV, Put("minha.png", png));
        Assert.Equal(png, File.ReadAllBytes(Art("SLUS_203.12_COV.png")));
        Assert.Empty(_converter.Calls);
    }

    [Fact]
    public void Goes_as_it_is_only_when_opl_shows_the_content()
    {
        Assert.True(ArtInstaller.GoesAsIs(Put("boa.png", TestImages.Png(300, 400, 8, PngColor.Rgb))));
        Assert.True(ArtInstaller.GoesAsIs(Put("boa-com-nome-errado.jpg", TestImages.Png(140, 200))));
        Assert.False(ArtInstaller.GoesAsIs(Put("mentira.png", TestImages.Jpeg(140, 200))));
        Assert.False(ArtInstaller.GoesAsIs(Put("enorme.png", TestImages.Png(3000, 4000, 8, PngColor.Rgb))));
        Assert.False(ArtInstaller.GoesAsIs(Put("texto.png", "nada"u8.ToArray())));
        Assert.Throws<FileNotFoundException>(() => ArtInstaller.GoesAsIs(Path.Combine(_tmp, "sumiu.png")));
    }

    [Fact]
    public async Task A_jpeg_named_png_is_converted_too()
    {
        await Installer().InstallLocalAsync(Code, Drive, ArtType.COV, Put("mentira.png", TestImages.Jpeg(140, 200)));
        Assert.Equal(FakeArtConverter.Output, File.ReadAllBytes(Art("SLUS_203.12_COV.png")));
    }

    [Fact]
    public async Task A_failed_conversion_keeps_the_art_of_the_stick()
    {
        var old = TestImages.Jpeg(1, 1);
        Put(@"drive\ART\SLUS_203.12_COV.jpg", old);
        _converter.Bad.Add("minha.jpg");
        await Assert.ThrowsAsync<ArtConvertException>(() =>
            Installer().InstallLocalAsync(Code, Drive, ArtType.COV, Put("minha.jpg", TestImages.Jpeg(9, 9))));
        Assert.Equal(["SLUS_203.12_COV.jpg"], InArt());
        Assert.Equal(old, File.ReadAllBytes(Art("SLUS_203.12_COV.jpg")));
    }

    [Fact]
    public async Task A_downloaded_jpeg_cover_is_saved_as_png()
    {
        var cached = Put(@"cache\capa.jpg", TestImages.Jpeg(512, 736));
        var option = new ArtOption(ArtType.COV, new Uri("https://exemplo.invalid/capa.jpg"), cached);
        var r = await Installer().InstallAsync(Code, Drive, new Dictionary<ArtType, ArtOption> { [ArtType.COV] = option }, default);
        Assert.Equal([ArtType.COV], r.Installed);
        Assert.Equal(["SLUS_203.12_COV.png"], InArt());
        Assert.Equal(FakeArtConverter.Output, File.ReadAllBytes(Art("SLUS_203.12_COV.png")));
    }

    [Fact]
    public void An_imported_folder_is_converted_and_a_bad_image_does_not_stop_the_others()
    {
        Put(@"src\SLUS_203.12_COV.jpg", TestImages.Jpeg(512, 736));
        Put(@"src\SLUS_203.12_ICO.png", TestImages.Png(64, 64));
        Put(@"src\SLUS_203.12_BG.jpg", TestImages.Jpeg(9, 9));
        _converter.Bad.Add("SLUS_203.12_BG.jpg");
        Assert.Equal(2, ArtInstaller.ImportFolder(Path.Combine(_tmp, "src"), Drive, overwrite: false, _converter));
        Assert.Equal(["SLUS_203.12_COV.png", "SLUS_203.12_ICO.png"], InArt());
    }

    // ---- Verificar pendrive

    private static readonly CheckOptions Opts = new(Today: new DateOnly(2026, 12, 13));
    private string Kept(string name) => Path.Combine(Drive, "ARTES-ORIGINAIS", "2026-12-13", name);
    private CheckIssue NotShown() => Assert.Single(DriveChecker.Check(Drive, Opts).Issues, i => i.Fix?.Kind == FixKind.ConvertArt);

    [Fact]
    public void The_check_gathers_what_opl_does_not_show_in_one_line()
    {
        Put(@"drive\ART\SLUS_203.12_COV.jpg", TestImages.Jpeg(512, 736));
        Put(@"drive\ART\SLUS_203.12_BG.png", TestImages.Png(1920, 1080, 8, PngColor.Rgb));
        Put(@"drive\ART\XX.Jogo.ELF_COV.jpg", TestImages.Jpeg(512, 736));   // PS1
        Put(@"drive\ART\SLUS_203.12_ICO.png", TestImages.Png(64, 64));

        var i = NotShown();

        Assert.Equal(CheckSeverity.Warning, i.Severity);
        Assert.StartsWith("3 artes", i.Title);
        Assert.Equal(3, i.Fix!.Files!.Count);
        Assert.Equal(Path.GetDirectoryName(Kept("x")), i.Fix.Target);
    }

    [Fact]
    public void Good_art_gives_no_finding_and_damaged_art_gives_one_without_a_fix()
    {
        Put(@"drive\ART\SLUS_203.12_COV.png", TestImages.Png(140, 200));
        Put(@"drive\ART\XX.Jogo.ELF_COV.png", TestImages.Png(140, 200));
        Assert.DoesNotContain(DriveChecker.Check(Drive, Opts).Issues, i => i.Area == CheckArea.Art && i.Severity == CheckSeverity.Warning);

        Put(@"drive\ART\SLUS_203.12_BG.png", [1, 2, 3]);
        var bad = Assert.Single(DriveChecker.Check(Drive, Opts).Issues, i => i.Area == CheckArea.Art && i.Severity == CheckSeverity.Warning);
        Assert.Null(bad.Fix);
        Assert.Contains("SLUS_203.12_BG.png", bad.Explanation);
    }

    [Fact]
    public void Corrigir_converts_and_keeps_the_originals()
    {
        var jpg = TestImages.Jpeg(512, 736);
        var big = TestImages.Png(1920, 1080, 8, PngColor.Rgb);
        Put(@"drive\ART\SLUS_203.12_COV.jpg", jpg);
        Put(@"drive\ART\SLUS_203.12_BG.png", big);

        ArtRepair.Apply(Drive, NotShown().Fix!, _converter);

        Assert.Equal(["SLUS_203.12_BG.png", "SLUS_203.12_COV.png"], InArt());
        Assert.Equal(FakeArtConverter.Output, File.ReadAllBytes(Art("SLUS_203.12_BG.png")));
        Assert.Equal(jpg, File.ReadAllBytes(Kept("SLUS_203.12_COV.jpg")));
        Assert.Equal(big, File.ReadAllBytes(Kept("SLUS_203.12_BG.png")));
        Assert.DoesNotContain(DriveChecker.Check(Drive, Opts).Issues, i => i.Fix?.Kind == FixKind.ConvertArt);
    }

    [Fact]
    public void A_png_already_there_wins_and_the_jpeg_is_only_put_aside()
    {
        var png = TestImages.Png(140, 200, 8, PngColor.Rgb);
        Put(@"drive\ART\SLUS_203.12_COV.png", png);
        Put(@"drive\ART\SLUS_203.12_COV.jpg", TestImages.Jpeg(512, 736));

        ArtRepair.Apply(Drive, NotShown().Fix!, _converter);

        Assert.Empty(_converter.Calls);
        Assert.Equal(["SLUS_203.12_COV.png"], InArt());
        Assert.Equal(png, File.ReadAllBytes(Art("SLUS_203.12_COV.png")));
        Assert.True(File.Exists(Kept("SLUS_203.12_COV.jpg")));
    }

    [Fact]
    public void A_bad_image_stays_where_it_was_and_the_others_are_converted()
    {
        Put(@"drive\ART\SLUS_203.12_BG.jpg", TestImages.Jpeg(9, 9));
        Put(@"drive\ART\SLUS_203.12_COV.jpg", TestImages.Jpeg(9, 9));
        _converter.Bad.Add("SLUS_203.12_BG.jpg");

        var e = Assert.Throws<CheckFixException>(() => ArtRepair.Apply(Drive, NotShown().Fix!, _converter));

        Assert.Contains("1 de 2", e.Message);
        Assert.Contains("SLUS_203.12_BG.jpg", e.Message);
        Assert.Equal(["SLUS_203.12_BG.jpg", "SLUS_203.12_COV.png"], InArt());
        Assert.False(File.Exists(Kept("SLUS_203.12_BG.jpg")));
    }

    [Fact]
    public void An_original_already_kept_is_never_overwritten()
    {
        Put(@"drive\ARTES-ORIGINAIS\2026-12-13\SLUS_203.12_COV.jpg", [7]);
        Put(@"drive\ART\SLUS_203.12_COV.jpg", TestImages.Jpeg(9, 9));
        ArtRepair.Apply(Drive, NotShown().Fix!, _converter);
        Assert.Equal([7], File.ReadAllBytes(Kept("SLUS_203.12_COV.jpg")));
        Assert.True(File.Exists(Kept("SLUS_203.12_COV (2).jpg")));
    }

    [Fact]
    public void Nothing_outside_the_art_folder_is_touched()
    {
        var outside = Put("fora_COV.jpg", TestImages.Jpeg(9, 9));
        var fix = new CheckFix(FixKind.ConvertArt, Path.Combine(Drive, "ART"), Path.Combine(Drive, "ARTES-ORIGINAIS", "x"), "", [outside]);
        Assert.Throws<CheckFixException>(() => ArtRepair.Apply(Drive, fix, _converter));
        Assert.True(File.Exists(outside));
        var away = fix with { Target = Path.Combine(_tmp, "longe"), Files = [Put(@"drive\ART\SLUS_203.12_COV.jpg", TestImages.Jpeg(9, 9))] };
        Assert.Throws<CheckFixException>(() => ArtRepair.Apply(Drive, away, _converter));
        Assert.True(File.Exists(Art("SLUS_203.12_COV.jpg")));
    }
}
