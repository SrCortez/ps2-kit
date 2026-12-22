using PS2Kit.Core.Client;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1FixPackTests : IDisposable
{
    private readonly Ps1FixWorld _w = new();
    public void Dispose() => _w.Dispose();

    private Ps1FixPack Read(string? folder = null, int depth = 6, int items = 10_000) =>
        new Ps1FixPackReader(depth, items).Read(folder ?? _w.Pack);

    [Fact]
    public void Finds_the_folders_with_fixes_and_their_files()
    {
        _w.PackFile(@"Jogo Alfa\USA\PATCH_1.BIN");
        _w.PackFile(@"Jogo Alfa\USA\TROJAN_1.BIN", Ps1FixWorld.FixBytes("TROJAN_1", 5000));
        _w.PackText(@"Jogo Alfa\LEIA.txt", "nada");
        _w.PackFile(@"Jogo Beta\TROJAN_2.BIN");

        var pack = Read();

        Assert.Equal([@"Jogo Alfa\USA", "Jogo Beta"], pack.Folders.Select(f => f.Name));
        var a = pack.Folders[0];
        Assert.Null(a.Refused);
        Assert.Equal(["PATCH_1.BIN", "TROJAN_1.BIN"], a.Files.Select(f => f.Name));
        Assert.Equal(5000, a.Files[1].Length);
        Assert.Equal(Ps1FixKind.Trojan, a.Files[1].Kind);
        Assert.Equal(1, a.Files[1].Number);
        Assert.Equal(Ps1Region.Usa, a.Region);
        Assert.Equal("jogo alfa", a.TitleKey);
    }

    [Fact]
    public void Any_case_counts_and_the_name_on_the_stick_is_in_capitals()
    {
        _w.PackFile(@"Jogo\patch_3.bin");
        var f = Assert.Single(Assert.Single(Read().Folders).Files);
        Assert.Equal("PATCH_3.BIN", f.Name);
        Assert.EndsWith("patch_3.bin", f.Path);
    }

    [Theory]
    [InlineData("PATCH_1.BIN", 10)]                 // too small
    [InlineData("TROJAN_1.BIN", 4 * 1024 * 1024 + 1)] // too big
    public void A_file_of_the_wrong_size_refuses_the_folder(string name, int size)
    {
        _w.PackFile(@"Jogo\" + name, Ps1FixWorld.FixBytes(name, Math.Max(size, 8)).Take(size).ToArray());
        _w.PackFile(@"Jogo\PATCH_2.BIN");
        var folder = Assert.Single(Read().Folders);
        Assert.Contains(name, folder.Refused);
        Assert.Empty(folder.Files);
    }

    [Theory]
    [InlineData("PATCH_1.BIN", "PATCH_2")]   // another number
    [InlineData("TROJAN_1.BIN", "PATCH_1")]  // another kind
    [InlineData("PATCH_1.BIN", "patch_1")]   // the text inside is in capitals
    public void A_file_that_does_not_start_with_its_own_name_refuses_the_folder(string name, string head)
    {
        var bytes = Ps1FixWorld.FixBytes("XXXXXXXX.BIN");
        System.Text.Encoding.ASCII.GetBytes(head).CopyTo(bytes, 0);
        _w.PackFile(@"Jogo\" + name, bytes);
        var folder = Assert.Single(Read().Folders);
        Assert.Contains(name, folder.Refused);
    }

    [Fact]
    public void Only_image_patches_show_off_with_the_reason_and_beside_fixes_they_are_left_out()
    {
        _w.PackText(@"Só imagem\jogo.xdelta", "x");
        _w.PackFile(@"Com BIN\PATCH_1.BIN");
        _w.PackText(@"Com BIN\jogo.ppf", "x");

        var pack = Read();

        var only = pack.Folders.Single(f => f.Name == "Só imagem");
        Assert.Equal(PS2Kit.Core.Texts.Ps1FixPack_OnlyImageText, only.Refused);
        var with = pack.Folders.Single(f => f.Name == "Com BIN");
        Assert.Null(with.Refused);
        Assert.Equal(["jogo.ppf"], with.Left);
    }

    [Fact]
    public void Other_files_do_not_count()
    {
        _w.PackText(@"Jogo\PATCH_10.BIN", "PATCH_10");
        _w.PackText(@"Jogo\PATCH_1.BIN.bak", "PATCH_1");
        _w.PackText(@"Jogo\readme.txt", "PATCH_1");
        Assert.Empty(Read().Folders);
    }

    [Fact]
    public void The_cheats_file_comes_from_the_folder_or_the_nearest_one_above_in_the_same_game()
    {
        _w.PackText(@"Crash Bash\CHEATS.TXT", "$SAFEMODE");
        _w.PackFile(@"Crash Bash\Crash Bash (USA)\PATCH_1.BIN");
        _w.PackFile(@"Crash Bash\Crash Bash (Europe)\PATCH_1.BIN");
        _w.PackText(@"Crash Bash\Crash Bash (Europe)\CHEATS.TXT", "$HDTVFIX");
        _w.PackFile(@"Crash Bash\16-9\PATCH_2.BIN");

        var pack = Read();

        var usa = pack.Folders.Single(f => f.Name.EndsWith("(USA)"));
        Assert.Equal("$SAFEMODE", Assert.Single(Assert.Single(usa.CheatsLevels)).Text);
        var eu = pack.Folders.Single(f => f.Name.EndsWith("(Europe)"));
        Assert.Equal(["$HDTVFIX", "$SAFEMODE"], eu.CheatsLevels.Select(l => Assert.Single(l).Text));
        Assert.Single(pack.Folders.Single(f => f.Name.EndsWith("16-9")).CheatsLevels);
    }

    [Fact]
    public void A_cheats_file_above_two_different_games_is_not_used()
    {
        _w.PackText("CHEATS.TXT", "$SAFEMODE");
        _w.PackFile(@"Tekken 3\PATCH_1.BIN");
        _w.PackFile(@"Dino Crisis\PATCH_1.BIN");
        Assert.All(Read().Folders, f => Assert.Empty(f.CheatsLevels));
    }

    [Fact]
    public void The_chosen_folder_may_be_the_folder_of_one_game()
    {
        _w.PackText(@"Crash Bash\CHEATS.TXT", "$SAFEMODE");
        _w.PackFile(@"Crash Bash\USA\PATCH_1.BIN");
        _w.PackFile(@"Crash Bash\Europe\PATCH_1.BIN");

        var pack = Read(Path.Combine(_w.Pack, "Crash Bash"));

        Assert.Equal(["Europe", "USA"], pack.Folders.Select(f => f.Name));
        Assert.All(pack.Folders, f => Assert.Single(f.CheatsLevels));
        Assert.All(pack.Folders, f => Assert.Equal("crash bash", f.TitleKey));
    }

    [Fact]
    public void A_folder_of_fixes_chosen_itself_is_named_by_its_name()
    {
        _w.PackFile(@"Jogo (USA)\PATCH_1.BIN");
        var folder = Assert.Single(Read(Path.Combine(_w.Pack, "Jogo (USA)")).Folders);
        Assert.Equal("Jogo (USA)", folder.Name);
    }

    [Fact]
    public void A_folder_with_only_a_cheats_file_counts_when_nothing_below_has_fixes()
    {
        _w.PackText(@"Jogo\CHEATS.TXT", "$SAFEMODE\r\n$COMPATIBILITY_0x01\r\n");
        var folder = Assert.Single(Read().Folders);
        Assert.Empty(folder.Files);
        Assert.Single(folder.CheatsLevels);
    }

    [Fact]
    public void A_region_cheats_file_is_kept_with_its_region()
    {
        _w.PackFile(@"Jogo\PATCH_1.BIN");
        _w.PackText(@"Jogo\USA Ver CHEATS.TXT", "$SAFEMODE");
        _w.PackText(@"Jogo\outro CHEATS.TXT", "$SAFEMODE");   // no region: never used
        var level = Assert.Single(Assert.Single(Read().Folders).CheatsLevels);
        Assert.Equal(Ps1Region.Usa, Assert.Single(level).Region);
    }

    [Fact]
    public void Codes_in_the_names_of_the_folder_and_of_its_files()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\SLES_000.11.txt", "x");
        var folder = Assert.Single(Read().Folders);
        Assert.Equal(["SLUS_012.34", "SLES_000.11"], folder.Codes.Select(c => c.Value));
    }

    [Fact]
    public void Too_many_items_or_levels_ask_for_a_more_specific_folder()
    {
        for (var i = 0; i < 5; i++) _w.PackFile($@"Jogo {i}\PATCH_1.BIN");
        var many = Assert.Throws<StickEditException>(() => Read(items: 6));
        Assert.Contains("6", many.Message);

        _w.PackFile(@"a\b\c\d\PATCH_1.BIN");
        var deep = Assert.Throws<StickEditException>(() => Read(depth: 3));
        Assert.Contains("3", deep.Message);
        Assert.Equal(5 + 1, Read(depth: 4).Folders.Count);
    }

    [Fact]
    public void A_missing_folder_says_to_choose_again()
    {
        var e = Assert.Throws<StickEditException>(() => Read(Path.Combine(_w.Pack, "não existe")));
        Assert.Equal(PS2Kit.Core.Texts.Ps1FixPack_MissingText, e.Message);
    }

    [Fact]
    public void Links_inside_the_pack_are_skipped()
    {
        var outside = Path.Combine(_w.Temp, "fora");
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "PATCH_1.BIN"), Ps1FixWorld.FixBytes("PATCH_1"));
        _w.PackFile(@"Jogo\PATCH_1.BIN");
        Assert.True(Ps1FixWorld.Junction(Path.Combine(_w.Pack, "atalho"), outside), "não consegui criar a junção de teste");

        Assert.Equal(["Jogo"], Read().Folders.Select(f => f.Name));
    }

    [Fact]
    public void Reading_never_changes_the_pack_even_with_read_only_files()
    {
        _w.PackFile(@"Jogo\PATCH_1.BIN");
        _w.PackText(@"Jogo\CHEATS.TXT", "$SAFEMODE");
        File.SetAttributes(Path.Combine(_w.Pack, "Jogo", "PATCH_1.BIN"), FileAttributes.ReadOnly);
        var before = Ps1FixWorld.Tree(_w.Pack);

        Assert.Single(Assert.Single(Read().Folders).Files);

        Ps1FixWorld.SameTree(before, Ps1FixWorld.Tree(_w.Pack));
    }

    [Fact]
    public void Two_files_with_the_same_name_in_different_case_refuse_the_folder()
    {
        var dir = Path.Combine(_w.Pack, "Jogo");
        Directory.CreateDirectory(dir);
        if (!Ps1FixWorld.CaseSensitive(dir)) return;   // this machine cannot make such a folder (see the report)
        _w.PackFile(@"Jogo\PATCH_1.BIN");
        _w.PackFile(@"Jogo\patch_1.bin");
        var folder = Assert.Single(Read().Folders);
        Assert.Contains("PATCH_1.BIN", folder.Refused);
    }

    [Fact]
    public void A_big_or_odd_cheats_file_is_kept_with_its_problem()
    {
        _w.PackFile(@"A\PATCH_1.BIN");
        _w.PackFile(@"A\CHEATS.TXT", new byte[Ps1CheatsFile.MaxBytes + 1]);
        _w.PackFile(@"B\PATCH_1.BIN");
        _w.PackFile(@"B\CHEATS.TXT", [0x24, 0, 0x41]);
        var pack = Read();
        Assert.All(pack.Folders, f => Assert.NotNull(Assert.Single(Assert.Single(f.CheatsLevels)).Problem));
        Assert.All(pack.Folders, f => Assert.Null(f.Refused));
    }
}
