using System.Text;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.TestIso;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Drive;

public sealed class DriveScannerTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-drive-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;

    public DriveScannerTests()
    {
        _root = Path.Combine(_tmp, "drive");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { /* best effort */ }
    }

    private string MakeIso(string code)
    {
        var cnf = Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\" + code + ";1\r\nVER = 1.00\r\n");
        return new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).Build(Path.Combine(_tmp, "src"));
    }

    private string Put(string folder, string fileName, string isoCode)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, fileName);
        File.Copy(MakeIso(isoCode), dest);
        return dest;
    }

    [Fact]
    public void Scanner_marks_config_and_cheats()
    {
        Put("DVD", "SLUS_215.03.Alpha.iso", "SLUS_215.03");
        Put("DVD", "SLUS_200.00.Beta.iso", "SLUS_200.00");
        Directory.CreateDirectory(Path.Combine(_root, "CFG"));
        Directory.CreateDirectory(Path.Combine(_root, "CHT"));
        File.WriteAllText(Path.Combine(_root, "CFG", "SLUS_215.03.cfg"), "$Compatibility=1\r\n");
        File.WriteAllText(Path.Combine(_root, "CHT", "SLUS_215.03.cht"), "x");

        var games = DriveScanner.Scan(_root);

        var a = games.Single(g => g.Code?.Value == "SLUS_215.03");
        var b = games.Single(g => g.Code?.Value == "SLUS_200.00");
        Assert.True(a.HasConfig);
        Assert.True(a.HasCheats);
        Assert.False(b.HasConfig);
        Assert.False(b.HasCheats);
    }

    [Fact]
    public void Scans_iso_ul_and_art()
    {
        Put("DVD", "SLUS_203.12.FFX.iso", "SLUS_203.12");
        UlCfgFile.Add(_root, new UlEntry("Big Game", new GameCode("SLES_500.01"), 2, DiscMedia.DVD));
        File.WriteAllBytes(Path.Combine(_root, new UlEntry("Big Game", new GameCode("SLES_500.01"), 2, DiscMedia.DVD).PartFileName(0)), new byte[100]);
        File.WriteAllBytes(Path.Combine(_root, new UlEntry("Big Game", new GameCode("SLES_500.01"), 2, DiscMedia.DVD).PartFileName(1)), new byte[50]);
        Directory.CreateDirectory(Path.Combine(_root, "ART"));
        File.WriteAllBytes(Path.Combine(_root, "ART", "SLUS_203.12_COV.png"), [1]);
        File.WriteAllBytes(Path.Combine(_root, "ART", "slus_203.12_scr.JPG"), [1]);

        var games = DriveScanner.Scan(_root);

        Assert.Equal(2, games.Count);
        var iso = games.Single(g => g.Storage == GameStorage.IsoDvd);
        Assert.Equal("SLUS_203.12", iso.Code!.Value.Value);
        Assert.Equal("FFX", iso.Title);
        Assert.Equal(new[] { "COV", "SCR" }, iso.ArtTypesPresent);
        var ul = games.Single(g => g.Storage == GameStorage.Ul);
        Assert.Equal("Big Game", ul.Title);
        Assert.Equal(150, ul.SizeBytes);
        Assert.Empty(ul.ArtTypesPresent);
    }

    [Fact]
    public void Detects_duplicate_codes()
    {
        Put("DVD", "SLES_542.03.Pro Evo.iso", "SLES_542.03");
        Put("DVD", "SLES_542.03.Pro Evo Patch.iso", "SLES_542.03");
        Put("CD", "SLUS_203.12.FFX.iso", "SLUS_203.12");

        var dup = DriveScanner.DuplicateCodes(DriveScanner.Scan(_root));

        Assert.Equal(new[] { new GameCode("SLES_542.03") }, dup);
    }

    [Fact]
    public void Reads_code_from_iso_when_name_has_none_and_tolerates_unreadable()
    {
        Put("DVD", "Meu Jogo.iso", "SLUS_203.12");
        File.WriteAllText(Path.Combine(_root, "DVD", "Quebrado.iso"), "not an iso");
        File.WriteAllText(Path.Combine(_root, "DVD", "SLES_500.01.Comprimido.zso"), "x");
        File.WriteAllText(Path.Combine(_root, "DVD", "Sem Codigo.zso"), "x");

        var games = DriveScanner.Scan(_root);

        Assert.Equal(4, games.Count);
        Assert.Equal("SLUS_203.12", games.Single(g => g.Title == "Meu Jogo").Code!.Value.Value);
        Assert.Null(games.Single(g => g.Title == "Quebrado").Code);
        Assert.Equal("SLES_500.01", games.Single(g => g.Title == "Comprimido").Code!.Value.Value);
        Assert.Null(games.Single(g => g.Title == "Sem Codigo").Code);
    }

    [Fact]
    public void Missing_root_or_folders_give_empty()
    {
        Assert.Empty(DriveScanner.Scan(Path.Combine(_tmp, "nao-existe")));
        Assert.Empty(DriveScanner.Scan(_root));
    }

    [Fact]
    public void Scan_cleans_leftover_part_files_and_reports_count()
    {
        Directory.CreateDirectory(Path.Combine(_root, "DVD"));
        var part = Path.Combine(_root, "DVD", "SLUS_203.12.FFX.iso.part");
        File.WriteAllText(part, "x");

        var r = DriveScanner.ScanWithCleanup(_root);

        Assert.Equal(1, r.PartialsRemoved);
        Assert.Empty(r.Games);
        Assert.False(File.Exists(part));
    }

    [Fact]
    public void Scan_reports_ul_parts_without_a_ul_cfg_record()
    {
        // Parts left by a copy that was killed between renaming the parts and writing ul.cfg.
        var registered = new UlEntry("Big Game", new GameCode("SLES_500.01"), 1, DiscMedia.DVD);
        UlCfgFile.Add(_root, registered);
        File.WriteAllBytes(Path.Combine(_root, registered.PartFileName(0)), new byte[10]);
        var orphan = new UlEntry("Final Fantasy X", new GameCode("SLUS_203.12"), 2, DiscMedia.DVD);
        File.WriteAllBytes(Path.Combine(_root, orphan.PartFileName(0)), new byte[10]);
        File.WriteAllBytes(Path.Combine(_root, orphan.PartFileName(1)), new byte[10]);
        File.WriteAllText(Path.Combine(_root, "ul.notes.txt"), "not a part");

        var r = DriveScanner.ScanWithCleanup(_root);

        Assert.Equal(
            new[] { orphan.PartFileName(0), orphan.PartFileName(1) },
            r.OrphanUlParts.Select(p => Path.GetFileName(p)!).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Single(r.Games);
        Assert.True(File.Exists(Path.Combine(_root, orphan.PartFileName(0))));   // the scan itself never deletes them
    }

    private UlEntry PutUnlistedGame(string code = "SLUS_203.12")
    {
        var game = new UlEntry("Final Fantasy X", new GameCode(code), 2, DiscMedia.DVD);
        for (int i = 0; i < game.Parts; i++) File.WriteAllBytes(Path.Combine(_root, game.PartFileName(i)), new byte[10]);
        return game;
    }

    [Theory]
    [InlineData(null)]   // ul.cfg is gone
    [InlineData(0)]      // emptied
    [InlineData(30)]     // cut before the first record ends
    [InlineData(64)]     // one record, all zeros
    public void Without_a_usable_ul_cfg_the_parts_are_never_deleted(int? cfgBytes)
    {
        var game = PutUnlistedGame();
        if (cfgBytes is { } n) File.WriteAllBytes(Path.Combine(_root, "ul.cfg"), new byte[n]);

        Assert.True(DriveScanner.ScanWithCleanup(_root).UlListLost);
        Assert.Equal(0, UlCfgFile.DeleteOrphanParts(_root));

        Assert.True(File.Exists(Path.Combine(_root, game.PartFileName(0))));
        Assert.True(File.Exists(Path.Combine(_root, game.PartFileName(1))));
    }

    [Fact]
    public void The_list_is_not_lost_when_another_game_is_listed_or_there_are_no_parts()
    {
        Assert.False(DriveScanner.ScanWithCleanup(_root).UlListLost);
        PutUnlistedGame();
        UlCfgFile.Add(_root, new UlEntry("Big Game", new GameCode("SLES_500.01"), 1, DiscMedia.DVD));
        Assert.False(DriveScanner.ScanWithCleanup(_root).UlListLost);
    }

    [Fact]
    public void Deleting_orphan_parts_keeps_registered_games_and_other_files()
    {
        var registered = new UlEntry("Big Game", new GameCode("SLES_500.01"), 1, DiscMedia.DVD);
        UlCfgFile.Add(_root, registered);
        var kept = Path.Combine(_root, registered.PartFileName(0));
        File.WriteAllBytes(kept, new byte[10]);
        // Only the second part: a leftover that cannot be a whole game (a whole one would stay, see UlOrphanDeleteTests).
        var orphan = Path.Combine(_root, new UlEntry("X", new GameCode("SLUS_203.12"), 2, DiscMedia.DVD).PartFileName(1));
        File.WriteAllBytes(orphan, new byte[10]);
        var other = Path.Combine(_root, "leia-me.txt");
        File.WriteAllText(other, "x");

        Assert.Equal(1, UlCfgFile.DeleteOrphanParts(_root));

        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(kept));
        Assert.True(File.Exists(other));
        Assert.Empty(DriveScanner.ScanWithCleanup(_root).OrphanUlParts);
    }

    [Fact]
    public void Code_only_name_uses_code_without_reading_iso()
    {
        File.Copy(MakeIso("SLUS_999.99"), Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "DVD")).FullName, "SLUS_203.12.iso"));

        var g = Assert.Single(DriveScanner.Scan(_root));

        Assert.Equal("SLUS_203.12", g.Code!.Value.Value);
        Assert.Equal("SLUS_203.12", g.Title);
    }

    [Fact]
    public void Art_parses_scr2_and_does_not_leak_between_codes()
    {
        Put("DVD", "SLUS_203.12.FFX.iso", "SLUS_203.12");
        Directory.CreateDirectory(Path.Combine(_root, "ART"));
        foreach (var n in new[] { "SLUS_203.12_SCR2.png", "SLUS_203.12_COV.jpg", "SLUS_203.13_BG.png", "SLUS_203.123_LGO.png", "SLUS_203.12X_ICO.png", "SLUS_203.12_COV.bmp" })
            File.WriteAllBytes(Path.Combine(_root, "ART", n), [1]);

        var g = Assert.Single(DriveScanner.Scan(_root));

        Assert.Equal(new[] { "COV", "SCR2" }, g.ArtTypesPresent);
    }

    [Fact]
    public void Ul_with_missing_part_counts_only_existing()
    {
        var e = new UlEntry("Big Game", new GameCode("SLES_500.01"), 3, DiscMedia.DVD);
        UlCfgFile.Add(_root, e);
        File.WriteAllBytes(Path.Combine(_root, e.PartFileName(0)), new byte[100]);
        File.WriteAllBytes(Path.Combine(_root, e.PartFileName(2)), new byte[7]);

        Assert.Equal(107, Assert.Single(DriveScanner.Scan(_root)).SizeBytes);
    }

    [Fact]
    public void Locked_ul_cfg_still_lists_iso_games()
    {
        Put("DVD", "SLUS_203.12.FFX.iso", "SLUS_203.12");
        File.WriteAllBytes(Path.Combine(_root, "ul.cfg"), new byte[64]);
        using var locked = new FileStream(Path.Combine(_root, "ul.cfg"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var g = Assert.Single(DriveScanner.Scan(_root));

        Assert.Equal(GameStorage.IsoDvd, g.Storage);
    }

    [Fact]
    public void EnsureFolders_never_deletes()
    {
        Directory.CreateDirectory(Path.Combine(_root, "DVD"));
        var keep = Path.Combine(_root, "DVD", "keep.iso");
        File.WriteAllText(keep, "x");
        var other = Path.Combine(_root, "OUTRA");
        Directory.CreateDirectory(other);

        OplLayout.EnsureFolders(_root);
        OplLayout.EnsureFolders(_root);

        foreach (var f in OplLayout.Folders) Assert.True(Directory.Exists(Path.Combine(_root, f)), f);
        Assert.True(File.Exists(keep));
        Assert.True(Directory.Exists(other));
    }
}
