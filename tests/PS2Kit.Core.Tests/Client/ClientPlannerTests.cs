using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Client;

public sealed class ClientPlannerTests
{
    private const long Gi = 1024L * 1024 * 1024;

    private static InstalledGame Iso(string code, string title, long size = 1_000_000_000, GameStorage st = GameStorage.IsoDvd, string ext = ".iso") =>
        new(new GameCode(code), title, st, Path.Combine("X:", st == GameStorage.IsoCd ? "CD" : "DVD", code + "." + title + ext), size, []);

    private static InstalledGame UlGame(string code, string title, long size = 5_000_000_000) =>
        new(new GameCode(code), title, GameStorage.Ul, "X:\\ul.cfg", size, []);

    private static LibraryGame Lib(string? code, string name, long size, DiscMedia media = DiscMedia.DVD) =>
        new("L:\\" + name + ".iso", name, size, DateTime.UtcNow, code is null ? null : new GameCode(code), media, null);

    private static StickReading Reading(IReadOnlyList<InstalledGame> games, TargetFileSystem fs = TargetFileSystem.Fat32,
        long total = 64 * Gi, long free = 10 * Gi, ExamResult? exam = null, Dictionary<string, int>? extents = null) =>
        new(new StickFacts("X:\\", "PS2", fs, total, free, 1), games, extents ?? [],
            exam ?? new ExamResult([], [], [], [], [], []));

    private static ClientChoices Choices(ClientMode mode, StickReading r) => new(mode, r);

    private static HashSet<string> Keys(params InstalledGame[] g) => g.Select(StickExam.KeyOf).ToHashSet();

    [Fact]
    public void Add_only_uses_free_space_now()
    {
        var r = Reading([Iso("SLUS_000.01", "A")], free: 10 * Gi);
        var c = Choices(ClientMode.AddOnly, r) with { NewGames = [Lib("SLUS_111.11", "B", 3 * Gi)] };
        var s = ClientPlanner.Space(c);
        Assert.Equal(10 * Gi, s.CapacityBytes);
        Assert.Equal(3 * Gi + ClientPlanner.NewGameArtEstimateBytes, s.EnteringBytes);
        Assert.Equal(10 * Gi - 3 * Gi - ClientPlanner.NewGameArtEstimateBytes - CopyPlanner.SpareBytes, s.RemainingBytes);
        Assert.True(s.Fits);
    }

    [Fact]
    public void Keep_some_uses_formatted_capacity_minus_kept()
    {
        var a = Iso("SLUS_000.01", "A", 1_000_000_000);
        var b = Iso("SLUS_000.02", "B", 2_000_000_000);
        var c = Choices(ClientMode.KeepSome, Reading([a, b])) with { Kept = Keys(a) };
        var s = ClientPlanner.Space(c);
        long rounded = (1_000_000_000 + 32_767) / 32_768 * 32_768;
        Assert.NotEqual(1_000_000_000, rounded);
        Assert.Equal(64 * Gi - 67_108_864, s.CapacityBytes);
        Assert.Equal(rounded, s.StayingBytes);
        Assert.Equal((2_000_000_000L + 32_767) / 32_768 * 32_768, s.LeavingBytes);
        Assert.Equal(s.CapacityBytes - rounded - CopyPlanner.SpareBytes, s.RemainingBytes);
    }

    [Fact]
    public void Not_fitting_says_how_much_it_passes()
    {
        var r = Reading([], free: 1 * Gi);
        var c = Choices(ClientMode.AddOnly, r) with { NewGames = [Lib("SLUS_111.11", "B", 3 * Gi)] };
        var plan = ClientPlanner.Build(c);
        Assert.False(plan.Space.Fits);
        Assert.Contains("passa", plan.Problems[0]);
        Assert.Contains("GB", plan.Problems[0]);
        Assert.Contains("pendrive maior", plan.Problems[0]);
    }

    [Theory]
    [InlineData(GameStorage.IsoDvd, 4_500_000_000L, ProfileId.Ps2Fat32, GameStorage.Ul)]
    [InlineData(GameStorage.IsoDvd, 4_500_000_000L, ProfileId.Ps2ExFat, GameStorage.IsoDvd)]
    [InlineData(GameStorage.Ul, 4_500_000_000L, ProfileId.Ps2ExFat, GameStorage.Ul)]
    [InlineData(GameStorage.IsoCd, 700_000_000L, ProfileId.Ps2Fat32, GameStorage.IsoCd)]
    public void Kept_games_keep_their_format_except_big_iso_to_fat32(GameStorage now, long size, ProfileId p, GameStorage expected)
        => Assert.Equal(expected, ClientPlanner.TargetStorage(now, size, p));

