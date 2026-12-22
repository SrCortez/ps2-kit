using System.Text;
using PS2Kit.Core.Check;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.TestIso;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Check;

/// <summary>Only temporary folders and tiny fake ISOs (TestIsoBuilder); never a real game image or disk.</summary>
public sealed class DriveCheckerTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-check-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;

    public DriveCheckerTests()
    {
        _root = Path.Combine(_tmp, "drive");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { /* best effort */ }
    }

    private void AllFolders()
    {
        foreach (var f in DriveChecker.ExpectedFolders) Directory.CreateDirectory(Path.Combine(_root, f));
    }

    private string PutIso(string relDir, string fileName, string code, int padBytes = 0)
    {
        var cnf = Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\" + code + ";1\r\nVER = 1.00\r\n");
        var b = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).AddFile("", code, [1]);
        if (padBytes > 0) b.AddRootFile("PAD.BIN", new byte[padBytes]);
        var src = b.Build(Path.Combine(_tmp, "src"));
        var dir = Path.Combine(_root, relDir);
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, fileName);
        File.Copy(src, dest);
        return dest;
    }

    private void Cover(string code) => File.WriteAllBytes(Path.Combine(_root, "ART", code + "_COV.png"), Art.TestImages.Png(140, 200));

    private static CheckOptions Opts(string fs = "FAT32", int cluster = 32_768, long cdMax = 734_003_200) =>
        new(new VolumeFacts(fs, cluster), CdMaxBytes: cdMax);

    [Fact]
    public void Clean_drive_has_no_findings()
    {
        AllFolders();
        PutIso("CD", "SLUS_203.12.Alpha.iso", "SLUS_203.12");
        Cover("SLUS_203.12");

        var r = DriveChecker.Check(_root, Opts());

        Assert.Empty(r.Issues);
        Assert.Equal(1, r.GamesSeen);
    }

    [Fact]
    public void Missing_folders_are_tips_with_create_fix()
    {
        var r = DriveChecker.Check(_root, Opts());
        var missing = r.Issues.Where(i => i.Area == CheckArea.Folders).ToList();
        Assert.Equal(DriveChecker.ExpectedFolders.Length, missing.Count);
        Assert.All(missing, i => Assert.Equal(FixKind.CreateFolder, i.Fix!.Kind));

        DriveCheckFixer.Apply(_root, missing[0].Fix!);
        Assert.True(Directory.Exists(missing[0].Fix!.Target));
    }

    [Fact]
    public void Look_alike_folder_gets_rename_fix_and_no_create()
    {
        AllFolders();
        Directory.Delete(Path.Combine(_root, "ART"));
        Directory.CreateDirectory(Path.Combine(_root, "Capas"));

        var r = DriveChecker.Check(_root, Opts());

        var i = Assert.Single(r.Issues, x => x.Area == CheckArea.Folders);
        Assert.Contains("ART", i.Title);
        Assert.Equal(FixKind.MoveFolder, i.Fix!.Kind);
        DriveCheckFixer.Apply(_root, i.Fix);
        Assert.True(Directory.Exists(Path.Combine(_root, "ART")));
    }

    [Fact]
    public void Look_alike_folder_without_fix_when_right_one_exists()
    {
        AllFolders();
        Directory.CreateDirectory(Path.Combine(_root, "ISO"));
        var i = Assert.Single(DriveChecker.Check(_root, Opts()).Issues);
        Assert.Null(i.Fix);
    }

    [Fact]
    public void Nested_dvd_folder_is_problem_and_moves_to_root()
    {
        AllFolders();
        Directory.Delete(Path.Combine(_root, "DVD"));
        Directory.CreateDirectory(Path.Combine(_root, "PS2", "DVD"));

        var r = DriveChecker.Check(_root, Opts());
        var i = Assert.Single(r.Issues, x => x.Area == CheckArea.Folders);
        Assert.Equal(CheckSeverity.Problem, i.Severity);
        DriveCheckFixer.Apply(_root, i.Fix!);
        Assert.True(Directory.Exists(Path.Combine(_root, "DVD")));
    }

    [Fact]
    public void Cd_game_in_dvd_is_moved_to_cd()
    {
        AllFolders();
        var iso = PutIso("DVD", "SLUS_203.12.Alpha.iso", "SLUS_203.12");
        Cover("SLUS_203.12");

        var i = Assert.Single(DriveChecker.Check(_root, Opts()).Issues);
        Assert.Equal(CheckArea.Games, i.Area);
        DriveCheckFixer.Apply(_root, i.Fix!);
        Assert.False(File.Exists(iso));
        Assert.True(File.Exists(Path.Combine(_root, "CD", "SLUS_203.12.Alpha.iso")));
    }

    [Fact]
    public void Dvd_game_in_cd_is_flagged_by_size()
    {
        AllFolders();
        PutIso("CD", "SLUS_203.12.Alpha.iso", "SLUS_203.12", padBytes: 40_000);
        Cover("SLUS_203.12");

        var i = Assert.Single(DriveChecker.Check(_root, Opts(cdMax: 20_000)).Issues);
        Assert.EndsWith(Path.Combine("DVD", "SLUS_203.12.Alpha.iso"), i.Fix!.Target);
    }

    [Fact]
    public void Iso_in_root_and_in_subfolder_are_problems()
    {
        AllFolders();
        PutIso("", "SLUS_203.12.Alpha.iso", "SLUS_203.12");
        PutIso(Path.Combine("DVD", "Jogos"), "SLUS_200.00.Beta.iso", "SLUS_200.00");
        Cover("SLUS_203.12"); Cover("SLUS_200.00");

        var games = DriveChecker.Check(_root, Opts()).Issues.Where(x => x.Area == CheckArea.Games).ToList();
        Assert.Equal(2, games.Count);
        Assert.All(games, g => Assert.Equal(CheckSeverity.Problem, g.Severity));
        Assert.All(games, g => Assert.Contains(Path.Combine(_root, "CD"), g.Fix!.Target));
    }

    [Fact]
    public void Wrong_code_in_name_is_renamed_to_disc_code()
    {
        AllFolders();
        PutIso("CD", "SLUS_999.99.Alpha.iso", "SLUS_203.12");
        Cover("SLUS_203.12");

        var i = Assert.Single(DriveChecker.Check(_root, Opts()).Issues);
        Assert.Equal(CheckSeverity.Problem, i.Severity);
        Assert.EndsWith("SLUS_203.12.Alpha.iso", i.Fix!.Target);
        DriveCheckFixer.Apply(_root, i.Fix);
        Assert.True(File.Exists(Path.Combine(_root, "CD", "SLUS_203.12.Alpha.iso")));
    }

    [Theory]
    [InlineData("FAT32")]
    [InlineData("exFAT")]
    public void Plain_iso_name_is_flagged_and_renamed_with_code_from_system_cnf(string fs)
    {
        AllFolders();
        var file = PutIso("DVD", "Tekken 5.iso", "SLUS_205.52", padBytes: 800_000);
        Cover("SLUS_205.52");

        var i = Assert.Single(DriveChecker.Check(_root, Opts(fs, cdMax: 100_000)).Issues, x => x.Area == CheckArea.Games);
        Assert.Contains("código", i.Title);
        Assert.Contains("não aparece no OPL mais novo", i.Explanation);
        Assert.Equal("SLUS_205.52.Tekken 5.iso", Path.GetFileName(i.Fix!.Target));

        DriveCheckFixer.Apply(_root, i.Fix);
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(Path.Combine(_root, "DVD", "SLUS_205.52.Tekken 5.iso")));
        Assert.DoesNotContain(DriveChecker.Check(_root, Opts(fs, cdMax: 100_000)).Issues, x => x.Area == CheckArea.Games);
    }

    [Fact]
    public async Task Plain_zso_name_on_exfat_is_flagged_and_gets_the_code()
    {
        AllFolders();
        var iso = PutIso("CD", "Alpha.iso", "SLUS_203.12");
        using (var input = File.OpenRead(iso))
        using (var output = File.Create(Path.ChangeExtension(iso, ".zso")))
            await PS2Kit.Core.Zso.ZsoWriter.WriteAsync(input, output, 4_294_967_295L, null, CancellationToken.None);
        File.Delete(iso);
        Cover("SLUS_203.12");

        var i = Assert.Single(DriveChecker.Check(_root, Opts("exFAT")).Issues, x => x.Area == CheckArea.Games);
        Assert.Contains("não tem o código", i.Title);
        Assert.Equal("SLUS_203.12.Alpha.zso", Path.GetFileName(i.Fix!.Target));
    }

    [Fact]
    public void Plain_iso_name_has_no_fix_when_target_exists()
    {
        AllFolders();
        PutIso("CD", "Alpha.iso", "SLUS_203.12");
        File.WriteAllBytes(Path.Combine(_root, "CD", "SLUS_203.12.Alpha.iso"), [9]);
        Cover("SLUS_203.12");

        var i = DriveChecker.Check(_root, Opts("exFAT")).Issues.First(x => x.Title.Contains("\"Alpha.iso\" não tem"));
        Assert.Null(i.Fix);
    }

    [Fact]
    public void Plain_iso_name_without_system_cnf_is_not_renamed()
    {
        AllFolders();
        Directory.CreateDirectory(Path.Combine(_root, "CD"));
        File.WriteAllBytes(Path.Combine(_root, "CD", "Alpha.iso"), new byte[4096]);

        var r = DriveChecker.Check(_root, Opts("exFAT")).Issues;
        Assert.All(r, x => Assert.Null(x.Fix));
        Assert.True(File.Exists(Path.Combine(_root, "CD", "Alpha.iso")));
    }

    [Fact]
    public void Long_name_is_shortened()
    {
        AllFolders();
        var title = new string('A', 80);
        PutIso("CD", "SLUS_203.12." + title + ".iso", "SLUS_203.12");
        Cover("SLUS_203.12");

        var i = Assert.Single(DriveChecker.Check(_root, Opts()).Issues);
        Assert.Contains("longo", i.Title);
        Assert.Equal("SLUS_203.12." + new string('A', 64) + ".iso", Path.GetFileName(i.Fix!.Target));
    }

    [Fact]
    public void Unreadable_iso_is_problem_without_fix()
    {
        AllFolders();
        File.WriteAllBytes(Path.Combine(_root, "CD", "SLUS_203.12.Ruim.iso"), new byte[4096]);

        var i = Assert.Single(DriveChecker.Check(_root, Opts()).Issues, x => x.Area == CheckArea.Games);
        Assert.Equal(CheckSeverity.Problem, i.Severity);
        Assert.Null(i.Fix);
    }

    [Fact]
    public void Bin_and_zip_in_dvd_are_explained()
    {
        AllFolders();
        File.WriteAllBytes(Path.Combine(_root, "DVD", "jogo.bin"), [0]);
        File.WriteAllBytes(Path.Combine(_root, "DVD", "jogo.7z"), [0]);
        var games = DriveChecker.Check(_root, Opts()).Issues.Where(x => x.Area == CheckArea.Games).ToList();
        Assert.Equal(2, games.Count);
        Assert.All(games, g => Assert.Null(g.Fix));
    }

    [Fact]
    public void Duplicate_codes_are_reported()
    {
        AllFolders();
        PutIso("CD", "SLUS_203.12.Alpha.iso", "SLUS_203.12");
        PutIso("CD", "SLUS_203.12.Alpha 2.iso", "SLUS_203.12");
        Cover("SLUS_203.12");
        Assert.Contains(DriveChecker.Check(_root, Opts()).Issues, x => x.Title.Contains("2 vezes"));
    }

    [Fact]
    public void Big_file_warned_when_checking_a_plain_folder()
    {
        AllFolders();
        PutIso("CD", "SLUS_203.12.Alpha.iso", "SLUS_203.12");
        Cover("SLUS_203.12");
        var r = DriveChecker.Check(_root, new CheckOptions(null, Fat32LimitBytes: 1000));
        Assert.Contains(r.Issues, x => x.Title.Contains("4 GB"));
        Assert.DoesNotContain(DriveChecker.Check(_root, new CheckOptions(new VolumeFacts("exFAT", 131072), Fat32LimitBytes: 1000)).Issues,
            x => x.Title.Contains("4 GB"));
    }

    [Fact]
    public void Art_near_miss_is_renamed_and_unknown_image_flagged()
    {
        AllFolders();
        PutIso("CD", "SLUS_203.12.Alpha.iso", "SLUS_203.12");
        File.WriteAllBytes(Path.Combine(_root, "ART", "slus-20312_cover.jpeg"), [1]);
        File.WriteAllBytes(Path.Combine(_root, "ART", "capa.png"), [1]);
        File.WriteAllBytes(Path.Combine(_root, "ART", "SLUS_999.99_COV.jpg"), [1]);

        var art = DriveChecker.Check(_root, Opts()).Issues.Where(x => x.Area == CheckArea.Art).ToList();
        var near = Assert.Single(art, x => x.Fix is not null);
        Assert.Equal("SLUS_203.12_COV.jpg", Path.GetFileName(near.Fix!.Target));
        Assert.Contains(art, x => x.Title.Contains("capa.png"));
        Assert.Contains(art, x => x.Title.Contains("não está no pendrive"));
        Assert.DoesNotContain(art, x => x.Title.Contains("sem capa")); // the near miss counts as its cover

        DriveCheckFixer.Apply(_root, near.Fix);
        Assert.True(File.Exists(Path.Combine(_root, "ART", "SLUS_203.12_COV.jpg")));
    }

    [Fact]
    public void Game_without_cover_is_a_tip()
    {
        AllFolders();
        PutIso("CD", "SLUS_203.12.Alpha.iso", "SLUS_203.12");
        var i = Assert.Single(DriveChecker.Check(_root, Opts()).Issues);
        Assert.Equal(CheckSeverity.Tip, i.Severity);
        Assert.Contains("sem capa", i.Title);
        Assert.Contains("\"Baixar capas que faltam\" na aba Jogos", i.Explanation); // the button's real name
    }

    [Fact]
    public void ExFat_tip_points_to_the_Apps_tab_by_its_name()
    {
        AllFolders();
        var i = Assert.Single(DriveChecker.Check(_root, Opts("exFAT", 131072)).Issues);
        Assert.Contains("aba Apps", i.Explanation);
        Assert.DoesNotContain("Aplicativos", i.Explanation);
    }

    [Fact]
    public void Ul_missing_and_wrong_size_parts_and_orphans()
    {
        AllFolders();
        var code = new GameCode("SLUS_203.12");
        var entry = new UlEntry("Alpha", code, 3, DiscMedia.DVD);
        UlCfgFile.Add(_root, entry);
        File.WriteAllBytes(Path.Combine(_root, entry.PartFileName(0)), new byte[100]);
        File.WriteAllBytes(Path.Combine(_root, entry.PartFileName(1)), new byte[99]); // wrong size
        // part 2 missing
        File.WriteAllBytes(Path.Combine(_root, "ul.0000ABCD.SLUS_200.00.00"), [1]); // orphan
        Cover("SLUS_203.12");

        var ul = DriveChecker.Check(_root, Opts() with { UlPartBytes = 100 }).Issues.Where(x => x.Area == CheckArea.Ul).ToList();
        Assert.Contains(ul, x => x.Title.StartsWith("Faltam partes") && x.Explanation.Contains("parte 3 de 3"));
        Assert.Contains(ul, x => x.Title.Contains("tamanho errado") && x.Explanation.StartsWith("Parte 2"));
        Assert.Contains(ul, x => x.Title.Contains("sem registro"));
    }

    [Fact]
    public void A_missing_ul_cfg_is_a_problem_and_never_sends_the_person_to_delete_the_parts()
    {
        AllFolders();
        File.WriteAllBytes(Path.Combine(_root, "ul.0000ABCD.SLUS_200.00.00"), [1]);
        File.WriteAllBytes(Path.Combine(_root, "ART", "SLUS_200.00_COV.png"), [1]);

        var issues = DriveChecker.Check(_root, Opts()).Issues;

        var ul = Assert.Single(issues, x => x.Area == CheckArea.Ul);
        Assert.Equal(CheckSeverity.Problem, ul.Severity);
        Assert.DoesNotContain("Apagar sobras", ul.Explanation);
        Assert.Contains("SLUS_200.00", ul.Explanation);
        // Its cover is not a leftover either: the game may still be whole.
        Assert.DoesNotContain(issues, x => x.Explanation.Contains("Limpar sobras"));
    }

    [Fact]
    public void Parts_out_of_the_list_are_said_to_be_maybe_a_whole_game()
    {
        AllFolders();
        UlCfgFile.Add(_root, new UlEntry("Alpha", new GameCode("SLUS_203.12"), 1, DiscMedia.DVD));
        File.WriteAllBytes(Path.Combine(_root, "ul.0000ABCD.SLUS_200.00.00"), [1]);
        var i = Assert.Single(DriveChecker.Check(_root, Opts()).Issues, x => x.Title.Contains("sem registro"));
        Assert.Contains("jogo completo", i.Explanation);
    }

    [Fact]
    public void Ul_with_trailing_bytes_is_flagged()
    {
        AllFolders();
        File.WriteAllBytes(Path.Combine(_root, "ul.cfg"), new byte[70]);
        var ul = DriveChecker.Check(_root, Opts()).Issues.Where(x => x.Area == CheckArea.Ul).ToList();
        Assert.Contains(ul, x => x.Title.Contains("sobrando"));
        Assert.Contains(ul, x => x.Title.Contains("estragado"));
    }

    [Theory]
    [InlineData("NTFS", 4096, CheckSeverity.Problem)]
    [InlineData("exFAT", 131072, CheckSeverity.Tip)]
    [InlineData("FAT32", 4096, CheckSeverity.Tip)]
    public void File_system_findings(string fs, int cluster, CheckSeverity expected)
    {
        AllFolders();
        var i = Assert.Single(DriveChecker.Check(_root, Opts(fs, cluster)).Issues);
        Assert.Equal(CheckArea.FileSystem, i.Area);
        Assert.Equal(expected, i.Severity);
    }

    [Fact]
    public void Check_never_changes_the_drive()
    {
        PutIso("", "Alpha.iso", "SLUS_203.12");
        Directory.CreateDirectory(Path.Combine(_root, "Capas"));
        File.WriteAllBytes(Path.Combine(_root, "ul.cfg"), new byte[70]);
        static string Snapshot(string root) => string.Join("|", Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Order().Select(p => p + ":" + (File.Exists(p) ? new FileInfo(p).Length : -1)));
        var before = Snapshot(_root);

        DriveChecker.Check(_root, Opts());

        Assert.Equal(before, Snapshot(_root));
    }

    [Fact]
    public void Fixer_refuses_outside_root_overwrite_and_vanished_source()
    {
        AllFolders();
        var a = Path.Combine(_root, "CD", "a.iso");
        var b = Path.Combine(_root, "CD", "b.iso");
        File.WriteAllBytes(a, [1]);
        File.WriteAllBytes(b, [2]);

        Assert.Throws<CheckFixException>(() => DriveCheckFixer.Apply(_root, new CheckFix(FixKind.MoveFile, a, b, "")));
        Assert.Throws<CheckFixException>(() => DriveCheckFixer.Apply(_root, new CheckFix(FixKind.MoveFile, a, Path.Combine(_tmp, "fora.iso"), "")));
        Assert.Throws<CheckFixException>(() => DriveCheckFixer.Apply(_root, new CheckFix(FixKind.MoveFile, Path.Combine(_root, "x.iso"), Path.Combine(_root, "y.iso"), "")));
        Assert.Equal([2], File.ReadAllBytes(b));
        Assert.True(File.Exists(a));
    }
}
