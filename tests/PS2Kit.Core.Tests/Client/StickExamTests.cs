using System.Text;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.TestIso;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Client;

public sealed class StickExamTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-exam-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_tmp, "stick");

    public StickExamTests() => Directory.CreateDirectory(Stick);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private static readonly FakeTitles Db = new(("SLUS_203.12", "Final Fantasy X"));

    private string Put(string relative, byte[]? data = null)
    {
        var path = Path.Combine(Stick, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data ?? [1, 2, 3]);
        return path;
    }

    private string PutRealIso(string relative, string code)
    {
        var cnf = Encoding.ASCII.GetBytes($"BOOT2 = cdrom0:\\{code};1\r\nVER = 1.00\r\n");
        var built = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).Build(Path.Combine(_tmp, "build"));
        var dest = Path.Combine(Stick, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Move(built, dest);
        return dest;
    }

    private void WriteUlCfg(params byte[][] records)
    {
        File.WriteAllBytes(Path.Combine(Stick, "ul.cfg"), records.SelectMany(r => r).ToArray());
    }

    private static byte[] UlRecord(string asciiName, string code, byte parts = 1)
    {
        var b = new UlEntry("x", new GameCode(code), parts, DiscMedia.DVD).ToBytes();
        Array.Clear(b, 0, 32);
        var name = Encoding.Latin1.GetBytes(asciiName);
        Array.Copy(name, b, name.Length);
        return b;
    }

    private (IReadOnlyList<InstalledGame> Games, ScanResult Scan) Scan()
    {
        var scan = DriveScanner.ScanWithCleanup(Stick);
        return (scan.Games, scan);
    }

    private ExamResult Exam(ITitleLookup? titles = null)
    {
        var (games, scan) = Scan();
        return StickExam.Examine(Stick, games, scan.OrphanUlParts, titles ?? Db);
    }

    [Fact]
    public void A_part_out_of_ul_cfg_may_be_a_whole_game()
    {
        var name = "ul.0000ABCD.SLUS_200.00.00";
        Directory.CreateDirectory(Stick);
        File.WriteAllBytes(Path.Combine(Stick, name), [1]);
        File.WriteAllBytes(Path.Combine(Stick, "lixo.txt"), [1]);
        var strays = StickExam.Examine(Stick, [], [Path.Combine(Stick, name)], Db).Strays;
        var part = Assert.Single(strays, s => s.RelativePath == name);
        Assert.True(part.MaybeGame);
        Assert.Contains("Recuperar jogos", part.Why);
        Assert.False(Assert.Single(strays, s => s.RelativePath == "lixo.txt").MaybeGame);
    }

    [Fact]
    public void Name_without_code_gets_code_and_title_from_the_database()
    {
        PutRealIso(Path.Combine("DVD", "Final Fantasy X.iso"), "SLUS_203.12");

        var exam = Exam();

        var fix = Assert.Single(exam.Names);
        Assert.Equal("Final Fantasy X.iso", fix.CurrentName);
        Assert.Equal("SLUS_203.12.Final Fantasy X.iso", fix.ProposedName);
        Assert.Contains("código", fix.Reason);
    }

    [Fact]
    public void Standard_name_is_left_alone()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));

        var exam = Exam();

        Assert.Empty(exam.Names);
        Assert.Empty(exam.NoCode);
    }

    [Fact]
    public void Code_only_name_without_database_title_is_not_proposed_a_doubled_name()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.iso"));

        Assert.Empty(Exam(new FakeTitles()).Names);
        Assert.Equal("SLUS_203.12.Final Fantasy X.iso", Assert.Single(Exam().Names).ProposedName);
    }

    [Fact]
    public void Zso_keeps_its_extension_and_is_not_flagged_when_correct()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.zso"));
        Put(Path.Combine("DVD", "SLES_500.01.Outro  Jogo.zso"));

        var exam = Exam();

        var fix = Assert.Single(exam.Names);
        Assert.Equal("SLES_500.01.Outro Jogo.zso", fix.ProposedName);
    }

    [Fact]
    public void Zso_without_code_goes_to_no_code_without_proposal()
    {
        Put(Path.Combine("DVD", "Jogo qualquer.zso"));

        var exam = Exam();

        Assert.Single(exam.NoCode);
        Assert.Empty(exam.Names);
    }

    [Fact]
    public void Too_long_title_is_cut_to_64_bytes()
    {
        var title = new string('A', 80);
        Put(Path.Combine("DVD", $"SLUS_203.12.{title}.iso"));

        var fix = Assert.Single(Exam(new FakeTitles()).Names);

        Assert.Equal($"SLUS_203.12.{new string('A', 64)}.iso", fix.ProposedName);
        Assert.Contains("longo", fix.Reason);
    }

    [Fact]
    public void Forbidden_character_is_replaced()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Jogo  Bom .iso"));

        var fix = Assert.Single(Exam(new FakeTitles()).Names);

        Assert.Equal("SLUS_203.12.Jogo Bom.iso", fix.ProposedName);
        Assert.Contains("caracteres", fix.Reason);
    }

    [Fact]
    public void Bad_ul_name_is_fixed_to_ascii()
    {
        WriteUlCfg(UlRecord("Jogo Ação", "SLUS_203.12"));

        var fix = Assert.Single(Exam(new FakeTitles()).Names);

        Assert.Equal("ul:SLUS_203.12", fix.Key);
        Assert.Equal("Jogo Acao", fix.ProposedName);
    }

    [Fact]
    public void Missing_front_and_incomplete_art_are_told_apart()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));
        Put(Path.Combine("DVD", "SLES_500.01.Outro Jogo.iso"));
        Put(Path.Combine("ART", "SLES_500.01_COV.jpg"));

        var exam = Exam();

        Assert.Equal(2, exam.Art.Count);
        var none = exam.Art.Single(a => a.Game.Code!.Value.Value == "SLUS_203.12");
        Assert.True(none.NoFront);
        var partial = exam.Art.Single(a => a.Game.Code!.Value.Value == "SLES_500.01");
        Assert.False(partial.NoFront);
        Assert.Equal(7, partial.Missing.Count);
        Assert.DoesNotContain(ArtType.COV, partial.Missing);
    }

    [Fact]
    public void Complete_art_is_not_listed()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));
        foreach (var t in Enum.GetNames<ArtType>()) Put(Path.Combine("ART", $"SLUS_203.12_{t}.jpg"));

        Assert.Empty(Exam().Art);
    }

    [Fact]
    public void Duplicate_code_lists_both_copies()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));
        WriteUlCfg(UlRecord("Final Fantasy X", "SLUS_203.12"));
        Put("ul.00000000.SLUS_203.12.00");

        var one = Assert.Single(Exam().Duplicates);
        Assert.Equal(2, one.Copies.Count);
        Assert.True(one.CanChoose);

        // Two ul records of one code: warning only.
        WriteUlCfg(UlRecord("Final Fantasy X", "SLUS_203.12"), UlRecord("FFX copia", "SLUS_203.12"));
        var two = Assert.Single(Exam().Duplicates);
        Assert.Equal(3, two.Copies.Count);
        Assert.False(two.CanChoose);
    }

    [Fact]
    public void Strays_are_listed_and_never_deleted()
    {
        Put(Path.Combine("fotos", "a.jpg"), new byte[500]);
        Put(Path.Combine("DVD", "leia.txt"), new byte[10]);
        Put("OPNPS2LD.ELF");
        Put("conf.cfg");
        Put(Path.Combine("System Volume Information", "x.dat"));
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));
        Put("ul.12345678.SLUS_204.00.00"); // part without a record
        var before = Directory.EnumerateFiles(Stick, "*", SearchOption.AllDirectories).Order().ToList();

        var exam = Exam();

        var paths = exam.Strays.Select(s => s.RelativePath).ToList();
        Assert.Contains("fotos", paths);
        Assert.Contains(Path.Combine("DVD", "leia.txt"), paths);
        Assert.Contains("ul.12345678.SLUS_204.00.00", paths);
        Assert.DoesNotContain(paths, p => p.Contains("OPNPS2LD", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(paths, p => p.Contains("System Volume", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(paths, p => p.Contains("conf.cfg", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(3, paths.Count);
        var fotos = exam.Strays.Single(s => s.RelativePath == "fotos");
        Assert.True(fotos.IsFolder);
        Assert.Equal(500, fotos.SizeBytes);
        Assert.Equal(before, Directory.EnumerateFiles(Stick, "*", SearchOption.AllDirectories).Order().ToList());
    }

    [Fact]
    public void Stray_folder_of_the_kit_says_what_it_is()
    {
        Put(Path.Combine("PS2KIT", "ul", "20261217-102030", "conserto.json"), new byte[10]);

        var kit = Assert.Single(Exam().Strays);

        Assert.Equal("PS2KIT", kit.RelativePath);
        Assert.True(kit.IsFolder);
        Assert.Equal("Cópias de segurança feitas pelo PS2 Kit.", kit.Why);
    }

    [Fact]
    public void Opl_folders_with_files_are_listed_with_size()
    {
        Put(Path.Combine("VMC", "a.bin"), new byte[1000]);
        Directory.CreateDirectory(Path.Combine(Stick, "CFG"));

        var exam = Exam();

        var vmc = Assert.Single(exam.OplFolders);
        Assert.Equal(new OplFolder("VMC", 1000, 1), vmc);
        Assert.Empty(exam.Strays);
    }

    [Fact]
    public void Boot_opl_and_popstarter_folders_are_opl_folders_that_can_be_kept()
    {
        // B-02: the stick opens the OPL from BOOT\BOOT.ELF, OPL\ keeps its settings and POPSTARTER\ the exFAT drivers of PS1.
        Put(Path.Combine("BOOT", "BOOT.ELF"), new byte[300]);
        Put(Path.Combine("OPL", "conf_opl.cfg"), new byte[20]);
        Put(Path.Combine("POPSTARTER", "usbd.irx"), new byte[40]);
        Put(Path.Combine("POPSTARTER", "usbhdfsd.irx"), new byte[60]);
        Put(Path.Combine("VMC", "a.bin"), new byte[1000]);

        var exam = Exam();

        Assert.Equal(["VMC", "BOOT", "OPL", "POPSTARTER"], exam.OplFolders.Select(f => f.Name));
        Assert.Contains(new OplFolder("BOOT", 300, 1), exam.OplFolders);
        Assert.Contains(new OplFolder("OPL", 20, 1), exam.OplFolders);
        Assert.Contains(new OplFolder("POPSTARTER", 100, 2), exam.OplFolders);
        Assert.Empty(exam.Strays);   // POPSTARTER is no longer "a folder that is not the OPL's"
    }

    private void PutKit(string folder = "KIT-OPL")
    {
        Put(Path.Combine(folder, "BOOT", "BOOT.ELF"), new byte[100]);
        Put(Path.Combine(folder, "BOOT", "BOOT2.ELF"), new byte[50]);
        Put(Path.Combine(folder, "OPL", "conf_apps.cfg"), new byte[30]);
        Put(Path.Combine(folder, "LEIA-ME-ATUALIZAR.txt"), new byte[20]);
    }

    [Fact]
    public void The_opl_kit_built_by_the_program_is_not_a_stray_and_can_be_kept_when_formatting()
    {
        PutKit();

        var exam = Exam();

        Assert.Equal(new OplFolder("KIT-OPL", 200, 4), Assert.Single(exam.OplFolders));
        Assert.Empty(exam.Strays);
    }

    [Theory]
    [InlineData("LEIA-ME-ATUALIZAR.txt")]                 // no readme: not the kit
    [InlineData("BOOT/BOOT.ELF")]                         // no OPL to copy: not the kit
    public void A_folder_named_kit_opl_without_the_kit_inside_is_still_a_stray(string missing)
    {
        PutKit();
        File.Delete(Path.Combine(Stick, "KIT-OPL", missing.Replace('/', Path.DirectorySeparatorChar)));

        var stray = Assert.Single(Exam().Strays);
        Assert.Equal("KIT-OPL", stray.RelativePath);
    }

    [Fact]
    public void A_folder_named_kit_opl_with_other_things_of_the_person_is_still_a_stray()
    {
        PutKit();
        Put(Path.Combine("KIT-OPL", "minhas fotos", "foto.jpg"), new byte[10]);

        Assert.Equal("KIT-OPL", Assert.Single(Exam().Strays).RelativePath);
        Assert.Empty(Exam().OplFolders);
    }

    [Fact]
    public void Themes_kept_aside_are_not_a_stray()
    {
        Put(Path.Combine("TEMAS-GUARDADOS", "thm_Azul 2026-12-14", "conf_theme.cfg"), new byte[70]);

        var exam = Exam();

        Assert.Equal(new OplFolder("TEMAS-GUARDADOS", 70, 1), Assert.Single(exam.OplFolders));
        Assert.Empty(exam.Strays);
    }

    [Fact]
    public void The_original_art_kept_by_the_check_is_not_a_stray_and_can_be_kept_when_formatting()
    {
        Put(Path.Combine("ARTES-ORIGINAIS", "2026-12-13", "SLUS_203.12_COV.jpg"), new byte[70]);

        var exam = Exam();

        Assert.Equal(new OplFolder("ARTES-ORIGINAIS", 70, 1), Assert.Single(exam.OplFolders));
        Assert.Empty(exam.Strays);
    }

    [Fact]
    public void Loose_elf_and_cfg_files_of_the_root_are_listed_apart_and_are_not_strays()
    {
        // B-02: they are not offered as strays (nothing changes there), but the review can say that the formatting erases them.
        Put("BOOT.ELF", new byte[500]);
        Put("conf_apps.cfg", new byte[30]);
        Put("conf_opl.cfg", new byte[10]);
        Put("ul.cfg", []);
        Put("leiame.txt", new byte[5]);

        var exam = Exam();

        Assert.Equal(["BOOT.ELF", "conf_apps.cfg", "conf_opl.cfg"], exam.RootFiles.Select(f => f.RelativePath));
        Assert.Equal(500, exam.RootFiles[0].SizeBytes);
        Assert.Equal("leiame.txt", Assert.Single(exam.Strays).RelativePath);
    }

    [Fact]
    public void Reading_counts_extents_per_game()
    {
        var iso = Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));
        var reader = new FakeVolumeReader();

        var ok = StickReader.Read(Stick, reader, Db, _ => 3, CancellationToken.None);
        Assert.Equal(3, ok.Extents[iso]);

        var failing = StickReader.Read(Stick, reader, Db, _ => throw new IOException("x"), CancellationToken.None);
        Assert.Equal(0, failing.Extents[iso]);
    }

    [Fact]
    public void Extents_use_the_largest_part_and_survive_two_ul_copies()
    {
        WriteUlCfg(UlRecord("Um", "SLUS_203.12", 2), UlRecord("Dois", "SLUS_203.12", 1));
        var counted = new List<string>();
        int Count(string p) { counted.Add(p); return p.EndsWith(".01", StringComparison.OrdinalIgnoreCase) ? 7 : 2; }

        var reading = StickReader.Read(Stick, new FakeVolumeReader(), Db, Count, CancellationToken.None);

        Assert.Equal(7, reading.Extents["ul:SLUS_203.12"]);
    }

    [Fact]
    public void Reading_sums_art_bytes_and_files_per_code()
    {
        Put(Path.Combine("ART", "SLUS_203.12_COV.jpg"), new byte[100]);
        Put(Path.Combine("ART", "SLUS_203.12_ICO.png"), new byte[50]);
        Put(Path.Combine("ART", "SLUS_999.99_COV.jpg"), new byte[7]);
        Put(Path.Combine("ART", "lixo.txt"), new byte[9]);
        Put(Path.Combine("ART", "a.db"), new byte[3]);
        Put(Path.Combine("ART", "ab"), new byte[3]);

        var reading = StickReader.Read(Stick, new FakeVolumeReader(), Db, _ => 1, CancellationToken.None);

        Assert.Equal(new ArtUsage(150, 2), reading.Art["SLUS_203.12"]);
        Assert.Equal(new ArtUsage(7, 1), reading.Art["SLUS_999.99"]);
        Assert.Equal(2, reading.Art.Count);
    }

    [Fact]
    public void Extents_are_not_counted_on_ntfs()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));
        int calls = 0;

        var reading = StickReader.Read(Stick, new FakeVolumeReader { FileSystem = TargetFileSystem.Ntfs }, Db,
            _ => { calls++; return 1; }, CancellationToken.None);

        Assert.Equal(0, calls);
        Assert.Empty(reading.Extents);
    }

    [Fact]
    public void Reading_gives_used_bytes_and_stick_facts()
    {
        var reading = StickReader.Read(Stick, new FakeVolumeReader { TotalBytes = 100, FreeBytes = 40 }, Db, _ => 1, CancellationToken.None);

        Assert.Equal(60, reading.UsedBytes);
        Assert.Equal("PS2", reading.Stick.Label);
    }

    [Fact]
    public void Reading_writes_nothing_except_part_cleanup()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));
        Put(Path.Combine("DVD", "SLUS_204.00.Meio.iso.part"));
        Put(Path.Combine("fotos", "a.jpg"));
        var before = Directory.EnumerateFileSystemEntries(Stick, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".iso.part")).Order().ToList();

        StickReader.Read(Stick, new FakeVolumeReader(), Db, _ => 1, CancellationToken.None);

        var after = Directory.EnumerateFileSystemEntries(Stick, "*", SearchOption.AllDirectories).Order().ToList();
        Assert.Equal(before, after);
    }

    [Fact]
    public void Not_ready_drive_reports_the_error_in_portuguese()
    {
        var e = Assert.Throws<IOException>(() =>
            StickReader.Read(Stick, new FakeVolumeReader { NotReady = true }, Db, _ => 1, CancellationToken.None));
        Assert.Contains("pendrive", e.Message);
    }

    [Fact]
    public void Count_is_one_per_kind_of_problem()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"));
        Put("lixo.txt");

        var exam = Exam(new FakeTitles());

        Assert.Equal(2, exam.Count); // art + strays
    }

    [Fact]
    public void KeyOf_and_FinalName_follow_the_rules()
    {
        var iso = new InstalledGame(new GameCode("SLUS_203.12"), "Final Fantasy X", GameStorage.IsoDvd, @"C:\x\DVD\a.ZSO", 1, []);
        var ul = new InstalledGame(new GameCode("SLUS_203.12"), "Jogo Ação", GameStorage.Ul, @"C:\x\ul.cfg", 1, []);

        Assert.Equal(@"C:\x\DVD\a.ZSO", StickExam.KeyOf(iso));
        Assert.Equal("ul:SLUS_203.12", StickExam.KeyOf(ul));
        Assert.Equal("SLUS_203.12.Final Fantasy X.ZSO", StickExam.FinalName(iso, "Final Fantasy X", IsoNaming.Old));
        Assert.Equal("Final Fantasy X.ZSO", StickExam.FinalName(iso, "Final Fantasy X", IsoNaming.New));
        Assert.Equal("Jogo Acao", StickExam.FinalName(ul, "Jogo Ação", IsoNaming.Old));
    }

    [Fact]
    public void Examine_name_with_the_code_is_fine()
    {
        PutRealIso(Path.Combine("DVD", "SLUS_209.99.Tekken 5.iso"), "SLUS_209.99");

        Assert.Empty(Exam(new FakeTitles()).Names);
    }

    [Fact]
    public void Examine_name_without_the_code_gets_it()
    {
        PutRealIso(Path.Combine("DVD", "Tekken 5.iso"), "SLUS_209.99");

        var fix = Assert.Single(Exam(new FakeTitles()).Names);

        Assert.Equal("SLUS_209.99.Tekken 5.iso", fix.ProposedName);
        Assert.Contains("não aparecer na lista do OPL", fix.Reason);
    }

    [Fact]
    public void Examine_KeepsStickTitle_NotDatabase()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.God of War II (BR)..iso"));

        var fix = Assert.Single(Exam(new FakeTitles(("SLUS_203.12", "God of War II"))).Names);

        Assert.Equal("SLUS_203.12.God of War II (BR).iso", fix.ProposedName);
    }

    [Fact]
    public void Examine_UlGame_KeepsItsOwnTitle_NotDatabase()
    {
        WriteUlCfg(UlRecord("Final Fantasy 10", "SLUS_203.12"));

        Assert.Empty(Exam(Db).Names);
    }

    [Fact]
    public void Examine_TitleOnlyCode_UsesDatabase()
    {
        Put(Path.Combine("DVD", "SLUS_203.12.iso"));

        var fix = Assert.Single(Exam(Db).Names);

        Assert.Equal("SLUS_203.12.Final Fantasy X.iso", fix.ProposedName);
    }

    [Fact]
    public void Kit_folder_comes_marked_to_stay()
    {
        Put(Path.Combine("PS2KIT", "ul", "20261217-102030", "conserto.json"), new byte[10]);

        Assert.True(Assert.Single(Exam().Strays).KeepByDefault);
    }
}