    [Fact]
    public void New_game_over_4gb_on_fat32_enters_as_ul()
    {
        var c = Choices(ClientMode.KeepSome, Reading([], TargetFileSystem.ExFat)) with
        {
            Profile = ProfileId.Ps2Fat32,
            NewGames = [Lib("SLUS_111.11", "Big", 4_500_000_000)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Equal(ProfileId.Ps2Fat32, plan.Profile);
        Assert.Single(plan.Entering);
        Assert.Empty(plan.Problems);
        Assert.Equal(GameStorage.Ul, ClientPlanner.TargetStorage(GameStorage.IsoDvd, 4_500_000_000, ProfileId.Ps2Fat32));
    }

    [Theory]
    [InlineData(TargetFileSystem.ExFat, ProfileId.Ps2ExFat)]
    [InlineData(TargetFileSystem.Fat32, ProfileId.Ps2Fat32)]
    [InlineData(TargetFileSystem.Ntfs, ProfileId.Ps2ExFat)]
    public void Default_profile_follows_the_stick(TargetFileSystem fs, ProfileId p)
        => Assert.Equal(p, ClientPlanner.DefaultProfile(fs));

    [Fact]
    public void Opl_folders_stay_by_default_in_keep_some()
    {
        var vmc = new OplFolder("VMC", 1_000, 2);
        var cfg = new OplFolder("CFG", 500, 1);
        var exam = new ExamResult([], [], [], [], [vmc, cfg], []);
        var g = Iso("SLUS_000.01", "A");
        var c = Choices(ClientMode.KeepSome, Reading([g], exam: exam)) with { Kept = Keys(g) };
        var plan = ClientPlanner.Build(c);
        Assert.Equal(["VMC", "CFG"], plan.KeptFolders.Select(f => f.Name));
        Assert.True(plan.Space.StayingBytes >= 1_000 + 500);

        var only = ClientPlanner.Build(c with { KeptFolders = new HashSet<string> { "CFG" } });
        Assert.Equal(["CFG"], only.KeptFolders.Select(f => f.Name));
        Assert.True(only.Space.LeavingBytes >= 1_000);
    }

    [Fact]
    public void Strays_leave_unless_marked()
    {
        var s1 = new StrayEntry("a.txt", 100, false, "x");
        var s2 = new StrayEntry("pasta", 200, true, "y");
        var exam = new ExamResult([], [], [], [s1, s2], [], []);
        var c = Choices(ClientMode.KeepSome, Reading([], exam: exam)) with { KeptStrays = new HashSet<string> { "pasta" } };
        var plan = ClientPlanner.Build(c);
        Assert.Equal(["pasta"], plan.KeptStrays.Select(s => s.RelativePath));
        Assert.Equal(["a.txt"], plan.DeletedStrays.Select(s => s.RelativePath));
    }

    [Fact]
    public void Duplicate_choice_makes_the_other_leave()
    {
        var a = Iso("SLUS_000.01", "A", 1000);
        var b = a with { Path = Path.Combine("X:", "CD", "SLUS_000.01.A.iso"), Storage = GameStorage.IsoCd };
        var exam = new ExamResult([], [], [new DuplicateGroup(new GameCode("SLUS_000.01"), [a, b], true)], [], [], []);
        var r = Reading([a, b], exam: exam);

        var none = ClientPlanner.Build(Choices(ClientMode.AddOnly, r));
        Assert.Equal(2, none.Staying.Count);
        Assert.Empty(none.Leaving);

        var plan = ClientPlanner.Build(Choices(ClientMode.AddOnly, r) with
        {
            DuplicateKeep = new Dictionary<string, string> { ["SLUS_000.01"] = StickExam.KeyOf(a) },
        });
        Assert.Equal([StickExam.KeyOf(a)], plan.Staying.Select(p => p.Key));
        Assert.Equal([b], plan.Leaving);
    }

    [Fact]
    public void Fragmented_game_warns_in_add_only()
    {
        var g = Iso("SLUS_000.01", "A");
        var key = StickExam.KeyOf(g);
        var fat = Reading([g], TargetFileSystem.Fat32, extents: new() { [key] = 2 });
        Assert.Contains("Manter alguns", ClientPlanner.FragmentationWarning(fat, ClientMode.AddOnly)!);
        Assert.Null(ClientPlanner.FragmentationWarning(fat, ClientMode.KeepSome));
        Assert.Null(ClientPlanner.FragmentationWarning(Reading([g], TargetFileSystem.Fat32, extents: new() { [key] = 1 }), ClientMode.AddOnly));

        Assert.Null(ClientPlanner.FragmentationWarning(Reading([g], TargetFileSystem.ExFat, extents: new() { [key] = 64 }), ClientMode.AddOnly));
        Assert.Contains("Manter alguns", ClientPlanner.FragmentationWarning(Reading([g], TargetFileSystem.ExFat, extents: new() { [key] = 65 }), ClientMode.AddOnly)!);

        var plan = ClientPlanner.Build(Choices(ClientMode.AddOnly, fat));
        Assert.Contains(plan.Warnings, w => w.Contains("Manter alguns"));
    }

    [Fact]
    public void Accepted_title_gives_final_name_and_counts_rename()
    {
        var g = Iso("SLUS_203.12", "SLUS_203.12");
        var h = Iso("SLUS_000.01", "Ok");
        var c = Choices(ClientMode.AddOnly, Reading([g, h])) with
        {
            Titles = new Dictionary<string, string> { [StickExam.KeyOf(g)] = "Final Fantasy X" },
            AcceptedRenames = Keys(g),
        };
        var plan = ClientPlanner.Build(c);
        var pg = plan.Staying.Single(p => p.Game == g);
        Assert.Equal("SLUS_203.12.Final Fantasy X.iso", pg.FinalName);
        Assert.Equal("Final Fantasy X", pg.Title);
        Assert.True(pg.Renamed);
        var ph = plan.Staying.Single(p => p.Game == h);
        Assert.False(ph.Renamed);
        Assert.Equal(1, plan.Renames);
    }

    [Fact]
    public void Zso_keeps_its_extension_and_never_becomes_ul()
    {
        var z = Iso("SLUS_000.01", "Z", 5_000_000_000, ext: ".zso");
        var plan = ClientPlanner.Build(Choices(ClientMode.AddOnly, Reading([z])));
        Assert.Equal("SLUS_000.01.Z.zso", plan.Staying[0].FinalName);
        Assert.Equal(GameStorage.IsoDvd, plan.Staying[0].Target);
        Assert.Contains(plan.Problems, p => p.Contains("não pode ser partido para FAT32") && p.Contains("exFAT"));

        var ok = ClientPlanner.Build(Choices(ClientMode.AddOnly, Reading([z], TargetFileSystem.ExFat)));
        Assert.Empty(ok.Problems);
    }

    [Fact]
    public void Two_games_with_the_same_final_name_is_a_problem()
    {
        var a = Iso("SLUS_000.01", "A");
        var b = Iso("SLUS_000.02", "B");
        Assert.Empty(ClientPlanner.Build(Choices(ClientMode.AddOnly, Reading([a, b]))).Problems);

        var same = Iso("SLUS_000.01", "Other");
        var c2 = Choices(ClientMode.AddOnly, Reading([a, same])) with
        {
            Titles = new Dictionary<string, string> { [StickExam.KeyOf(same)] = "A" },
            AcceptedRenames = Keys(same),
        };
        var plan = ClientPlanner.Build(c2);
        Assert.Contains(plan.Problems, p => p.StartsWith("Dois jogos ficariam com o nome SLUS_000.01.A.iso") && p.Contains("Arrumar"));
    }

    [Fact]
    public void Entering_game_colliding_with_a_staying_file_is_a_problem()
    {
        var a = Iso("SLUS_000.01", "A");
        var c = Choices(ClientMode.AddOnly, Reading([a])) with
        {
            NewGames = [Lib("SLUS_000.01", "A", 1_000_000_000)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Contains(plan.Problems, p => p.Contains("Já existe SLUS_000.01.A.iso neste pendrive. Mude o nome de um dos dois."));
        Assert.Null(plan.EnteringNames[0].SuggestedTitle); // same code: the same game, nothing to suggest
    }

    [Theory]
    [InlineData(ProfileId.Ps2Fat32, 4_500_000_000L)]
    [InlineData(ProfileId.Ps2ExFat, 4_500_000_000L)]
    [InlineData(ProfileId.Ps2Fat32, 700_000_000L)]
    public void Kept_game_without_code_cannot_go_to_the_backup(ProfileId profile, long size)
    {
        var g = new InstalledGame(null, "Sem codigo", GameStorage.IsoDvd, Path.Combine("X:", "DVD", "sem.iso"), size, []);
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([g])) with { Kept = Keys(g), Profile = profile });

        var problem = Assert.Single(plan.Problems);
        Assert.Equal("sem.iso não tem código e não pode ir para o backup. Desmarque o jogo (ele será apagado na formatação) ou use Somente adicionar.", problem);
    }

    [Fact]
    public void Leaving_game_without_code_is_no_problem_and_add_only_keeps_it()
    {
        var g = new InstalledGame(null, "Sem codigo", GameStorage.IsoDvd, Path.Combine("X:", "DVD", "sem.iso"), 700_000_000, []);
        var a = Iso("SLUS_000.01", "A");
        var keep = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([g, a])) with { Kept = Keys(a) });
        Assert.Empty(keep.Problems);

        var add = ClientPlanner.Build(Choices(ClientMode.AddOnly, Reading([g, a])));
        Assert.Empty(add.Problems);
        Assert.Contains(add.Staying, p => p.Game.Code is null);
    }

