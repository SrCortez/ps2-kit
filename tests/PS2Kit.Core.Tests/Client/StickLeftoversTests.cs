using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Client;

public sealed class StickLeftoversTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ps2kit-leftovers-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_base, "stick");
    private string Outside => Path.Combine(_base, "other");

    public StickLeftoversTests()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Outside);
    }

    public void Dispose() { try { Directory.Delete(_base, true); } catch (IOException) { } }

    private string Touch(string rel, string content = "x")
    {
        var p = Path.Combine(Root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content);
        return p;
    }

    private static InstalledGame Game(string code) =>
        new(new GameCode(code), "t", GameStorage.IsoDvd, "x.iso", 1, []);

    private static IReadOnlyList<InstalledGame> Games(params string[] codes) => codes.Select(Game).ToList();

    private IReadOnlyList<Leftover> Find(params string[] presentCodes) => StickLeftovers.Find(Root, Games(presentCodes));

    [Fact]
    public void Art_of_a_game_that_left_is_a_leftover()
    {
        var p = Touch(@"ART\SLUS_200.00_COV.png");
        var r = Find();
        var l = Assert.Single(r);
        Assert.Equal(LeftoverKind.Art, l.Kind);
        Assert.Equal(p, l.Path);
        Assert.True(l.CheckedByDefault);
        Assert.Equal(1, l.SizeBytes);
    }

    [Fact]
    public void Art_of_a_game_on_the_stick_stays()
    {
        Touch(@"ART\SLUS_200.00_COV.png");
        Assert.Empty(Find("SLUS_200.00"));
    }

    [Fact]
    public void Files_of_a_game_whose_parts_are_out_of_ul_cfg_stay()
    {
        // ul.cfg was lost: the game is in no list, but its parts are still on the stick.
        Touch("ul.0000ABCD.SLUS_200.00.00");
        Touch(@"ART\SLUS_200.00_COV.png");
        Touch(@"CFG\SLUS_200.00.cfg", "$VMC_0=Save");
        Touch(@"CHT\SLUS_200.00.cht");
        Touch(@"VMC\Save.bin");
        Assert.Empty(Find());
    }

    [Fact]
    public void App_art_is_not_a_leftover()
    {
        Touch(@"APPS\OPL\XX.Foo.ELF");
        Touch(@"ART\XX.Foo.ELF_COV.png");
        Assert.Empty(Find());
    }

    [Fact]
    public void Ps1_art_without_its_elf_is_a_leftover()
    {
        Touch(@"ART\XX.Bar.ELF_COV.png");
        var l = Assert.Single(Find());
        Assert.Equal(LeftoverKind.Art, l.Kind);
    }

    [Fact]
    public void Cfg_and_cht_of_absent_codes_are_leftovers()
    {
        Touch(@"CFG\SLUS_200.00.cfg");
        Touch(@"CHT\SLUS_200.00.cht");
        Touch(@"CFG\SLUS_300.00.cfg");
        var r = Find("SLUS_300.00");
        Assert.Equal([LeftoverKind.Cfg, LeftoverKind.Cht], r.Select(l => l.Kind));
        Assert.All(r, l => Assert.True(l.CheckedByDefault));
    }

    [Fact]
    public void Files_without_a_code_name_are_ignored()
    {
        Touch(@"CFG\conf_opl.cfg");
        Touch(@"ART\leia-me.txt");
        Touch(@"ART\fundo.png");
        Touch(@"CHT\x.txt");
        Assert.Empty(Find());
    }

    [Fact]
    public void Vmc_cited_by_a_kept_cfg_stays()
    {
        Touch(@"CFG\SLUS_200.00.cfg", "$VMC_0=meu\n");
        Touch(@"VMC\meu.bin");
        Touch(@"VMC\outro.bin");
        var l = Assert.Single(Find("SLUS_200.00"));
        Assert.Equal(LeftoverKind.Vmc, l.Kind);
        Assert.EndsWith("outro.bin", l.Path);
        Assert.False(l.CheckedByDefault);
    }

    [Fact]
    public void Vmc_cited_only_by_a_leftover_cfg_is_a_leftover()
    {
        Touch(@"CFG\SLUS_200.00.cfg", "$VMC_1=meu\n");
        Touch(@"VMC\meu.bin");
        var r = Find();
        Assert.Equal([LeftoverKind.Cfg, LeftoverKind.Vmc], r.Select(l => l.Kind));
    }

    [Fact]
    public void Ps1_card_without_vcd_is_a_leftover()
    {
        Touch(@"POPS\Foo\SLOT0.VMC", "abc");
        var l = Assert.Single(Find());
        Assert.Equal(LeftoverKind.Ps1Card, l.Kind);
        Assert.Equal(Path.Combine(Root, "POPS", "Foo"), l.Path);
        Assert.Equal(3, l.SizeBytes);
        Assert.False(l.CheckedByDefault);

        Touch(@"POPS\Foo.VCD");
        Assert.Empty(Find());
    }

    [Fact]
    public void Ps2_game_without_code_refuses_the_search_and_lists_nothing()
    {
        Touch(@"ART\SLUS_200.00_COV.png");
        Touch(@"CFG\SLUS_200.00.cfg");
        var zso = new InstalledGame(null, "Meu Jogo", GameStorage.IsoDvd, Path.Combine(Root, "DVD", "Meu Jogo.zso"), 1, []);
        var e = Assert.Throws<StickEditException>(() => StickLeftovers.Find(Root, [zso]));
        Assert.Contains("Meu Jogo", e.Message);
        Assert.Contains("Clique em Atualizar", e.Message);
    }

    [Fact]
    public void Refusal_names_at_most_three_games()
    {
        var games = Enumerable.Range(1, 5)
            .Select(i => new InstalledGame(null, "Jogo" + i, GameStorage.IsoDvd, "x.zso", 1, [])).ToList();
        var e = Assert.Throws<StickEditException>(() => StickLeftovers.Find(Root, games));
        Assert.Contains("Jogo3", e.Message);
        Assert.DoesNotContain("Jogo4", e.Message);
    }

    [Fact]
    public void Ps1_game_without_code_does_not_refuse()
    {
        var ps1 = new InstalledGame(null, "Foo", GameStorage.Ps1, Path.Combine(Root, "POPS", "Foo.VCD"), 1, []);
        Assert.Empty(StickLeftovers.Find(Root, [ps1]));
    }

    [Fact]
    public void Unreadable_ul_cfg_refuses_the_search()
    {
        var cfg = Touch("ul.cfg", "x");
        using var hold = new FileStream(cfg, FileMode.Open, FileAccess.Read, FileShare.None);
        var e = Assert.Throws<StickEditException>(() => Find());
        Assert.Equal("Não consegui ler o ul.cfg do pendrive, então não procurei sobras. Clique em Atualizar e tente de novo.", e.Message);
    }

    [Fact]
    public void Art_of_a_ps1_vcd_without_launcher_in_apps_is_not_a_leftover()
    {
        Touch(@"POPS\Foo.VCD");
        Touch(@"ART\XX.Foo.ELF_COV.png");
        var ps1 = new InstalledGame(null, "Foo", GameStorage.Ps1, Path.Combine(Root, "POPS", "Foo.VCD"), 1, []);
        Assert.Empty(StickLeftovers.Find(Root, [ps1]));
    }

    [Fact]
    public void Delete_removes_only_chosen_and_reports_failures()
    {
        var a = Touch(@"ART\SLUS_200.00_COV.png");
        var b = Touch(@"ART\SLUS_200.00_BG.png");
        var card = Touch(@"POPS\Foo\SLOT0.VMC");
        var locked = Touch(@"CFG\SLUS_200.00.cfg");
        using var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        var chosen = new List<Leftover>
        {
            new(LeftoverKind.Art, a, 1, true),
            new(LeftoverKind.Ps1Card, Path.GetDirectoryName(card)!, 1, false),
            new(LeftoverKind.Cfg, locked, 1, true),
        };
        var failures = StickLeftovers.Delete(Root, chosen);

        Assert.False(File.Exists(a));
        Assert.True(File.Exists(b));
        Assert.False(Directory.Exists(Path.GetDirectoryName(card)!));
        var f = Assert.Single(failures);
        Assert.Equal("SLUS_200.00.cfg: não consegui apagar. Feche programas que possam estar usando o pendrive e tente de novo.", f);
    }

    [Fact]
    public void Delete_with_stick_gone_returns_only_the_missing_line()
    {
        var gone = Path.Combine(_base, "nope");
        var f = StickLeftovers.Delete(gone, [new(LeftoverKind.Art, Path.Combine(gone, "ART", "a_b.png"), 1, true)]);
        Assert.Equal([StickGameEdits.StickMissingText], f);
    }

    private const string WrongPlace = "não fica na pasta certa do pendrive, então não mexi nele. Clique em Atualizar e tente de novo.";

    [Fact]
    public void Outside_item_failure_line_advises_to_refresh()
    {
        var outside = Path.Combine(Outside, "SLUS_200.00_COV.png");
        File.WriteAllText(outside, "x");
        var f = Assert.Single(StickLeftovers.Delete(Root, [new(LeftoverKind.Art, outside, 1, true)]));
        Assert.Equal("SLUS_200.00_COV.png: " + WrongPlace, f);
    }

    [Fact]
    public void Delete_rechecks_the_name_rules_of_each_kind()
    {
        var notArt = Touch(@"ART\readme.txt");
        var badArtKey = Touch(@"ART\foo_COV.png");
        var notCfg = Touch(@"CFG\notes.cfg");
        var notCht = Touch(@"CHT\SLUS_200.00.txt");
        var notVmc = Touch(@"VMC\a.txt");
        var popsFile = Touch(@"POPS\Foo.VCD");
        var chosen = new List<Leftover>
        {
            new(LeftoverKind.Art, notArt, 1, true),
            new(LeftoverKind.Art, badArtKey, 1, true),
            new(LeftoverKind.Cfg, notCfg, 1, true),
            new(LeftoverKind.Cht, notCht, 1, true),
            new(LeftoverKind.Vmc, notVmc, 1, false),
            new(LeftoverKind.Ps1Card, popsFile, 1, false),
        };
        var f = StickLeftovers.Delete(Root, chosen);
        Assert.Equal(6, f.Count);
        Assert.All(f, l => Assert.EndsWith(WrongPlace, l));
        Assert.True(File.Exists(notArt) && File.Exists(badArtKey) && File.Exists(notCfg)
            && File.Exists(notCht) && File.Exists(notVmc) && File.Exists(popsFile));
    }

    [Fact]
    public void Delete_still_accepts_an_elf_key_art_and_a_valid_cfg()
    {
        var art = Touch(@"ART\XX.Foo.ELF_COV.png");
        var cfg = Touch(@"CFG\SLUS_200.00.cfg");
        Assert.Empty(StickLeftovers.Delete(Root,
            [new(LeftoverKind.Art, art, 1, true), new(LeftoverKind.Cfg, cfg, 1, true)]));
        Assert.False(File.Exists(art));
        Assert.False(File.Exists(cfg));
    }

    [Fact]
    public void Find_skips_shared_pops_folders()
    {
        Touch(@"POPS\__common\x.bin");
        Touch(@"POPS\Foo\SLOT0.VMC");
        var l = Assert.Single(Find());
        Assert.Equal(Path.Combine(Root, "POPS", "Foo"), l.Path);
    }

    [Fact]
    public void Delete_refuses_a_shared_pops_folder()
    {
        var shared = Touch(@"POPS\__common\x.bin");
        var f = Assert.Single(StickLeftovers.Delete(Root,
            [new(LeftoverKind.Ps1Card, Path.GetDirectoryName(shared)!, 1, false)]));
        Assert.EndsWith(WrongPlace, f);
        Assert.True(File.Exists(shared));
    }

    [Fact]
    public void Delete_refuses_paths_outside_the_stick()
    {
        var outside = Path.Combine(Outside, "SLUS_200.00_COV.png");
        File.WriteAllText(outside, "x");
        var wrongFolder = Touch(@"DVD\SLUS_200.00_COV.png");
        var f = StickLeftovers.Delete(Root,
        [
            new(LeftoverKind.Art, outside, 1, true),
            new(LeftoverKind.Art, wrongFolder, 1, true),
        ]);
        Assert.Equal(2, f.Count);
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(wrongFolder));
    }
}
