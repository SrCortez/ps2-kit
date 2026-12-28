using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Ul;
using static PS2Kit.Core.Client.StickGameEdits;

namespace PS2Kit.Core.Tests.Client;

public sealed class StickGameEditsTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ps2kit-edits-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_base, "stick");
    private string Outside => Path.Combine(_base, "other");

    public StickGameEditsTests()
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

    private static InstalledGame Iso(string path, string code = "SLUS_215.03") =>
        new(new GameCode(code), "t", GameStorage.IsoDvd, path, 1, []);

    private (InstalledGame Game, UlEntry Entry) AddUl(string name, string code, byte parts = 2)
    {
        var entry = new UlEntry(name, new GameCode(code), parts, DiscMedia.DVD);
        UlCfgFile.Add(Root, entry);
        for (int i = 0; i < parts; i++) Touch(entry.PartFileName(i));
        return (new InstalledGame(entry.Code, name, GameStorage.Ul, Path.Combine(Root, UlCfgFile.FileName), 1, []), entry);
    }

    [Fact]
    public void Rename_iso_keeps_the_folder_and_extension()
    {
        var p = Touch(@"DVD\SLUS_215.03.God Hand.iso");
        Rename(Root, Iso(p), "God Hand.iso");
        Assert.True(File.Exists(Path.Combine(Root, "DVD", "God Hand.iso")));
        Assert.False(File.Exists(p));
    }

    [Fact]
    public void Rename_refuses_a_name_taken_in_another_case()
    {
        var taken = Touch(@"DVD\god hand.iso", "a");
        var mine = Touch(@"DVD\SLUS_215.03.Other.iso", "b");
        var ex = Assert.Throws<StickEditException>(() => Rename(Root, Iso(mine), "GOD HAND.iso"));
        Assert.Equal("Já existe um jogo com este nome no pendrive. Escolha outro nome.", ex.Message);
        Assert.Equal("a", File.ReadAllText(taken));
        Assert.Equal("b", File.ReadAllText(mine));
    }

    [Fact]
    public void Rename_changes_only_the_letter_case()
    {
        var p = Touch(@"DVD\god hand.iso");
        Rename(Root, Iso(p), "God Hand.iso");
        Assert.Contains(Directory.GetFiles(Path.Combine(Root, "DVD")), f => Path.GetFileName(f) == "God Hand.iso");
    }

    [Fact]
    public void Rename_ul_updates_ul_cfg_and_parts()
    {
        var (game, _) = AddUl("Velho", "SLUS_215.03");
        Rename(Root, game, "Novo Nome");
        var now = Assert.Single(UlCfgFile.Read(Root));
        Assert.Equal("Novo Nome", now.Name);
        for (int i = 0; i < now.Parts; i++) Assert.True(File.Exists(Path.Combine(Root, now.PartFileName(i))));
    }

    [Fact]
    public void Rename_ul_refuses_a_name_of_another_ul_game()
    {
        AddUl("Outro Jogo", "SLUS_200.01");
        var (game, _) = AddUl("Meu", "SLUS_215.03");
        var ex = Assert.Throws<StickEditException>(() => Rename(Root, game, "OUTRO jogo"));
        Assert.Equal(NameTakenText, ex.Message);
        Assert.Contains(UlCfgFile.Read(Root), e => e.Name == "Meu");
    }

    [Fact]
    public void Rename_ul_without_a_record_is_a_refusal()
    {
        var (game, _) = AddUl("Meu", "SLUS_215.03");
        var gone = game with { Code = new GameCode("SLUS_999.99") };
        var ex = Assert.Throws<StickEditException>(() => Rename(Root, gone, "Novo"));
        Assert.Equal(MissingGameText, ex.Message);
    }

    [Fact]
    public void Rename_ul_with_a_long_name_is_a_refusal()
    {
        var (game, _) = AddUl("Meu", "SLUS_215.03");
        var ex = Assert.Throws<StickEditException>(() => Rename(Root, game, new string('a', 40)));
        Assert.Equal(BadUlNameText, ex.Message);
    }

    [Fact]
    public void Rename_outside_the_root_is_refused()
    {
        var p = Path.Combine(Outside, "SLUS_215.03.Foreign.iso");
        File.WriteAllText(p, "x");
        Assert.Throws<StickEditException>(() => Rename(Root, Iso(p), "Novo.iso"));
        Assert.True(File.Exists(p));
        Assert.False(File.Exists(Path.Combine(Outside, "Novo.iso")));
    }

    [Fact]
    public void Rename_refuses_a_name_with_a_folder_in_it()
    {
        var p = Touch(@"DVD\a.iso");
        Assert.Throws<StickEditException>(() => Rename(Root, Iso(p), @"..\escape.iso"));
        Assert.True(File.Exists(p));
    }

    [Fact]
    public void Delete_iso_takes_the_file_and_its_art()
    {
        var p = Touch(@"DVD\SLUS_215.03.God Hand.iso");
        var art = Touch(@"ART\SLUS_215.03_COV.png");
        var other = Touch(@"ART\SLUS_999.99_COV.png");
        var g = Iso(p);
        var plan = PlanDelete(Root, g, [g]);
        Assert.Empty(Delete(Root, plan));
        Assert.False(File.Exists(p));
        Assert.False(File.Exists(art));
        Assert.True(File.Exists(other));
    }

    [Theory]
    [InlineData(@"CFG\SLUS_215.03.cfg")]
    [InlineData(@"CHT\SLUS_215.03.cht")]
    [InlineData(@"VMC\SLUS_215.03_0.bin")]
    public void Delete_says_when_settings_cheats_or_card_stay_and_never_removes_them(string extra)
    {
        var p = Touch(@"DVD\SLUS_215.03.God Hand.iso");
        var kept = Touch(extra);
        var g = Iso(p);
        var plan = PlanDelete(Root, g, [g]);
        Assert.True(plan.ExtrasKept);
        Assert.Empty(Delete(Root, plan));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void Delete_says_nothing_stays_when_there_is_nothing_or_another_copy_uses_it()
    {
        var p1 = Touch(@"DVD\SLUS_215.03.God Hand.iso");
        var g = Iso(p1);
        Assert.False(PlanDelete(Root, g, [g]).ExtrasKept);

        Touch(@"CFG\SLUS_215.03.cfg");
        Touch(@"CFG\SLUS_999.99.cfg");
        var other = Iso(Touch(@"DVD\SLUS_215.03.God Hand 2.iso"));
        Assert.False(PlanDelete(Root, g, [g, other]).ExtrasKept);
    }

    [Fact]
    public void Delete_keeps_art_while_another_copy_has_the_code()
    {
        var p1 = Touch(@"DVD\SLUS_215.03.God Hand.iso");
        var p2 = Touch(@"DVD\SLUS_215.03.God Hand 2.iso");
        var art = Touch(@"ART\SLUS_215.03_COV.png");
        var a = Iso(p1);
        var b = Iso(p2);
        var plan = PlanDelete(Root, a, [a, b]);
        Assert.Empty(plan.ArtFiles);
        Assert.Empty(Delete(Root, plan));
        Assert.False(File.Exists(p1));
        Assert.True(File.Exists(p2));
        Assert.True(File.Exists(art));
    }

    [Fact]
    public void Delete_takes_art_with_the_last_copy()
    {
        var p2 = Touch(@"DVD\SLUS_215.03.God Hand 2.iso");
        var art = Touch(@"ART\SLUS_215.03_COV.jpg");
        var b = Iso(p2);
        var plan = PlanDelete(Root, b, [b]);
        Assert.Equal([art], plan.ArtFiles);
        Assert.Empty(Delete(Root, plan));
        Assert.False(File.Exists(art));
    }

    [Fact]
    public void Delete_ul_removes_record_then_parts()
    {
        var (_, other) = AddUl("Outro", "SLUS_200.01");
        var (game, entry) = AddUl("Meu", "SLUS_215.03", 3);
        Touch(@"ART\SLUS_215.03_ICO.png");
        var otherBytes = other.ToBytes();
        var plan = PlanDelete(Root, game, [game]);
        Assert.Equal(3, plan.Files.Count);
        Assert.Empty(Delete(Root, plan));
        Assert.DoesNotContain(UlCfgFile.Read(Root), e => e.Code.Value == "SLUS_215.03");
        for (int i = 0; i < 3; i++) Assert.False(File.Exists(Path.Combine(Root, entry.PartFileName(i))));
        Assert.False(File.Exists(Path.Combine(Root, "ART", "SLUS_215.03_ICO.png")));
        Assert.Equal(otherBytes, File.ReadAllBytes(Path.Combine(Root, UlCfgFile.FileName)));
        for (int i = 0; i < other.Parts; i++) Assert.True(File.Exists(Path.Combine(Root, other.PartFileName(i))));
    }

    [Fact]
    public void Delete_ps1_keeps_the_memory_card_folder()
    {
        Touch(@"POPS\D1_X.VCD");
        Touch(@"POPS\D2_X.VCD");
        Touch(@"POPS\D1_X\SLOT0.VMC");
        Touch(@"POPS\POPSTARTER.ELF");
        Touch(@"APPS\X\XX.D1_X.ELF");
        Touch(@"ART\XX.D1_X.ELF_COV.png");
        var game = Ps1OnStick.Scan(Root).Single();
        var plan = PlanDelete(Root, game, [game]);
        Assert.EndsWith("D1_X", plan.KeptFolder);
        Assert.Empty(Delete(Root, plan));
        var left = Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Root, f)).Order().ToList();
        Assert.Equal([@"POPS\D1_X\SLOT0.VMC", @"POPS\POPSTARTER.ELF"], left);
    }

    [Fact]
    public void Delete_ps1_keeps_a_shared_apps_folder()
    {
        Touch(@"POPS\D1_X.VCD");
        Touch(@"APPS\Pack\XX.D1_X.ELF");
        var other = Touch(@"APPS\Pack\OTHER.ELF");
        var game = Ps1OnStick.Scan(Root).Single();
        var plan = PlanDelete(Root, game, [game]);
        Assert.Empty(plan.Folders);
        Assert.Empty(Delete(Root, plan));
        var left = Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).ToList();
        Assert.Equal([other], left);
    }

    [Fact]
    public void Delete_ul_with_ul_cfg_locked_reports_it()
    {
        var (game, entry) = AddUl("Meu", "SLUS_215.03");
        var plan = PlanDelete(Root, game, [game]);
        IReadOnlyList<string> failures;
        using (new FileStream(Path.Combine(Root, UlCfgFile.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
            failures = Delete(Root, plan);
        var line = Assert.Single(failures);
        Assert.StartsWith("ul.cfg:", line);
        for (int i = 0; i < entry.Parts; i++) Assert.True(File.Exists(Path.Combine(Root, entry.PartFileName(i))));
    }

    [Fact]
    public void Delete_reports_each_file_it_could_not_remove()
    {
        var a = Touch(@"DVD\SLUS_215.03.God Hand.iso");
        var art1 = Touch(@"ART\SLUS_215.03_COV.png");
        var art2 = Touch(@"ART\SLUS_215.03_ICO.png");
        var g = Iso(a);
        var plan = PlanDelete(Root, g, [g]);
        IReadOnlyList<string> failures;
        using (new FileStream(art1, FileMode.Open, FileAccess.Read, FileShare.None))
            failures = Delete(Root, plan);
        var line = Assert.Single(failures);
        Assert.Equal("SLUS_215.03_COV.png: está em uso ou não pôde ser apagado. Feche o que estiver usando o pendrive e tente de novo.", line);
        Assert.False(File.Exists(a));
        Assert.False(File.Exists(art2));
        Assert.True(File.Exists(art1));
    }

    [Fact]
    public void Delete_never_removes_a_path_outside_the_root()
    {
        var foreign = Path.Combine(Outside, "keep.iso");
        File.WriteAllText(foreign, "x");
        var g = Iso(foreign);
        var plan = new DeletePlan(g, [foreign], [], [], null);
        var line = Assert.Single(Delete(Root, plan));
        Assert.StartsWith("keep.iso: ", line);
        Assert.True(File.Exists(foreign));
    }
    [Fact]
    public void Delete_of_a_read_only_file_says_windows_did_not_let()
    {
        var a = Touch(@"DVD\SLUS_215.03.God Hand.iso");
        var g = Iso(a);
        var plan = PlanDelete(Root, g, [g]);
        File.SetAttributes(a, FileAttributes.ReadOnly);
        try
        {
            var line = Assert.Single(Delete(Root, plan));
            Assert.Equal("SLUS_215.03.God Hand.iso: o Windows não deixou apagar. Feche o que estiver usando o pendrive e tente de novo.", line);
            Assert.True(File.Exists(a));
        }
        finally
        {
            File.SetAttributes(a, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Delete_when_the_stick_was_pulled_says_so_and_touches_nothing()
    {
        var a = Touch(@"DVD\SLUS_215.03.God Hand.iso");
        Touch(@"ART\SLUS_215.03_COV.png");
        var g = Iso(a);
        var plan = PlanDelete(Root, g, [g]);
        var moved = Path.Combine(_base, "pulled");
        Directory.Move(Root, moved);   // the stick is gone between the question and the delete

        var line = Assert.Single(Delete(Root, plan));

        Assert.Equal("O pendrive não foi encontrado. Ponha o pendrive de volta, clique em Atualizar e tente de novo.", line);
        Assert.Equal(StickMissingText, line);
        Assert.True(File.Exists(Path.Combine(moved, "DVD", "SLUS_215.03.God Hand.iso")));
        Assert.True(File.Exists(Path.Combine(moved, "ART", "SLUS_215.03_COV.png")));
    }

    [Fact]
    public void Delete_ul_when_the_stick_was_pulled_says_so()
    {
        var (game, _) = AddUl("Meu", "SLUS_215.03");
        var plan = PlanDelete(Root, game, [game]);
        var moved = Path.Combine(_base, "pulled");
        Directory.Move(Root, moved);

        Assert.Equal([StickMissingText], Delete(Root, plan));
        Assert.Contains(UlCfgFile.Read(moved), e => e.Code.Value == "SLUS_215.03");
    }
}