    [Fact]
    public void New_game_without_code_cannot_be_split()
    {
        var c = Choices(ClientMode.KeepSome, Reading([])) with { NewGames = [Lib(null, "Sem codigo", 4_500_000_000)], Profile = ProfileId.Ps2Fat32 };
        Assert.Contains(ClientPlanner.Build(c).Problems, p => p.Contains("não tem código") && p.Contains("exFAT"));

        var ex = c with { Profile = ProfileId.Ps2ExFat };
        Assert.DoesNotContain(ClientPlanner.Build(ex).Problems, p => p.Contains("não tem código"));
    }

    [Fact]
    public void Already_on_stick_is_by_code_of_staying_games()
    {
        var a = Iso("SLUS_000.01", "A");
        var b = Iso("SLUS_000.02", "B");
        var add = Choices(ClientMode.AddOnly, Reading([a, b]));
        Assert.True(ClientPlanner.AlreadyOnStick(add, Lib("SLUS_000.01", "x", 10)));
        Assert.False(ClientPlanner.AlreadyOnStick(add, Lib("SLUS_999.99", "x", 10)));
        Assert.False(ClientPlanner.AlreadyOnStick(add, Lib(null, "x", 10)));

        var keep = Choices(ClientMode.KeepSome, Reading([a, b])) with { Kept = Keys(b) };
        Assert.False(ClientPlanner.AlreadyOnStick(keep, Lib("SLUS_000.01", "x", 10)));
        Assert.True(ClientPlanner.AlreadyOnStick(keep, Lib("SLUS_000.02", "x", 10)));
    }

    [Fact]
    public void Staying_codes_agree_with_already_on_stick()
    {
        var a = Iso("SLUS_000.01", "A");
        var b = Iso("SLUS_000.02", "B");
        var add = Choices(ClientMode.AddOnly, Reading([a, b]));
        var keep = Choices(ClientMode.KeepSome, Reading([a, b])) with { Kept = Keys(b) };
        var probes = new[] { "SLUS_000.01", "SLUS_000.02", "SLUS_999.99" };

        Assert.Equal(["SLUS_000.01", "SLUS_000.02"], ClientPlanner.StayingCodes(add).OrderBy(x => x).ToArray());
        Assert.Equal(["SLUS_000.02"], ClientPlanner.StayingCodes(keep).ToArray());
        foreach (var c in new[] { add, keep })
            foreach (var code in probes)
                Assert.Equal(ClientPlanner.AlreadyOnStick(c, Lib(code, "x", 10)), ClientPlanner.StayingCodes(c).Contains(code));
    }

    [Fact]
    public void Entering_with_code_of_staying_ul_or_twice_is_a_warning_not_a_problem()
    {
        var ul = UlGame("SLUS_000.01", "Big");
        var c = Choices(ClientMode.AddOnly, Reading([ul])) with
        {
            NewGames = [Lib("SLUS_000.01", "Again", 100), Lib("SLUS_555.55", "P", 100), Lib("SLUS_555.55", "Q", 100)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Empty(plan.Problems);
        Assert.Contains(plan.Warnings, w => w.Contains("Again") && w.Contains("Big"));
        Assert.Contains(plan.Warnings, w => w.Contains("P") && w.Contains("Q"));
    }

    [Fact]
    public void Art_to_fill_lists_codes_only_when_fill_art_is_on()
    {
        var a = Iso("SLUS_000.01", "A");
        var b = Iso("SLUS_000.02", "B");
        var exam = new ExamResult([], [new ArtGap(StickExam.KeyOf(a), a, true, [ArtType.COV])], [], [], [], []);
        var r = Reading([a, b], exam: exam);
        Assert.Equal(["SLUS_000.01"], ClientPlanner.Build(Choices(ClientMode.AddOnly, r) with { FillArt = true }).ArtToFill);
        Assert.Empty(ClientPlanner.Build(Choices(ClientMode.AddOnly, r)).ArtToFill);
    }

    [Fact]
    public void Plan_flags_and_backup_bytes_follow_the_mode()
    {
        var a = Iso("SLUS_000.01", "A", 1000);
        var keep = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([a])) with { Kept = Keys(a) });
        Assert.True(keep.Formats);
        Assert.Equal(1000, keep.BackupBytes);
        var add = ClientPlanner.Build(Choices(ClientMode.AddOnly, Reading([a])));
        Assert.False(add.Formats);
        Assert.Equal(0, add.BackupBytes);
    }

