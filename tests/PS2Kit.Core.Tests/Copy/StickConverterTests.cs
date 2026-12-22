using System.Security.Cryptography;
using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Fakes;
using PS2Kit.Core.Tests.Games;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Tests.Copy;

public sealed class StickConverterTests : IDisposable
{
    private const long Gib = 1024L * 1024 * 1024;
    private const string Code = "SLUS_203.12";
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-conv-" + Guid.NewGuid().ToString("N"));
    private string Drive => Path.Combine(_tmp, "drive");

    public StickConverterTests()
    {
        Directory.CreateDirectory(Path.Combine(_tmp, "src"));
        Directory.CreateDirectory(Path.Combine(Drive, "DVD"));
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { /* best effort */ } }

    private DriveTarget Target(TargetFileSystem fs = TargetFileSystem.ExFat, long free = 10 * Gib) => new(Drive, fs, free);

    private string NewIso() => GameSourceTests.MakeIso(Path.Combine(_tmp, "src"), Code);

    private static string Md5(string path)
    {
        using var s = GameSource.OpenIso(path);
        return Convert.ToHexString(MD5.HashData(s));
    }

    private sealed class SyncProgress(Action<CopyProgress> a) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) => a(value);
    }

    private InstalledGame Installed(string path) => DriveScanner.Scan(Drive).Single(g => g.Path == path);

    private static byte[] ReadAll(Stream s)
    {
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    // ----- planner and file names -----

    [Fact]
    public void Choose_zso_when_asked()
    {
        var t = Target();
        var disc = new DiscInfo(new GameCode(Code), DiscMedia.DVD, 700L * 1024 * 1024, true, "x.iso");
        Assert.Equal(CopyMode.Zso, CopyPlanner.Choose(t, disc, false, true));
        Assert.Equal(CopyMode.Ul, CopyPlanner.Choose(t, disc, true, true));
        Assert.Equal(CopyMode.WholeIso, CopyPlanner.Choose(t, disc, false));
    }

    [Fact]
    public void Zso_on_fat32_big_is_not_refused()
    {
        var t = Target(TargetFileSystem.Fat32, 20 * Gib);
        var disc = new DiscInfo(new GameCode(Code), DiscMedia.DVD, 5 * Gib, true, "x.iso");
        Assert.Null(CopyPlanner.WhyCannotCopy(t, disc, CopyMode.Zso, "Jogo"));
        Assert.NotNull(CopyPlanner.WhyCannotCopy(t, disc, CopyMode.WholeIso, "Jogo"));
        Assert.Equal(CopyMode.Zso, CopyPlanner.Choose(t, disc, false, true));
        Assert.Equal(CopyMode.Ul, CopyPlanner.Choose(t, disc, false));
    }

    [Fact]
    public void Zso_collision_uses_zso_name()
    {
        var t = Target();
        var disc = new DiscInfo(new GameCode(Code), DiscMedia.DVD, 1024 * 1024, true, "x.iso");
        File.WriteAllText(Path.Combine(Drive, "DVD", $"{Code}.Jogo.iso"), "x");
        Assert.Null(CopyPlanner.WhyCannotCopy(t, disc, CopyMode.Zso, "Jogo"));   // an ISO of the same name is not this file
        File.WriteAllText(Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso"), "x");
        Assert.Contains("Já existe", CopyPlanner.WhyCannotCopy(t, disc, CopyMode.Zso, "Jogo"));
        Assert.EndsWith(".zso", t.GamePath(disc, "Jogo", CopyMode.Zso));
        Assert.EndsWith(".iso", t.IsoPath(disc, "Jogo"));
    }

    // ----- copier -----

    [Fact]
    public async Task Copy_zso_mode_from_iso_writes_valid_zso()
    {
        var iso = NewIso();
        var disc = DiscInspector.Inspect(iso) with { Media = DiscMedia.DVD };
        var stages = new List<string>();
        var r = await new GameCopier().CopyAsync(disc, "Jogo", Target(), CopyMode.Zso,
            new SyncProgress(p => stages.Add(p.Stage)), CancellationToken.None);

        Assert.Equal(Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso"), r.FinalPath);
        Assert.False(File.Exists(r.FinalPath + ".part"));
        Assert.Contains("Comprimindo o jogo", stages);
        using var z = GameSource.OpenIso(r.FinalPath);
        Assert.Equal(new FileInfo(iso).Length, z.Length);
        Assert.Equal(File.ReadAllBytes(iso), ReadAll(z));
    }

    [Fact]
    public async Task Copy_zso_mode_from_zso_copies_as_is()
    {
        var iso = NewIso();
        var zso = Path.Combine(_tmp, "z", "orig.zso");
        await GameSourceTests.MakeZso(iso, zso);
        var disc = DiscInspector.Inspect(zso) with { Media = DiscMedia.DVD };

        var r = await new GameCopier().CopyAsync(disc, "Jogo", Target(), CopyMode.Zso, null, CancellationToken.None);

        Assert.Equal(File.ReadAllBytes(zso), File.ReadAllBytes(r.FinalPath));
        Assert.EndsWith(".zso", r.FinalPath);
    }

    [Fact]
    public async Task Copy_zso_too_big_on_fat32_leaves_nothing()
    {
        var iso = NewIso();
        var disc = DiscInspector.Inspect(iso) with { Media = DiscMedia.DVD };
        var final = Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso");

        // Limit injected: the real one (4 GiB - 1) cannot be reached with a small test file.
        await Assert.ThrowsAsync<ZsoTooLargeException>(() =>
            new GameCopier().CopyAsync(disc, "Jogo", Target(TargetFileSystem.Fat32), CopyMode.Zso, null, CancellationToken.None, 4096));
        Assert.False(File.Exists(final));
        Assert.False(File.Exists(final + ".part"));

        // A zso source bigger than the limit is refused the same way, without copying.
        var zso = Path.Combine(_tmp, "z", "orig.zso");
        await GameSourceTests.MakeZso(iso, zso);
        await Assert.ThrowsAsync<ZsoTooLargeException>(() =>
            new GameCopier().CopyAsync(DiscInspector.Inspect(zso) with { Media = DiscMedia.DVD }, "Jogo", Target(TargetFileSystem.Fat32), CopyMode.Zso, null, CancellationToken.None, 4096));
        Assert.False(File.Exists(final));
        Assert.False(File.Exists(final + ".part"));
    }

    [Fact]
    public void Cleanup_removes_zso_part()
    {
        foreach (var d in new[] { "DVD", "CD" }) Directory.CreateDirectory(Path.Combine(Drive, d));
        File.WriteAllText(Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso.part"), "x");
        File.WriteAllText(Path.Combine(Drive, "CD", $"{Code}.Jogo.ZSO.part"), "x");
        File.WriteAllText(Path.Combine(Drive, "DVD", "download.part"), "x");
        Assert.Equal(2, GameCopier.CleanupPartials(Drive));
        Assert.True(File.Exists(Path.Combine(Drive, "DVD", "download.part")));
    }

    [Fact]
    public async Task Add_service_passes_zso_flag_through()
    {
        var iso = NewIso();
        var cache = Path.Combine(_tmp, "cache");
        Directory.CreateDirectory(cache);
        var http = new FakeHttpSource().Respond(TitleDatabase.DefaultUrl, 200, "\"sep=,\"\nID,ID2,Title\nSLUS-20312,SLUS_203.12,\"Final Fantasy X\"\n");
        var titles = await TitleDatabase.LoadAsync(http, cache, default);
        var svc = new AddGamesService(titles, new ArtCatalog(http, cache), new ArtInstaller(http, cache), new GameCopier());

        var list = await svc.PrepareAsync([iso], Target(), false, default, null, zso: true);
        var g = Assert.Single(list);
        Assert.Equal(CopyMode.Zso, g.Mode);
        Assert.True(g.Zso);

        var res = await svc.AddAsync(g, Target(), ArtPickMode.First, new HashSet<ArtType>(), new Progress<CopyProgress>(), default);
        Assert.EndsWith(".zso", res.FinalPath);
        Assert.True(File.Exists(res.FinalPath));
    }

    // ----- converter -----

    [Fact]
    public async Task Convert_iso_to_zso_and_back()
    {
        var iso = NewIso();
        var md5 = Md5(iso);
        var isoOnStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.iso");
        File.Copy(iso, isoOnStick);
        Directory.CreateDirectory(Path.Combine(Drive, "ART"));
        Directory.CreateDirectory(Path.Combine(Drive, "CFG"));
        var art = Path.Combine(Drive, "ART", $"{Code}_COV.png");
        var cfg = Path.Combine(Drive, "CFG", $"{Code}.cfg");
        File.WriteAllBytes(art, [1, 2, 3]);
        File.WriteAllText(cfg, "$Compat=1\r\n");

        var zsoPath = Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso");
        var stages = new HashSet<string>();
        var r1 = await StickConverter.ConvertAsync(Target(), Installed(isoOnStick),
            new SyncProgress(p => stages.Add(p.Stage)), CancellationToken.None);
        Assert.Equal(zsoPath, r1.NewPath);
        Assert.Null(r1.Warning);
        Assert.False(File.Exists(isoOnStick));
        Assert.False(File.Exists(zsoPath + ".part"));
        Assert.Equal(md5, Md5(zsoPath));
        Assert.Contains("Comprimindo o jogo", stages);

        var r2 = await StickConverter.ConvertAsync(Target(), Installed(zsoPath), null, CancellationToken.None);
        Assert.Equal(isoOnStick, r2.NewPath);
        Assert.False(File.Exists(zsoPath));
        Assert.Equal(md5, Md5(isoOnStick));
        Assert.Equal(File.ReadAllBytes(iso), File.ReadAllBytes(isoOnStick));

        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(art));
        Assert.Equal("$Compat=1\r\n", File.ReadAllText(cfg));
        Assert.Empty(Directory.GetFiles(Path.Combine(Drive, "DVD"), "*.part"));
    }

    [Fact]
    public async Task Convert_keeps_name_style_and_lowercases_extension()
    {
        var iso = NewIso();
        var onStick = Path.Combine(Drive, "DVD", "Meu Jogo.ISO");
        File.Copy(iso, onStick);
        var r = await StickConverter.ConvertAsync(Target(), Installed(onStick), null, CancellationToken.None);
        Assert.Equal(Path.Combine(Drive, "DVD", "Meu Jogo.zso"), r.NewPath);
    }

    [Fact]
    public async Task Convert_refuses_ps1_and_ul_without_parts()
    {
        var ul = new InstalledGame(new GameCode(Code), "J", GameStorage.Ul, Path.Combine(Drive, "ul.cfg"), 1, []);
        var ps1 = new InstalledGame(new GameCode(Code), "J", GameStorage.Ps1, Path.Combine(Drive, "POPS", "J.VCD"), 1, []);
        Assert.Contains("partes", StickConverter.WhyCannotConvert(Target(), ul));
        Assert.Contains("PS1", StickConverter.WhyCannotConvert(Target(), ps1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => StickConverter.ConvertAsync(Target(), ul, null, CancellationToken.None));
    }

    [Fact]
    public async Task Convert_refuses_when_target_exists()
    {
        var iso = NewIso();
        var onStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.iso");
        File.Copy(iso, onStick);
        var other = Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso");
        File.WriteAllText(other, "outro");
        var game = Installed(onStick);
        Assert.Contains("Já existe", StickConverter.WhyCannotConvert(Target(), game));
        await Assert.ThrowsAsync<InvalidOperationException>(() => StickConverter.ConvertAsync(Target(), game, null, CancellationToken.None));
        Assert.Equal("outro", File.ReadAllText(other));
        Assert.True(File.Exists(onStick));
    }

    [Fact]
    public async Task Convert_refuses_without_space()
    {
        var iso = NewIso();
        var onStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.iso");
        File.Copy(iso, onStick);
        Assert.Contains("Falta espaço", StickConverter.WhyCannotConvert(Target(free: 1024), Installed(onStick)));

        var zso = Path.Combine(Drive, "DVD", $"{Code}.Outro.zso");
        await GameSourceTests.MakeZso(iso, zso);
        Assert.Contains("Falta espaço", StickConverter.WhyCannotConvert(Target(free: 1024), Installed(zso)));
        Assert.Null(StickConverter.WhyCannotConvert(Target(), Installed(zso)));
    }

    [Fact]
    public async Task Convert_cancelled_keeps_original()
    {
        var iso = NewIso();
        var onStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.iso");
        File.Copy(iso, onStick);
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StickConverter.ConvertAsync(Target(), Installed(onStick), new SyncProgress(_ => cts.Cancel()), cts.Token));
        Assert.Equal(File.ReadAllBytes(iso), File.ReadAllBytes(onStick));
        Assert.Empty(Directory.GetFiles(Path.Combine(Drive, "DVD"), "*.part"));
        Assert.False(File.Exists(Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso")));
    }

    [Fact]
    public async Task Convert_zso_cancelled_keeps_original()
    {
        var iso = NewIso();
        var onStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso");
        await GameSourceTests.MakeZso(iso, onStick);
        var before = File.ReadAllBytes(onStick);
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StickConverter.ConvertAsync(Target(), Installed(onStick), new SyncProgress(_ => cts.Cancel()), cts.Token));
        Assert.Equal(before, File.ReadAllBytes(onStick));
        Assert.Empty(Directory.GetFiles(Path.Combine(Drive, "DVD"), "*.part"));
    }

    // An ISO with more than one batch of 256 blocks, so progress fires before the writing ends.
    private string NewBigIso()
    {
        var iso = NewIso();
        using (var f = new FileStream(iso, FileMode.Open, FileAccess.Write)) f.SetLength(700L * 2048);
        return iso;
    }

    [Fact]
    public async Task Convert_cancelled_in_the_middle_of_the_write_keeps_original()
    {
        var iso = NewBigIso();
        var onStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.iso");
        File.Copy(iso, onStick);
        using var cts = new CancellationTokenSource();
        var reports = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StickConverter.ConvertAsync(Target(), Installed(onStick),
                new SyncProgress(p => { if (p.BytesDone < p.BytesTotal && ++reports == 1) cts.Cancel(); }), cts.Token));
        Assert.Equal(1, reports);
        Assert.Equal(File.ReadAllBytes(iso), File.ReadAllBytes(onStick));
        Assert.Empty(Directory.GetFiles(Path.Combine(Drive, "DVD"), "*.part"));
        Assert.False(File.Exists(Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso")));
    }

    [Fact]
    public async Task Copy_zso_cancelled_in_the_middle_of_the_write_leaves_nothing()
    {
        var iso = NewBigIso();
        var disc = DiscInspector.Inspect(iso) with { Media = DiscMedia.DVD };
        using var cts = new CancellationTokenSource();
        var reports = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new GameCopier().CopyAsync(disc, "Jogo", Target(), CopyMode.Zso,
                new SyncProgress(p => { if (p.BytesDone < p.BytesTotal && ++reports == 1) cts.Cancel(); }), cts.Token));
        Assert.Equal(1, reports);
        Assert.Empty(Directory.GetFiles(Path.Combine(Drive, "DVD")));
        Assert.True(File.Exists(iso));
    }

    [Fact]
    public async Task Convert_mismatch_keeps_original()
    {
        var iso = NewIso();
        var onStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.iso");
        File.Copy(iso, onStick);
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
            StickConverter.ConvertAsync(Target(), Installed(onStick), null, CancellationToken.None, _ => "00"));
        Assert.Equal(StickConverter.MismatchMessage, ex.Message);
        Assert.Equal(File.ReadAllBytes(iso), File.ReadAllBytes(onStick));
        Assert.Empty(Directory.GetFiles(Path.Combine(Drive, "DVD"), "*.part"));
        Assert.False(File.Exists(Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso")));
    }

    [Fact]
    public async Task Convert_old_file_in_use_keeps_new_and_warns()
    {
        var iso = NewIso();
        var onStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.iso");
        File.Copy(iso, onStick);
        var game = Installed(onStick);
        // Another program has the original open (FileShare.Read: reading works, deleting does not).
        using var other = new FileStream(onStick, FileMode.Open, FileAccess.Read, FileShare.Read);
        var r = await StickConverter.ConvertAsync(Target(), game, null, CancellationToken.None);
        Assert.True(File.Exists(r.NewPath));
        Assert.True(File.Exists(onStick));
        Assert.Contains("apague", r.Warning);
    }

    [Fact]
    public async Task Write_iso_as_new_file_never_truncates_an_existing_one()
    {
        var dest = Path.Combine(_tmp, "jogo.iso.part");
        File.WriteAllText(dest, "de outro programa");
        using var iso = new MemoryStream(new byte[4096]);

        await Assert.ThrowsAnyAsync<IOException>(() => StickConverter.WriteIsoAsync(iso, dest, null, CancellationToken.None, createNew: true));

        Assert.Equal("de outro programa", File.ReadAllText(dest));
    }

    [Fact]
    public async Task Copying_a_zso_as_zso_asks_for_the_room_of_the_file_and_not_of_the_iso()
    {
        var zso = Path.Combine(_tmp, "z", "orig.zso");
        await GameSourceTests.MakeZso(NewIso(), zso);
        var disc = DiscInspector.Inspect(zso) with { Media = DiscMedia.DVD, SizeBytes = 4 * Gib };
        var free = new FileInfo(zso).Length + CopyPlanner.SpareBytes;

        Assert.Null(CopyPlanner.WhyCannotCopy(Target(free: free), disc, CopyMode.Zso, "Jogo"));
        Assert.Contains("Falta espaço", CopyPlanner.WhyCannotCopy(Target(free: free - 1), disc, CopyMode.Zso, "Jogo"));
        Assert.Contains("Falta espaço", CopyPlanner.WhyCannotCopy(Target(free: free), disc, CopyMode.WholeIso, "Jogo"));
    }

    [Fact]
    public void Fragmented_zso_has_its_own_warning()
    {
        Assert.Equal(GameCopier.ZsoFragmentedWarning, GameCopier.FragmentedWarningFor(@"E:\DVD\Jogo.ZSO"));
        Assert.Equal(GameCopier.FragmentedWarning, GameCopier.FragmentedWarningFor(@"E:\DVD\Jogo.iso"));
        Assert.DoesNotContain("OPL antigo", GameCopier.ZsoFragmentedWarning);
    }

    [Fact]
    public async Task Plan_tells_direction_size_and_lack_of_space_apart_from_a_refusal()
    {
        var iso = NewIso();
        var isoBytes = new FileInfo(iso).Length;
        var onStick = Path.Combine(Drive, "DVD", $"{Code}.Jogo.zso");
        await GameSourceTests.MakeZso(iso, onStick);
        var game = Installed(onStick);

        var plan = StickConverter.Plan(Target(), game);
        Assert.False(plan.ToZso);
        Assert.Equal(isoBytes, plan.IsoBytes);
        Assert.Null(plan.Problem);
        Assert.Null(plan.NoSpace);

        var full = StickConverter.Plan(Target(free: 10), game);
        Assert.Null(full.Problem);
        Assert.Contains("Falta espaço", full.NoSpace);
        Assert.Equal(full.NoSpace, StickConverter.WhyCannotConvert(Target(free: 10), game));

        File.WriteAllText(Path.ChangeExtension(onStick, ".iso"), "x");
        Assert.Contains("Já existe", StickConverter.Plan(Target(free: 10), game).Problem);
    }
}
