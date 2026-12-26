using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Copy;

public sealed class CopyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-copy-" + Guid.NewGuid().ToString("N"));
    private const long Gib = 1024L * 1024 * 1024;
    private const long Mib = 1024L * 1024;
    private static readonly GameCode Ffx = new("SLUS_203.12");

    public CopyTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private sealed class SyncProgress(Action<CopyProgress> a) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) => a(value);
    }

    private static DiscInfo Disc(long size, string iso = "x.iso", DiscMedia media = DiscMedia.DVD) =>
        new(Ffx, media, size, true, iso);

    private DiscInfo RealIso(long size)
    {
        var path = Path.Combine(_dir, "src.iso");
        var buf = new byte[64 * 1024];
        new Random(3).NextBytes(buf);
        using (var fs = File.Create(path))
            for (long left = size; left > 0; left -= buf.Length)
                fs.Write(buf, 0, (int)Math.Min(buf.Length, left));
        return Disc(size, path);
    }

    private string NewDrive()
    {
        var d = Path.Combine(_dir, "drive");
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void Fat32_and_big_iso_chooses_ul()
    {
        var t = new DriveTarget("E:\\", TargetFileSystem.Fat32, 100 * Gib);
        Assert.Equal(CopyMode.Ul, CopyPlanner.Choose(t, Disc(4_500_000_000), false));
        Assert.Equal(CopyMode.WholeIso, CopyPlanner.Choose(t, Disc(4_294_967_295), false));
    }

    [Fact]
    public void ExFat_big_iso_whole()
    {
        var t = new DriveTarget("E:\\", TargetFileSystem.ExFat, 100 * Gib);
        Assert.Equal(CopyMode.WholeIso, CopyPlanner.Choose(t, Disc(4_500_000_000), false));
    }

    [Fact]
    public void Old_opl_choice_forces_ul()
    {
        var t = new DriveTarget("E:\\", TargetFileSystem.ExFat, 100 * Gib);
        Assert.Equal(CopyMode.Ul, CopyPlanner.Choose(t, Disc(700 * Mib), true));
    }

    [Fact]
    public void Not_enough_space_is_refused_before_copy()
    {
        var t = new DriveTarget("E:\\", TargetFileSystem.ExFat, 3 * Gib);
        var msg = CopyPlanner.WhyCannotCopy(t, Disc(4 * Gib + Gib / 2), CopyMode.WholeIso, "X");
        Assert.NotNull(msg);
        Assert.Contains("espaço", msg);
        Assert.Contains("4,5 GB", msg);
        Assert.Contains("3,0 GB", msg);
    }

    [Fact]
    public void Space_needs_16_mib_spare()
    {
        var disc = Disc(Gib);
        Assert.Null(CopyPlanner.WhyCannotCopy(new DriveTarget(_dir, TargetFileSystem.Ntfs, Gib + 16 * Mib), disc, CopyMode.WholeIso, "Final Fantasy X"));
        Assert.NotNull(CopyPlanner.WhyCannotCopy(new DriveTarget(_dir, TargetFileSystem.Ntfs, Gib + 16 * Mib - 1), disc, CopyMode.WholeIso, "Final Fantasy X"));
    }

    [Fact]
    public void Whole_iso_over_4gb_on_fat32_is_refused_with_explanation()
    {
        var t = new DriveTarget("E:\\", TargetFileSystem.Fat32, 100 * Gib);
        var msg = CopyPlanner.WhyCannotCopy(t, Disc(4_500_000_000), CopyMode.WholeIso, "X");
        Assert.NotNull(msg);
        Assert.Contains("4 GB", msg);
        Assert.Contains("Em partes (OPL antigo)", msg);
        Assert.Null(CopyPlanner.WhyCannotCopy(t, Disc(4_500_000_000), CopyMode.Ul, "Final Fantasy X"));
    }

    [Fact]
    public void Ul_copy_is_refused_while_orphan_parts_of_the_same_code_exist()
    {
        var drive = NewDrive();
        var target = new DriveTarget(drive, TargetFileSystem.Fat32, 10 * Gib);
        var orphan = new UlEntry("Nome Antigo", Ffx, 1, DiscMedia.DVD);
        File.WriteAllBytes(Path.Combine(drive, orphan.PartFileName(0)), new byte[10]);

        var msg = CopyPlanner.WhyCannotCopy(target, Disc(Mib), CopyMode.Ul, "Final Fantasy X");

        Assert.NotNull(msg);
        Assert.Contains("Recuperar jogos", msg);
        // Another code is not blocked, and the whole-ISO mode does not care about ul parts.
        Assert.Null(CopyPlanner.WhyCannotCopy(target, Disc(Mib) with { Code = new GameCode("SLES_500.01") }, CopyMode.Ul, "X"));
        Assert.Null(CopyPlanner.WhyCannotCopy(target, Disc(Mib), CopyMode.WholeIso, "Final Fantasy X"));
    }

    [Fact]
    public void Orphan_parts_with_a_repair_stopped_in_the_middle_point_to_undo_never_to_delete()
    {
        var drive = NewDrive();
        var target = new DriveTarget(drive, TargetFileSystem.Fat32, 10 * Gib);
        File.WriteAllBytes(Path.Combine(drive, new UlEntry("Nome Antigo", Ffx, 1, DiscMedia.DVD).PartFileName(0)), new byte[10]);
        var folder = UlRepairUndo.NewFolder(drive, DateTime.Now);
        Directory.CreateDirectory(folder);
        UlRepairUndo.WriteRecord(folder, new UlRepairRecord(1, UlRepairRecord.Writing, DateTime.UtcNow, false, null, UlRepairUndo.Sha([1]), []));

        var msg = CopyPlanner.WhyCannotCopy(target, Disc(Mib), CopyMode.Ul, "Final Fantasy X");

        Assert.NotNull(msg);
        Assert.Contains("Devolver o ul.cfg antigo", msg);
        Assert.DoesNotContain("Apagar sobras", msg);
    }

    [Fact]
    public void Locked_ul_cfg_becomes_a_clear_problem_not_an_exception()
    {
        var drive = NewDrive();
        UlCfgFile.Add(drive, new UlEntry("Other", new GameCode("SLES_500.01"), 1, DiscMedia.DVD));
        var target = new DriveTarget(drive, TargetFileSystem.Fat32, 10 * Gib);
        using var lockIt = new FileStream(Path.Combine(drive, "ul.cfg"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var msg = CopyPlanner.WhyCannotCopy(target, Disc(Mib), CopyMode.Ul, "Final Fantasy X");

        Assert.NotNull(msg);
        Assert.Contains("ul.cfg", msg);
        Assert.Contains("em uso", msg);
    }

    [Fact]
    public async Task Existing_destination_is_refused()
    {
        var disc = RealIso(Mib);
        var drive = NewDrive();
        var target = new DriveTarget(drive, TargetFileSystem.Ntfs, 10 * Gib);
        await new GameCopier().CopyAsync(disc, "Final Fantasy X", target, CopyMode.WholeIso, null, CancellationToken.None);
        var msg = CopyPlanner.WhyCannotCopy(target, disc, CopyMode.WholeIso, "Final Fantasy X");
        Assert.NotNull(msg);
        Assert.Contains("já existe", msg, StringComparison.OrdinalIgnoreCase);
        // Same game code under a different title (e.g. a patched edition) is allowed.
        Assert.Null(CopyPlanner.WhyCannotCopy(target, disc, CopyMode.WholeIso, "Final Fantasy X Patch"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GameCopier().CopyAsync(disc, "Final Fantasy X", target, CopyMode.WholeIso, null, CancellationToken.None));
    }

    [Fact]
    public async Task Ul_code_already_in_ul_cfg_is_refused()
    {
        var disc = RealIso(Mib);
        var target = new DriveTarget(NewDrive(), TargetFileSystem.Ntfs, 10 * Gib);
        Assert.Null(CopyPlanner.WhyCannotCopy(target, disc, CopyMode.Ul, "A"));
        await new GameCopier().CopyAsync(disc, "A", target, CopyMode.Ul, null, CancellationToken.None);
        Assert.NotNull(CopyPlanner.WhyCannotCopy(target, disc, CopyMode.Ul, "B"));
    }

    [Fact]
    public async Task Game_already_on_drive_is_reported_before_lack_of_space()
    {
        // Achado no pendrive real (01/12/2026): o jogo já gravado aparecia como "falta espaço".
        var disc = RealIso(Mib);
        var root = NewDrive();
        await new GameCopier().CopyAsync(disc, "A", new DriveTarget(root, TargetFileSystem.Ntfs, 10 * Gib), CopyMode.Ul, null, CancellationToken.None);
        var full = new DriveTarget(root, TargetFileSystem.Ntfs, 0);
        Assert.Contains("Já existe", CopyPlanner.WhyCannotCopy(full, disc, CopyMode.Ul, "A"));
    }

    [Fact]
    public async Task Ul_on_fat32_checks_part_extents_without_failing()
    {
        var disc = RealIso(3 * Mib);
        var target = new DriveTarget(NewDrive(), TargetFileSystem.Fat32, 10 * Gib);   // declared FAT32, real disk NTFS
        var r = await new GameCopier().CopyAsync(disc, "A", target, CopyMode.Ul, null, CancellationToken.None);
        Assert.True(r.Warning is null || r.Warning == GameCopier.FragmentedWarning);
    }

    [Fact]
    public void FromRoot_reads_free_space_and_file_system_of_a_folder()
    {
        var t = DriveTarget.FromRoot(_dir);
        Assert.Equal(Path.GetFullPath(_dir), t.Root);
        Assert.True(t.FreeBytes > 0);
    }

    [Fact]
    public async Task Copy_writes_final_name_only_at_end()
    {
        var disc = RealIso(20 * Mib);
        var drive = NewDrive();
        var finalPath = Path.Combine(drive, "DVD", GameFileName.ForIso(Ffx, "Final Fantasy X"));
        bool sawPart = false, sawFinalEarly = false;
        int reports = 0;
        var progress = new SyncProgress(p =>
        {
            reports++;
            Assert.Contains(p.Stage, new[] { "Copiando o jogo", "Conferindo o que foi gravado" });
            if (p.BytesDone < p.BytesTotal)
            {
                if (File.Exists(finalPath)) sawFinalEarly = true;
                if (File.Exists(finalPath + ".part")) sawPart = true;
            }
        });
        var target = new DriveTarget(drive, TargetFileSystem.Ntfs, 10 * Gib);

        var result = await new GameCopier().CopyAsync(disc, "Final Fantasy X", target, CopyMode.WholeIso, progress, CancellationToken.None);

        Assert.True(sawPart);
        Assert.False(sawFinalEarly);
        Assert.True(reports >= 1);
        Assert.Equal(finalPath, result.FinalPath);
        Assert.Null(result.Warning);   // not FAT32: no extent check
        Assert.False(File.Exists(finalPath + ".part"));
        Assert.Equal(20 * Mib, new FileInfo(finalPath).Length);
        Assert.Equal(File.ReadAllBytes(disc.IsoPath), File.ReadAllBytes(finalPath));
    }

    [Fact]
    public async Task Cd_media_goes_to_CD_folder()
    {
        var disc = RealIso(Mib) with { Media = DiscMedia.CD };
        var target = new DriveTarget(NewDrive(), TargetFileSystem.Ntfs, 10 * Gib);
        var r = await new GameCopier().CopyAsync(disc, "Jogo", target, CopyMode.WholeIso, null, CancellationToken.None);
        Assert.Equal("CD", Path.GetFileName(Path.GetDirectoryName(r.FinalPath)));
    }

    [Fact]
    public async Task Cancelled_copy_leaves_only_part_and_cleanup_removes_it()
    {
        var disc = RealIso(20 * Mib);
        var drive = NewDrive();
        var finalPath = Path.Combine(drive, "DVD", GameFileName.ForIso(Ffx, "Final Fantasy X"));
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(_ => cts.Cancel());
        var target = new DriveTarget(drive, TargetFileSystem.Ntfs, 10 * Gib);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new GameCopier().CopyAsync(disc, "Final Fantasy X", target, CopyMode.WholeIso, progress, cts.Token));
        Assert.False(File.Exists(finalPath));
        Assert.Empty(Directory.GetFiles(Path.Combine(drive, "DVD")));   // the copier already removed its own .part

        // A .part left by a yanked drive is removed by CleanupPartials (DVD, CD, ART and root only).
        Directory.CreateDirectory(Path.Combine(drive, "CD"));
        File.WriteAllText(finalPath + ".part", "x");
        File.WriteAllText(Path.Combine(drive, "CD", "SLUS_203.12.Jogo.iso.part"), "x");
        File.WriteAllText(Path.Combine(drive, "ul.0A1B2C3D.SLUS_203.12.00.part"), "x");
        Directory.CreateDirectory(Path.Combine(drive, "OTHER"));
        File.WriteAllText(Path.Combine(drive, "OTHER", "c.iso.part"), "x");
        Assert.Equal(3, GameCopier.CleanupPartials(drive));
        Assert.True(File.Exists(Path.Combine(drive, "OTHER", "c.iso.part")));
        Assert.Empty(Directory.GetFiles(Path.Combine(drive, "DVD")));
        Assert.Empty(Directory.GetFiles(Path.Combine(drive, "CD")));
    }

    [Fact]
    public void CleanupPartials_keeps_part_files_the_app_did_not_create()
    {
        // Someone else's downloads and notes on the owner.s drive must survive.
        var drive = NewDrive();
        foreach (var d in new[] { "DVD", "CD", "ART" }) Directory.CreateDirectory(Path.Combine(drive, d));
        string[] keep =
        [
            Path.Combine(drive, "download.part"),
            Path.Combine(drive, "foo.part"),
            Path.Combine(drive, "ul.cfg.part"),
            Path.Combine(drive, "ul.XYZ.SLUS_203.12.00.part"),
            Path.Combine(drive, "DVD", "foo.part"),
            Path.Combine(drive, "DVD", "filme.mkv.part"),
            Path.Combine(drive, "CD", "a.part"),
            Path.Combine(drive, "ART", "foto.jpg.part"),
            Path.Combine(drive, "ART", "SLUS_203.12_XXX.png.part"),
        ];
        foreach (var f in keep) File.WriteAllText(f, "x");

        Assert.Equal(0, GameCopier.CleanupPartials(drive));
        foreach (var f in keep) Assert.True(File.Exists(f), f);
    }

    [Fact]
    public void CleanupPartials_also_removes_art_part_files()
    {
        var drive = NewDrive();
        Directory.CreateDirectory(Path.Combine(drive, "ART"));
        File.WriteAllText(Path.Combine(drive, "ART", "SLUS_203.12_COV.png.part"), "x");
        File.WriteAllText(Path.Combine(drive, "ART", "SLUS_203.12_ICO.png"), "keep");
        Assert.Equal(1, GameCopier.CleanupPartials(drive));
        Assert.False(File.Exists(Path.Combine(drive, "ART", "SLUS_203.12_COV.png.part")));
        Assert.True(File.Exists(Path.Combine(drive, "ART", "SLUS_203.12_ICO.png")));
    }

    [Fact]
    public void CleanupPartials_removes_vmc_cfg_and_cht_part_files_only()
    {
        var drive = NewDrive();
        foreach (var d in new[] { "VMC", "CFG", "CHT" }) Directory.CreateDirectory(Path.Combine(drive, d));
        string[] gone =
        [
            Path.Combine(drive, "VMC", "SLUS_203.12_0.bin.part"),
            Path.Combine(drive, "CFG", "SLUS_203.12.cfg.part"),
            Path.Combine(drive, "CHT", "SLUS_203.12.cht.part"),
        ];
        string[] keep =
        [
            Path.Combine(drive, "VMC", "SLUS_203.12_0.bin"),
            Path.Combine(drive, "VMC", "foo.part"),
            Path.Combine(drive, "CFG", "SLUS_203.12.cfg"),
            Path.Combine(drive, "CHT", "SLUS_203.12.cht"),
        ];
        foreach (var f in gone.Concat(keep)) File.WriteAllText(f, "x");

        Assert.Equal(3, GameCopier.CleanupPartials(drive));
        foreach (var f in gone) Assert.False(File.Exists(f), f);
        foreach (var f in keep) Assert.True(File.Exists(f), f);
    }

    [Fact]
    public void CleansPs1Partials()
    {
        var drive = NewDrive();
        Directory.CreateDirectory(Path.Combine(drive, "POPS"));
        Directory.CreateDirectory(Path.Combine(drive, "ART"));
        File.WriteAllText(Path.Combine(drive, "POPS", "x.VCD.part"), "x");
        File.WriteAllText(Path.Combine(drive, "POPS", "D1_Jogo (USA).vcd.part"), "x");
        File.WriteAllText(Path.Combine(drive, "ART", "XX.Jogo (USA).ELF_COV.png.part"), "x");
        File.WriteAllText(Path.Combine(drive, "ART", "XX.D1_Jogo.ELF_BG.jpg.part"), "x");
        string[] keep =
        [
            Path.Combine(drive, "POPS", "keep.part"),
            Path.Combine(drive, "POPS", "x.VCD"),
            Path.Combine(drive, "ART", "XX.Jogo.ELF_COV.png"),
            Path.Combine(drive, "ART", "Jogo.ELF_COV.png.part"),
        ];
        foreach (var f in keep) File.WriteAllText(f, "x");

        Assert.Equal(4, GameCopier.CleanupPartials(drive));
        Assert.False(File.Exists(Path.Combine(drive, "POPS", "x.VCD.part")));
        Assert.False(File.Exists(Path.Combine(drive, "ART", "XX.Jogo (USA).ELF_COV.png.part")));
        foreach (var f in keep) Assert.True(File.Exists(f), f);
    }

    [Fact]
    public async Task Ul_mode_splits_and_returns_ul_cfg_path()
    {
        var disc = RealIso(5 * Mib);
        var drive = NewDrive();
        var target = new DriveTarget(drive, TargetFileSystem.Fat32, 10 * Gib);
        var r = await new GameCopier().CopyAsync(disc, "Final Fantasy X", target, CopyMode.Ul, null, CancellationToken.None);
        Assert.Equal(Path.Combine(drive, "ul.cfg"), r.FinalPath);
        Assert.True(File.Exists(r.FinalPath));
    }

    [Fact]
    public void File_of_a_single_cluster_has_one_extent()
    {
        // 4 KB: too big to live inside the MFT record, too small to be split on 4 KB (or larger) clusters. The old 1 MiB
        // file could come out fragmented on a nearly full disk, so the test failed at random.
        var path = Path.Combine(_dir, "small.bin");
        File.WriteAllBytes(path, new byte[4096]);
        Assert.Equal(1, FragmentationChecker.CountExtents(path));
    }

    [Fact]
    public void Empty_file_has_zero_extents()
    {
        var path = Path.Combine(_dir, "empty.bin");
        File.WriteAllBytes(path, []);
        Assert.Equal(0, FragmentationChecker.CountExtents(path));
    }

    [Fact]
    public async Task New_naming_copies_without_the_code_and_still_detects_a_collision()
    {
        var disc = RealIso(Mib);
        var target = new DriveTarget(NewDrive(), TargetFileSystem.Ntfs, 10 * Gib) { Naming = IsoNaming.New };
        var r = await new GameCopier().CopyAsync(disc, "Tekken 5", target, CopyMode.WholeIso, null, CancellationToken.None);
        Assert.Equal("Tekken 5.iso", Path.GetFileName(r.FinalPath));
        Assert.NotNull(CopyPlanner.WhyCannotCopy(target, disc, CopyMode.WholeIso, "Tekken 5"));
    }
}