    [Fact]
    public void Plan_round_trips_as_json()
    {
        var a = Iso("SLUS_000.01", "A", 1000);
        var c = Choices(ClientMode.AddOnly, Reading([a])) with { NewGames = [Lib("SLUS_111.11", "B", 100)] };
        var plan = ClientPlanner.Build(c);
        var json = System.Text.Json.JsonSerializer.Serialize(plan);
        var back = System.Text.Json.JsonSerializer.Deserialize<ClientPlan>(json)!;
        Assert.Equal(plan.Staying.Count, back.Staying.Count);
        Assert.Equal(plan.Staying[0].FinalName, back.Staying[0].FinalName);
        Assert.Equal(plan.Space, back.Space);
        Assert.Equal(plan.Entering[0].Code, back.Entering[0].Code);
    }

    [Fact]
    public void Staying_art_counts_in_space_and_backup()
    {
        var a = Iso("SLUS_000.01", "A", 1000);
        var art = new Dictionary<string, ArtUsage> { ["SLUS_000.01"] = new ArtUsage(100_000, 2), ["SLUS_999.99"] = new ArtUsage(9_999_999, 5) };
        var r = Reading([a]) with { Art = art };
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, r) with { Kept = Keys(a) });
        long artRounded = (100_000 + 2 * 32_767 + 32_767) / 32_768 * 32_768;
        Assert.Equal(32_768 + artRounded, plan.Space.StayingBytes);
        Assert.Equal(1000 + 100_000, plan.BackupBytes);
        var gone = ClientPlanner.Build(Choices(ClientMode.KeepSome, r));
        Assert.Equal(0, gone.BackupBytes);
        Assert.Equal(0, gone.Space.StayingBytes);
    }

    [Fact]
    public void Folders_are_rounded_per_file()
    {
        var vmc = new OplFolder("VMC", 100, 10);
        var exam = new ExamResult([], [], [], [new StrayEntry("pasta", 100, true, "y", 10)], [vmc], []);
        var c = Choices(ClientMode.KeepSome, Reading([], exam: exam)) with { KeptStrays = new HashSet<string> { "pasta" } };
        long each = (100 + 10 * 32_767 + 32_767) / 32_768 * 32_768;
        Assert.Equal(2 * each, ClientPlanner.Space(c).StayingBytes);
    }

    [Fact]
    public void Duplicate_choice_matching_no_copy_keeps_both()
    {
        var a = Iso("SLUS_000.01", "A", 1000);
        var b = a with { Path = Path.Combine("X:", "CD", "SLUS_000.01.A.iso"), Storage = GameStorage.IsoCd };
        var exam = new ExamResult([], [], [new DuplicateGroup(new GameCode("SLUS_000.01"), [a, b], true)], [], [], []);
        var plan = ClientPlanner.Build(Choices(ClientMode.AddOnly, Reading([a, b], exam: exam)) with
        {
            DuplicateKeep = new Dictionary<string, string> { ["SLUS_000.01"] = "caminho-que-nao-existe" },
        });
        Assert.Equal(2, plan.Staying.Count);
        Assert.Empty(plan.Leaving);
    }

    [Fact]
    public void Add_only_ignores_the_chosen_profile()
    {
        var big = Iso("SLUS_000.01", "Big", 5_000_000_000);
        var c = Choices(ClientMode.AddOnly, Reading([big], TargetFileSystem.ExFat)) with { Profile = ProfileId.Ps2Fat32 };
        var plan = ClientPlanner.Build(c);
        Assert.Equal(GameStorage.IsoDvd, plan.Staying[0].Target);
        Assert.Null(plan.Profile);
        Assert.Empty(plan.Problems);
    }

    [Fact]
    public void Tiny_overage_never_says_zero_gb()
    {
        var free = 3 * Gi + ClientPlanner.NewGameArtEstimateBytes + CopyPlanner.SpareBytes - 1_000;
        var c = Choices(ClientMode.AddOnly, Reading([], free: free)) with { NewGames = [Lib("SLUS_111.11", "B", 3 * Gi)] };
        var problem = ClientPlanner.Build(c).Problems[0];
        Assert.Contains("0,1 GB", problem);
        Assert.DoesNotContain("0,0", problem);
    }

    // ---- nomes (ajustes do teste real, 6.4) ----

    private static InstalledGame At(string code, string title, string fileName, GameStorage st = GameStorage.IsoDvd) =>
        new(new GameCode(code), title, st, Path.Combine("X:", st == GameStorage.IsoCd ? "CD" : "DVD", fileName), 1_000_000_000, []);

    private static ExamResult ExamWithFix(InstalledGame g, string title, string proposed) =>
        new([new NameFix(StickExam.KeyOf(g), g, Path.GetFileName(g.Path), title, proposed, "motivo")], [], [], [], [], []);

    [Fact]
    public void AddOnly_ExFat_EnteringUsesNewNaming()
    {
        var c = Choices(ClientMode.AddOnly, Reading([], TargetFileSystem.ExFat)) with
        {
            NewGames = [Lib("SLUS_203.12", "SLUS_203.12.God of War II (BR)", 1_000_000_000)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Equal(IsoNaming.New, plan.Naming);
        Assert.Equal("God of War II (BR).iso", plan.EnteringNames[0].FinalName);
        Assert.Equal("God of War II (BR)", plan.EnteringNames[0].Title);
        Assert.Equal("God of War II (BR)", plan.EnteringTitles[c.NewGames[0].Path]);
        Assert.Null(plan.EnteringNames[0].SuggestedTitle);
    }

    [Fact]
    public void AddOnly_Fat32_EnteringUsesOldNaming()
    {
        var c = Choices(ClientMode.AddOnly, Reading([], TargetFileSystem.Fat32)) with
        {
            NewGames = [Lib("SLUS_203.12", "SLUS_203.12.God of War II (BR)", 1_000_000_000)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Equal(IsoNaming.Old, plan.Naming);
        Assert.Equal("SLUS_203.12.God of War II (BR).iso", plan.EnteringNames[0].FinalName);
    }

    [Fact]
    public void Entering_title_comes_from_the_database_when_the_file_name_is_only_the_code()
    {
        var c = Choices(ClientMode.AddOnly, Reading([], TargetFileSystem.ExFat)) with
        {
            NewGames = [Lib("SLUS_203.12", "SLUS_203.12", 1_000_000_000)],
            TitleDb = new FakeTitles(new() { ["SLUS_203.12"] = "God of War II" }),
        };
        Assert.Equal("God of War II.iso", ClientPlanner.Build(c).EnteringNames[0].FinalName);
    }

    [Fact]
    public void Entering_edited_title_is_sanitized_and_found_ignoring_case()
    {
        var lib = Lib("SLUS_203.12", "SLUS_203.12.God of War II", 1_000_000_000);
        var c = Choices(ClientMode.AddOnly, Reading([], TargetFileSystem.ExFat)) with
        {
            NewGames = [lib],
            Titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [lib.Path.ToUpperInvariant()] = "God: of War?" },
        };
        var plan = ClientPlanner.Build(c);
        var clean = GameFileName.SanitizeTitle("God: of War?");
        Assert.Equal(clean, plan.EnteringNames[0].Title);
        Assert.Equal(clean + ".iso", plan.EnteringNames[0].FinalName);
        Assert.Equal(clean, plan.EnteringTitles[lib.Path.ToUpperInvariant()]);
    }

    [Fact]
    public void DeclinedFix_KeepsCurrentName()
    {
        var g = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var r = Reading([g], TargetFileSystem.ExFat, exam: ExamWithFix(g, "Tekken 5", "Tekken 5.iso"));
        var plan = ClientPlanner.Build(Choices(ClientMode.AddOnly, r));
        Assert.False(plan.Staying[0].Renamed);
        Assert.Equal("SLUS_209.99.Tekken 5.iso", plan.Staying[0].FinalName);
        Assert.Equal(0, plan.Renames);
    }

    [Fact]
    public void AcceptedFix_Renames()
    {
        var g = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var r = Reading([g], TargetFileSystem.ExFat, exam: ExamWithFix(g, "Tekken 5", "Tekken 5.iso"));
        var plan = ClientPlanner.Build(Choices(ClientMode.AddOnly, r) with { AcceptedRenames = Keys(g) });
        Assert.True(plan.Staying[0].Renamed);
        Assert.Equal("Tekken 5.iso", plan.Staying[0].FinalName);
        Assert.Equal(1, plan.Renames);
    }

    [Fact]
    public void AddOnly_title_without_acceptance_does_not_rename()
    {
        var g = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var c = Choices(ClientMode.AddOnly, Reading([g], TargetFileSystem.Fat32)) with
        {
            Titles = new Dictionary<string, string> { [StickExam.KeyOf(g)] = "Outro" },
        };
        var plan = ClientPlanner.Build(c);
        Assert.Equal("SLUS_209.99.Tekken 5.iso", plan.Staying[0].FinalName);
        Assert.False(plan.Staying[0].Renamed);
    }

    [Fact]
    public void KeepSome_Fat32ToExFat_DeclinedKeepsExactName()
    {
        var g = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var r = Reading([g], TargetFileSystem.Fat32, exam: ExamWithFix(g, "Tekken 5", "SLUS_209.99.Tekken 5.iso"));
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, r) with { Kept = Keys(g), Profile = ProfileId.Ps2ExFat });
        Assert.Equal(IsoNaming.New, plan.Naming);
        Assert.Equal("SLUS_209.99.Tekken 5.iso", plan.Staying[0].FinalName);
        Assert.False(plan.Staying[0].Renamed);
    }

    [Fact]
    public void KeepSome_Fat32ToExFat_AcceptedGetsNewFormat()
    {
        var g = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var r = Reading([g], TargetFileSystem.Fat32, exam: ExamWithFix(g, "Tekken 5", "SLUS_209.99.Tekken 5.iso"));
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, r) with
        {
            Kept = Keys(g),
            Profile = ProfileId.Ps2ExFat,
            AcceptedRenames = Keys(g),
            Titles = new Dictionary<string, string> { [StickExam.KeyOf(g)] = "Tekken 5" },
        });
        Assert.Equal("Tekken 5.iso", plan.Staying[0].FinalName);
        Assert.True(plan.Staying[0].Renamed);
    }

    [Fact]
    public void KeepSome_Fat32ToExFat_StandardGameGetsNewFormat()
    {
        var g = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([g], TargetFileSystem.Fat32)) with
        {
            Kept = Keys(g),
            Profile = ProfileId.Ps2ExFat,
        });
        Assert.Equal("Tekken 5.iso", plan.Staying[0].FinalName);
        Assert.Equal("Tekken 5", plan.Staying[0].Title);
        Assert.True(plan.Staying[0].Renamed);
        Assert.Equal(1, plan.Renames);
    }

    [Fact]
    public void KeepSome_ExFatToFat32_StandardGameGetsOldFormat_and_same_system_keeps_name()
    {
        var g = At("SLUS_209.99", "Tekken 5", "Tekken 5.iso");
        var r = Reading([g], TargetFileSystem.ExFat);
        var toFat = ClientPlanner.Build(Choices(ClientMode.KeepSome, r) with { Kept = Keys(g), Profile = ProfileId.Ps2Fat32 });
        Assert.Equal("SLUS_209.99.Tekken 5.iso", toFat.Staying[0].FinalName);
        Assert.True(toFat.Staying[0].Renamed);

        var same = ClientPlanner.Build(Choices(ClientMode.KeepSome, r) with { Kept = Keys(g), Profile = ProfileId.Ps2ExFat });
        Assert.Equal("Tekken 5.iso", same.Staying[0].FinalName);
        Assert.False(same.Staying[0].Renamed);
    }

    [Fact]
    public void UlGame_StaysUl_OnExFat()
    {
        var ul = UlGame("SLUS_000.01", "Big");
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([ul], TargetFileSystem.Fat32)) with
        {
            Kept = Keys(ul),
            Profile = ProfileId.Ps2ExFat,
        });
        Assert.Equal(GameStorage.Ul, plan.Staying[0].Target);
        Assert.Equal("Big", plan.Staying[0].FinalName);
        Assert.False(plan.Staying[0].Renamed);
    }

    [Fact]
    public void Big_iso_to_fat32_gets_the_ul_name()
    {
        var g = new InstalledGame(new GameCode("SLUS_209.99"), "Tekken 5", GameStorage.IsoDvd,
            Path.Combine("X:", "DVD", "Tekken 5.iso"), 5_000_000_000, []);
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([g], TargetFileSystem.ExFat, total: 128 * Gi)) with
        {
            Kept = Keys(g),
            Profile = ProfileId.Ps2Fat32,
        });
        Assert.Equal(GameStorage.Ul, plan.Staying[0].Target);
        Assert.Equal(GameFileName.ForUl("Tekken 5", new GameCode("SLUS_209.99")), plan.Staying[0].FinalName);
        Assert.False(plan.Staying[0].Renamed);
    }

    [Fact]
    public void EnteringSameNameAsStaying_SuggestsCodeSuffix()
    {
        var g = At("SLUS_209.99", "Tekken 5", "Tekken 5.iso");
        var c = Choices(ClientMode.AddOnly, Reading([g], TargetFileSystem.ExFat)) with
        {
            NewGames = [Lib("SLES_531.99", "SLES_531.99.Tekken 5", 1_000_000_000)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Equal("Tekken 5 (SLES_531.99)", plan.EnteringNames[0].SuggestedTitle);
        Assert.Contains(plan.Problems, p => p.Contains("Já existe Tekken 5.iso neste pendrive. Mude o nome de um dos dois."));
        Assert.DoesNotContain(plan.Problems, p => p.Contains("Arrumar"));
    }

    [Fact]
    public void EnteringSameName_WithEditedTitle_NoProblem()
    {
        var g = At("SLUS_209.99", "Tekken 5", "Tekken 5.iso");
        var lib = Lib("SLES_531.99", "SLES_531.99.Tekken 5", 1_000_000_000);
        var c = Choices(ClientMode.AddOnly, Reading([g], TargetFileSystem.ExFat)) with
        {
            NewGames = [lib],
            Titles = new Dictionary<string, string> { [lib.Path] = "Tekken 5 (SLES_531.99)" },
        };
        var plan = ClientPlanner.Build(c);
        Assert.Empty(plan.Problems);
        Assert.Equal("Tekken 5 (SLES_531.99).iso", plan.EnteringNames[0].FinalName);
        Assert.Null(plan.EnteringNames[0].SuggestedTitle);
    }

    [Fact]
    public void SameCode_Entering_Warns()
    {
        var c = Choices(ClientMode.AddOnly, Reading([], TargetFileSystem.ExFat)) with
        {
            NewGames = [Lib("SLUS_209.99", "SLUS_209.99.Tekken 5", 100), Lib("SLUS_209.99", "Tekken 5 (BR)", 100)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Empty(plan.Problems);
        Assert.Contains(plan.Warnings, w => w.Contains("são o mesmo jogo (código SLUS_209.99). Os dois ocupam espaço e dividem as mesmas artes no OPL."));
    }

    [Fact]
    public void SameCode_Entering_with_the_same_file_name_is_a_problem()
    {
        var c = Choices(ClientMode.AddOnly, Reading([], TargetFileSystem.ExFat)) with
        {
            NewGames = [Lib("SLUS_209.99", "SLUS_209.99.Tekken 5", 100), Lib("SLUS_209.99", "Tekken 5", 100)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Contains("SLUS_209.99.Tekken 5 e Tekken 5 são o mesmo jogo (código SLUS_209.99) e teriam o mesmo nome. Desmarque um dos dois.", plan.Problems);
        Assert.DoesNotContain(plan.Problems, p => p.Contains("Já existe"));
        Assert.All(plan.EnteringNames, e => Assert.Null(e.SuggestedTitle));
    }

    [Fact]
    public void SameCode_Entering_both_ul_on_fat32_is_a_problem()
    {
        var c = Choices(ClientMode.KeepSome, Reading([], TargetFileSystem.Fat32, total: 128 * Gi)) with
        {
            Profile = ProfileId.Ps2Fat32,
            NewGames = [Lib("SLUS_209.99", "Tekken 5", 4_500_000_000), Lib("SLUS_209.99", "Tekken 5 (BR)", 4_500_000_000)],
        };
        var plan = ClientPlanner.Build(c);
        Assert.Contains("Tekken 5 e Tekken 5 (BR) são o mesmo jogo (código SLUS_209.99) e só um deles pode ser gravado neste pendrive FAT32. Desmarque um dos dois.", plan.Problems);
        Assert.DoesNotContain(plan.Warnings, w => w.Contains("ocupam espaço"));
    }

    [Fact]
    public void KeepSome_FormatChange_colliding_adopters_keep_their_names()
    {
        var us = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var eu = At("SLES_531.99", "Tekken 5", "SLES_531.99.Tekken 5.iso");
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([us, eu], TargetFileSystem.Fat32)) with
        {
            Kept = Keys(us, eu),
            Profile = ProfileId.Ps2ExFat,
        });
        Assert.Empty(plan.Problems);
        Assert.Equal("SLUS_209.99.Tekken 5.iso", plan.Staying.Single(p => p.Game == us).FinalName);
        Assert.Equal("SLES_531.99.Tekken 5.iso", plan.Staying.Single(p => p.Game == eu).FinalName);
        Assert.All(plan.Staying, p => Assert.False(p.Renamed));
    }

    [Fact]
    public void KeepSome_FormatChange_only_the_non_colliding_game_adopts()
    {
        var us = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var eu = At("SLES_531.99", "Tekken 5", "SLES_531.99.Tekken 5.iso");
        var gow = At("SLUS_203.12", "God of War II", "SLUS_203.12.God of War II.iso");
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([us, eu, gow], TargetFileSystem.Fat32)) with
        {
            Kept = Keys(us, eu, gow),
            Profile = ProfileId.Ps2ExFat,
        });
        Assert.Empty(plan.Problems);
        var g = plan.Staying.Single(p => p.Game == gow);
        Assert.Equal("God of War II.iso", g.FinalName);
        Assert.True(g.Renamed);
        Assert.Equal(1, plan.Renames);
    }

    [Fact]
    public void KeepSome_FormatChange_adopter_colliding_with_entering_or_stray_keeps_its_name()
    {
        var us = At("SLUS_209.99", "Tekken 5", "SLUS_209.99.Tekken 5.iso");
        var gow = At("SLUS_203.12", "God of War II", "SLUS_203.12.God of War II.iso");
        var stray = new StrayEntry(Path.Combine("DVD", "God of War II.iso"), 10, false, "x");
        var exam = new ExamResult([], [], [], [stray], [], []);
        var plan = ClientPlanner.Build(Choices(ClientMode.KeepSome, Reading([us, gow], TargetFileSystem.Fat32, exam: exam)) with
        {
            Kept = Keys(us, gow),
            KeptStrays = new HashSet<string> { stray.RelativePath },
            Profile = ProfileId.Ps2ExFat,
            NewGames = [Lib("SLES_531.99", "SLES_531.99.Tekken 5", 1_000_000_000)],
        });
        Assert.Empty(plan.Problems);
        Assert.Equal("SLUS_209.99.Tekken 5.iso", plan.Staying.Single(p => p.Game == us).FinalName);
        Assert.Equal("SLUS_203.12.God of War II.iso", plan.Staying.Single(p => p.Game == gow).FinalName);
        Assert.Equal("Tekken 5.iso", plan.EnteringNames[0].FinalName);
        Assert.Equal(0, plan.Renames);
    }

    [Fact]
    public void Suggested_title_keeps_the_code_within_64_bytes()
    {
        var t = new string('A', 64);
        var g = At("SLUS_209.99", t, t + ".iso");
        var c = Choices(ClientMode.AddOnly, Reading([g], TargetFileSystem.ExFat)) with
        {
            NewGames = [Lib("SLES_531.99", "SLES_531.99." + t, 1_000_000_000)],
        };
        var suggested = ClientPlanner.Build(c).EnteringNames[0].SuggestedTitle!;
        Assert.Equal(new string('A', 64 - " (SLES_531.99)".Length) + " (SLES_531.99)", suggested);
        Assert.Equal(64, System.Text.Encoding.UTF8.GetByteCount(suggested));
    }

    [Fact]
    public void Plan_with_names_round_trips_as_json()
    {
        var c = Choices(ClientMode.AddOnly, Reading([], TargetFileSystem.ExFat)) with
        {
            NewGames = [Lib("SLUS_203.12", "SLUS_203.12.God of War II (BR)", 100)],
        };
        var plan = ClientPlanner.Build(c);
        var back = System.Text.Json.JsonSerializer.Deserialize<ClientPlan>(System.Text.Json.JsonSerializer.Serialize(plan))!;
        Assert.Equal(IsoNaming.New, back.Naming);
        Assert.Equal("God of War II (BR).iso", back.EnteringNames[0].FinalName);
        Assert.Equal("God of War II (BR)", back.EnteringTitles[c.NewGames[0].Path]);
    }

    [Theory]
    [InlineData(ClientMode.KeepSome, TargetFileSystem.Fat32, ProfileId.Ps2ExFat, IsoNaming.New)]
    [InlineData(ClientMode.KeepSome, TargetFileSystem.ExFat, ProfileId.Ps2Fat32, IsoNaming.Old)]
    [InlineData(ClientMode.KeepSome, TargetFileSystem.Fat32, null, IsoNaming.Old)]
    [InlineData(ClientMode.AddOnly, TargetFileSystem.ExFat, ProfileId.Ps2Fat32, IsoNaming.New)]
    [InlineData(ClientMode.AddOnly, TargetFileSystem.Fat32, ProfileId.Ps2ExFat, IsoNaming.Old)]
    [InlineData(ClientMode.AddOnly, TargetFileSystem.Ntfs, null, IsoNaming.Old)]
    public void Naming_follows_the_profile_or_the_stick(ClientMode mode, TargetFileSystem fs, ProfileId? profile, IsoNaming expected)
        => Assert.Equal(expected, ClientPlanner.NamingOf(Choices(mode, Reading([], fs)) with { Profile = profile }));

    private static Ps1Game Ps1(string name, params long[] discBytes) =>
        new(@"L:\PS1\" + name + ".cue", name, Ps1Names.OplTitle(name),
            discBytes.Select((b, i) => new Ps1Disc(i + 1, Ps1SourceKind.Cue, $@"L:\PS1\{name} (Disc {i + 1}).cue", b, DateTime.UtcNow)).ToList(),
            null, null);

    private static long Ps1Cost(Ps1Game g) => g.SizeBytes + 2 * 131072 + 167700 + ClientPlanner.NewGameArtEstimateBytes;

    [Fact]
    public void Ps1SpaceCounted()
    {
        var one = Ps1("Crash Bandicoot (USA)", 500_000_000);
        var two = Ps1("Final Fantasy VII (USA)", 600_000_000, 650_000_000, 700_000_000);
        var c = Choices(ClientMode.AddOnly, Reading([], free: 10 * Gi)) with
        {
            NewGames = [Lib("SLUS_111.11", "B", 1 * Gi)],
            NewPs1Games = [one, two],
        };
        var plan = ClientPlanner.Build(c);
        long expected = 1 * Gi + ClientPlanner.NewGameArtEstimateBytes + Ps1Cost(one) + Ps1Cost(two) + ClientPlanner.Ps1FixedBytes;
        Assert.Equal(1_200_000, ClientPlanner.Ps1FixedBytes);
        Assert.Equal(expected, plan.Space.EnteringBytes);
        Assert.Equal(10 * Gi - expected - CopyPlanner.SpareBytes, plan.Space.RemainingBytes);
        Assert.Equal([one, two], plan.EnteringPs1);
        Assert.Empty(plan.Problems);
    }

    [Fact]
    public void Ps1AlreadyOnStickAddOnly()
    {
        var crash = Ps1("Crash Bandicoot (USA)", 500_000_000);
        var ff = Ps1("Final Fantasy VII (USA)", 600_000_000, 650_000_000);
        var r = Reading([]) with { Ps1Vcds = ["crash bandicoot (usa).vcd", "D2_Final Fantasy VII (USA).VCD"] };
        var c = Choices(ClientMode.AddOnly, r) with { NewPs1Games = [crash, ff] };

        Assert.True(ClientPlanner.Ps1AlreadyOnStick(c, crash));
        Assert.True(ClientPlanner.Ps1AlreadyOnStick(c, ff)); // any disc counts
        var plan = ClientPlanner.Build(c);
        Assert.Empty(plan.EnteringPs1);
        Assert.Equal(0, plan.Space.EnteringBytes); // nothing enters: no fixed bytes either
    }

    [Fact]
    public void Ps1OnStickWithOrWithoutD1()
    {
        var crash = Ps1("Crash Bandicoot (USA)", 500_000_000);
        var ff = Ps1("Final Fantasy VII (USA)", 600_000_000, 650_000_000);
        var spyro = Ps1("Spyro the Dragon (USA)", 500_000_000);
        var r = Reading([]) with { Ps1Vcds = ["D1_Crash Bandicoot (USA).VCD", "final fantasy vii (usa).vcd", "D2_Spyro the Dragon (USA).VCD"] };
        var c = Choices(ClientMode.AddOnly, r) with { NewPs1Games = [crash, ff, spyro] };

        Assert.True(ClientPlanner.Ps1AlreadyOnStick(c, crash));    // one disc, written as D1_
        Assert.True(ClientPlanner.Ps1AlreadyOnStick(c, ff));       // several discs, written without D1_
        Assert.False(ClientPlanner.Ps1AlreadyOnStick(c, spyro));   // one disc: only D1_ counts, not D2_
        Assert.Equal([spyro], ClientPlanner.Build(c).EnteringPs1);
    }

    [Fact]
    public void Ps1OnStickIgnoredWhenPopsDropped()
    {
        var crash = Ps1("Crash Bandicoot (USA)", 500_000_000);
        var pops = new OplFolder("POPS", 500_000_000, 1);
        var cfg = new OplFolder("CFG", 100, 1);
        var exam = new ExamResult([], [], [], [], [pops, cfg], []);
        var r = Reading([], exam: exam) with { Ps1Vcds = ["Crash Bandicoot (USA).VCD"] };
        var kept = Choices(ClientMode.KeepSome, r) with { NewPs1Games = [crash] };
        Assert.True(ClientPlanner.Ps1AlreadyOnStick(kept, crash));
        Assert.True(ClientPlanner.Ps1AlreadyOnStick(kept with { KeptFolders = new HashSet<string> { "POPS" } }, crash));

        var dropped = kept with { KeptFolders = new HashSet<string> { "CFG" } };
        Assert.False(ClientPlanner.Ps1AlreadyOnStick(dropped, crash));
        Assert.Equal([crash], ClientPlanner.Build(dropped).EnteringPs1);
    }

    [Fact]
    public void TwoPs1SameNameIsProblem()
    {
        var a = Ps1("Crash Bandicoot (USA)", 500_000_000) with { Key = @"L:\A\Crash Bandicoot (USA).cue" };
        var b = Ps1("Crash Bandicoot (USA)", 500_000_000) with { Key = @"L:\B\Crash Bandicoot (USA).cue" };
        var bad = Ps1("Quebrado", 0) with { Discs = [], Problem = "Falta o arquivo \"x.bin\" deste jogo. Coloque todos os .bin junto do .cue." };
        var c = Choices(ClientMode.AddOnly, Reading([])) with { NewPs1Games = [a, b, bad] };
        var plan = ClientPlanner.Build(c);
        Assert.Contains("Dois jogos de PS1 escolhidos ficam com o mesmo nome no pendrive: Crash Bandicoot (USA).VCD. Desmarque um deles.", plan.Problems);
        Assert.Contains(bad.Problem, plan.Problems);
        Assert.DoesNotContain(bad, plan.EnteringPs1);
    }

    [Fact]
    public void NoPs1NoChange()
    {
        var a = Iso("SLUS_000.01", "A", 1_000_000_000);
        var b = Iso("SLUS_000.02", "B", 2_000_000_000);
        foreach (var mode in new[] { ClientMode.AddOnly, ClientMode.KeepSome })
        {
            var r = Reading([a, b], free: 5 * Gi);
            var c = Choices(mode, r) with { Kept = Keys(a), NewGames = [Lib("SLUS_111.11", "N", 2 * Gi)] };
            var today = ClientPlanner.Build(c);
            // A stick with PS1 games on it and an empty PS1 choice change nothing.
            var withVcds = ClientPlanner.Build(c with { Reading = r with { Ps1Vcds = ["Crash Bandicoot (USA).VCD"] } });
            Assert.Equal(today.Space, withVcds.Space);
            Assert.Equal(today.Problems, withVcds.Problems);
            Assert.Empty(withVcds.EnteringPs1);
            Assert.Equal(2 * Gi + ClientPlanner.NewGameArtEstimateBytes, today.Space.EnteringBytes);
        }
    }

    [Theory]
    [InlineData(ClientMode.KeepSome, TargetFileSystem.Fat32, ProfileId.Ps2ExFat, true)]
    [InlineData(ClientMode.KeepSome, TargetFileSystem.ExFat, ProfileId.Ps2Fat32, false)]
    [InlineData(ClientMode.KeepSome, TargetFileSystem.ExFat, null, true)]
    [InlineData(ClientMode.AddOnly, TargetFileSystem.ExFat, ProfileId.Ps2Fat32, true)]
    [InlineData(ClientMode.AddOnly, TargetFileSystem.Fat32, ProfileId.Ps2ExFat, false)]
    public void Ps1ExFatFollowsProfile(ClientMode mode, TargetFileSystem fs, ProfileId? profile, bool expected)
        => Assert.Equal(expected, ClientPlanner.Build(Choices(mode, Reading([], fs)) with { Profile = profile }).Ps1ExFat);

    [Fact]
    public void StickReaderListsVcds()
    {
        var root = Path.Combine(Path.GetTempPath(), "ps2kit-ps1vcd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var empty = StickReader.Read(root, new FakeVolumeReader(), new FakeTitles(new()), _ => 1, CancellationToken.None);
            Assert.Empty(empty.Ps1Vcds);

            var pops = Directory.CreateDirectory(Path.Combine(root, "POPS")).FullName;
            File.WriteAllBytes(Path.Combine(pops, "Crash Bandicoot (USA).VCD"), [1]);
            File.WriteAllBytes(Path.Combine(pops, "D1_Final Fantasy VII.vcd"), [1]);
            File.WriteAllBytes(Path.Combine(pops, "POPS_IOX.PAK"), [1]);
            Directory.CreateDirectory(Path.Combine(pops, "Crash Bandicoot (USA)"));

            var reading = StickReader.Read(root, new FakeVolumeReader(), new FakeTitles(new()), _ => 1, CancellationToken.None);
            Assert.Equal(["Crash Bandicoot (USA).VCD", "D1_Final Fantasy VII.vcd"], reading.Ps1Vcds.Order(StringComparer.OrdinalIgnoreCase));
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class FakeTitles(Dictionary<string, string> map) : ITitleLookup
    {
        public string? Find(GameCode code) => map.TryGetValue(code.Value, out var t) ? t : null;
    }
}
