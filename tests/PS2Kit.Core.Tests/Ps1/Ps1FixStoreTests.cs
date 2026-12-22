using System.Text;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1FixStoreTests : IDisposable
{
    private readonly Ps1FixWorld _w = new();
    public void Dispose() => _w.Dispose();

    private sealed class Crash : Exception;

    private static Ps1FixStore Store(Action<Ps1FixStep, int, string>? before = null, Func<string, byte[]>? readBack = null, long free = 1L << 40) =>
        new(_ => free, before, readBack, () => new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));

    private (InstalledGame Game, Ps1FixPlan Plan) Ready(string folder = @"Jogo [SLUS-01234]", int discs = 1, Ps1FixStore? store = null)
    {
        var game = _w.Game("Jogo", discs, "SLUS_012.34");
        var plan = (store ?? Store()).Plan(_w.Root, game, _w.Match(game, folder));
        Assert.Null(plan.Refused);
        return (game, plan);
    }

    private string Cheats(string stem) => Path.Combine(_w.Disc(stem), "CHEATS.TXT");

    [Fact]
    public void Apply_copies_the_files_as_they_were_read_and_writes_the_record()
    {
        var patch = _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var trojan = _w.PackFile(@"Jogo [SLUS-01234]\TROJAN_1.BIN", Ps1FixWorld.FixBytes("TROJAN_1", 300_000, 7));
        var (game, plan) = Ready();

        Assert.Equal(["PATCH_1.BIN", "TROJAN_1.BIN"], plan.Entering.Select(f => f.Name));
        Assert.Equal(["Jogo"], plan.Discs.Select(d => d.Folder));
        Store().Apply(_w.Root, game, plan);

        Assert.Equal(File.ReadAllBytes(patch), File.ReadAllBytes(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN")));
        Assert.Equal(File.ReadAllBytes(trojan), File.ReadAllBytes(Path.Combine(_w.Disc("Jogo"), "TROJAN_1.BIN")));
        var record = File.ReadAllText(Path.Combine(_w.Disc("Jogo"), "correcao-ps2kit.json"));
        Assert.Contains("\"correcao\": \"Jogo [SLUS-01234]\"", record);
        Assert.Contains(plan.Entering[0].Sha256, record);
        Assert.DoesNotContain(_w.Temp.Replace("\\", "\\\\"), record);
        Assert.DoesNotContain(":\\\\", record);
        Assert.False(File.Exists(Cheats("Jogo")));
        Assert.Equal("Jogo [SLUS-01234]", Store().Status(_w.Root, game).Applied);
    }

    [Fact]
    public void Apply_then_undo_leaves_the_folder_byte_for_byte_as_before()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        _w.PackFile(@"Jogo [SLUS-01234]\TROJAN_2.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\r\n$COMPATIBILITY_0x03\r\nCOMPATIBILITY_0x01\r\n$CODECACHE_ADDON_0\r\n");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN"), [9, 9, 9]);
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "trojan_5.bin"), [8, 8]);
        File.WriteAllText(Cheats("Jogo"), "$SAFEMODE\n$COMPATIBILITY_0x01\n// minha nota\n");
        var before = _w.StickTree();

        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Equal(["PATCH_1.BIN", "trojan_5.bin"], plan.Discs[0].SetAside);
        Store().Apply(_w.Root, game, plan);
        Assert.True(File.Exists(Path.Combine(_w.Disc("Jogo"), "trojan_5.bin.antes-da-correcao")));
        Assert.False(File.Exists(Path.Combine(_w.Disc("Jogo"), "trojan_5.bin")));

        Assert.Empty(Store().Undo(_w.Root, game));
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void Only_the_dollar_lines_that_are_missing_enter_and_the_rest_of_the_file_stays()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n$HDTVFIX\nSMOOTH\n$CODECACHE_ADDON_0\n// do pacote\n");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllText(Cheats("Jogo"), "// minha\r\n$SAFEMODE   // sempre\r\n$hdtvfix\r\n");

        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Equal(["$CODECACHE_ADDON_0"], plan.CheatsLines);
        Store().Apply(_w.Root, game, plan);

        Assert.Equal("// minha\r\n$SAFEMODE   // sempre\r\n$hdtvfix\r\n$CODECACHE_ADDON_0\r\n", File.ReadAllText(Cheats("Jogo")));
    }

    [Fact]
    public void Without_a_file_one_is_made_with_only_the_lines_that_count()
    {
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "COMPATIBILITY_0x02\n$COMPATIBILITY_0x04\n");
        var (game, plan) = Ready();
        Assert.Empty(plan.Entering);
        Store().Apply(_w.Root, game, plan);
        Assert.Equal("$SAFEMODE\r\n$COMPATIBILITY_0x04\r\n", File.ReadAllText(Cheats("Jogo")));
    }

    [Fact]
    public void A_pack_that_brings_only_safemode_makes_the_file_as_a_copy_by_hand_would_and_undo_takes_it_away()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\TROJAN_0.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "- *Jogo* {Fix}\r\n\r\n$SAFEMODE\r\nSMOOTH (Opcional)\r\n");
        var (game, plan) = Ready();
        var before = _w.StickTree();

        Assert.Contains("$SAFEMODE", plan.CheatsLines);
        Store().Apply(_w.Root, game, plan);
        Assert.Equal("$SAFEMODE\r\n", File.ReadAllText(Cheats("Jogo")));

        Store().Undo(_w.Root, game);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void Safemode_alone_changes_nothing_in_a_file_that_already_has_it_or_turned_it_off()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\TROJAN_0.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllText(Cheats("Jogo"), "SAFEMODE\r\n// minha nota\r\n");
        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Empty(plan.CheatsLines);
        Store().Apply(_w.Root, game, plan);
        Assert.Equal("SAFEMODE\r\n// minha nota\r\n", File.ReadAllText(Cheats("Jogo")));
    }

    [Fact]
    public void The_sound_mode_of_the_pack_takes_the_place_of_the_one_there_and_the_plan_says_so()
    {
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n$COMPATIBILITY_0x03\n");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllText(Cheats("Jogo"), "$SAFEMODE\r\n$COMPATIBILITY_0x01\r\n");

        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Equal("$COMPATIBILITY_0x01", plan.SoundFrom);
        Assert.Equal("$COMPATIBILITY_0x03", plan.SoundTo);
        Store().Apply(_w.Root, game, plan);

        Assert.Equal("$SAFEMODE\r\n$COMPATIBILITY_0x03\r\n", File.ReadAllText(Cheats("Jogo")));
    }

    [Fact]
    public void Two_sound_modes_on_the_stick_refuse_and_say_to_choose_one()
    {
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$COMPATIBILITY_0x03\n");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllText(Cheats("Jogo"), "$COMPATIBILITY_0x01\r\n$COMPATIBILITY_0x02\r\n");
        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Contains("Configurar", plan.Refused);
        Assert.Throws<StickEditException>(() => Store().Apply(_w.Root, game, plan));
    }

    [Fact]
    public void A_region_cheats_file_counts_only_for_its_region_and_two_that_serve_count_for_none()
    {
        _w.PackFile(@"Jogo\PATCH_1.BIN");
        _w.PackText(@"Jogo\USA Ver CHEATS.TXT", "$SAFEMODE\n$HDTVFIX\n");
        var usa = _w.Game("Jogo", 1, "SLUS_012.34");
        var usaPlan = Store().Plan(_w.Root, usa, _w.Match(usa, "Jogo"));
        Assert.Contains("$HDTVFIX", usaPlan.CheatsLines);

        var eu = usa with { Code = PS2Kit.Core.Games.GameCode.TryParse("SLES_012.34", out var c) ? c : default };
        Assert.Empty(Store().Plan(_w.Root, eu, _w.Match(eu, "Jogo")).CheatsLines);

        _w.PackText(@"Jogo\CHEATS.TXT", "$SMOOTH\n");
        var both = Store().Plan(_w.Root, usa, _w.Match(usa, "Jogo"));
        Assert.Empty(both.CheatsLines);
        Assert.Contains(both.Warnings, w => w.Contains("USA Ver CHEATS.TXT") && w.Contains("CHEATS.TXT,"));
    }

    [Fact]
    public void Several_discs_all_get_the_fix_and_all_come_back()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\TROJAN_1.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n$COMPATIBILITY_0x06\n");
        var game = _w.Game("Jogo", 3, "SLUS_012.34");
        File.WriteAllText(Cheats("D2_Jogo"), "$SAFEMODE\r\n// disco 2\r\n");
        File.WriteAllBytes(Path.Combine(_w.Disc("D3_Jogo"), "PATCH_4.BIN"), [1]);
        var before = _w.StickTree();

        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Equal(["D1_Jogo", "D2_Jogo", "D3_Jogo"], plan.Discs.Select(d => d.Folder));
        Store().Apply(_w.Root, game, plan);
        foreach (var stem in new[] { "D1_Jogo", "D2_Jogo", "D3_Jogo" })
        {
            Assert.True(File.Exists(Path.Combine(_w.Disc(stem), "TROJAN_1.BIN")));
            Assert.Contains("$COMPATIBILITY_0x06", File.ReadAllText(Cheats(stem)));
        }
        Assert.Contains("// disco 2", File.ReadAllText(Cheats("D2_Jogo")));

        Assert.Empty(Store().Undo(_w.Root, game));
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    public static TheoryData<Ps1FixStep, int, int> EverySteps()
    {
        var data = new TheoryData<Ps1FixStep, int, int>();
        foreach (var discs in new[] { 1, 2 })
            foreach (var step in Enum.GetValues<Ps1FixStep>())
                for (var nth = 1; nth <= (step is Ps1FixStep.Cheats or Ps1FixStep.Record ? discs : discs * 2); nth++)
                    data.Add(step, nth, discs);
        return data;
    }

    /// <summary>One disc: PATCH_1 and TROJAN_1 enter, two files are set aside, the CHEATS.TXT changes. Two discs: the same in each.</summary>
    private (InstalledGame Game, Ps1FixPlan Plan, SortedDictionary<string, string> Before) Busy(int discs)
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        _w.PackFile(@"Jogo [SLUS-01234]\TROJAN_1.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n$SMOOTH\n");
        var game = _w.Game("Jogo", discs, "SLUS_012.34");
        foreach (var stem in discs == 1 ? ["Jogo"] : Enumerable.Range(1, discs).Select(n => $"D{n}_Jogo"))
        {
            File.WriteAllBytes(Path.Combine(_w.Disc(stem), "PATCH_1.BIN"), [1, 2]);
            File.WriteAllBytes(Path.Combine(_w.Disc(stem), "TROJAN_9.BIN"), [3, 4]);
            File.WriteAllText(Cheats(stem), "$SAFEMODE\r\n// " + stem + "\r\n");
        }
        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Null(plan.Refused);
        return (game, plan, _w.StickTree());
    }

    [Theory]
    [MemberData(nameof(EverySteps))]
    public void A_failure_at_any_step_brings_everything_back(Ps1FixStep step, int nth, int discs)
    {
        var (game, plan, before) = Busy(discs);
        var seen = 0;
        var store = Store((s, _, _) => { if (s == step && ++seen == nth) throw new IOException("falha de teste"); });

        var e = Assert.Throws<StickEditException>(() => store.Apply(_w.Root, game, plan));

        Assert.Equal(PS2Kit.Core.Texts.Ps1FixStore_FailedText, e.Message);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Theory]
    [MemberData(nameof(EverySteps))]
    public void A_cancel_at_any_step_brings_everything_back(Ps1FixStep step, int nth, int discs)
    {
        var (game, plan, before) = Busy(discs);
        using var cts = new CancellationTokenSource();
        var seen = 0;
        var store = Store((s, _, _) => { if (s == step && ++seen == nth) cts.Cancel(); });

        var e = Assert.Throws<StickEditException>(() => store.Apply(_w.Root, game, plan, cts.Token));

        Assert.Equal(PS2Kit.Core.Texts.Ps1FixStore_CanceledText, e.Message);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Theory]
    [MemberData(nameof(EverySteps))]
    public void After_a_crash_at_any_step_undo_brings_everything_back(Ps1FixStep step, int nth, int discs)
    {
        var (game, plan, before) = Busy(discs);
        var seen = 0;
        var store = Store((s, _, _) => { if (s == step && ++seen == nth) throw new Crash(); });

        Assert.Throws<Crash>(() => store.Apply(_w.Root, game, plan));

        if (Directory.EnumerateFiles(_w.Pops, "correcao-ps2kit.json", SearchOption.AllDirectories).Any())
            Store().Undo(_w.Root, game);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void The_record_is_written_before_the_first_change_on_every_disc()
    {
        var (game, plan, _) = Busy(2);
        var records = new List<bool>();
        var store = Store((s, _, _) =>
        {
            if (s == Ps1FixStep.SetAside && records.Count == 0)
                records.AddRange(new[] { "D1_Jogo", "D2_Jogo" }.Select(d => File.Exists(Path.Combine(_w.Disc(d), "correcao-ps2kit.json"))));
        });
        store.Apply(_w.Root, game, plan);
        Assert.Equal([true, true], records);
    }

    [Fact]
    public void A_copy_that_does_not_read_back_the_same_brings_everything_back()
    {
        var (game, plan, before) = Busy(1);
        var store = Store(readBack: p => p.EndsWith("TROJAN_1.BIN.part") ? [0] : File.ReadAllBytes(p));
        Assert.Throws<StickEditException>(() => store.Apply(_w.Root, game, plan));
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void A_read_only_cheats_file_stops_the_fix_and_everything_comes_back()
    {
        var (game, plan, _) = Busy(1);
        File.SetAttributes(Cheats("Jogo"), FileAttributes.ReadOnly);
        var before = _w.StickTree();
        Assert.Throws<StickEditException>(() => Store().Apply(_w.Root, game, plan));
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void A_read_only_fix_already_there_is_set_aside_and_comes_back_read_only()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        var mine = Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN");
        File.WriteAllBytes(mine, [5]);
        File.SetAttributes(mine, FileAttributes.ReadOnly);
        var before = _w.StickTree();

        Store().Apply(_w.Root, game, Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]")));
        Store().Undo(_w.Root, game);

        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void A_stick_removed_midway_names_what_did_not_come_back_and_undo_works_after()
    {
        var (game, plan, before) = Busy(2);
        var away = _w.Root + "-fora";
        var store = Store((s, d, _) => { if (s == Ps1FixStep.Copy && d == 2) Directory.Move(_w.Root, away); });

        var e = Assert.Throws<StickEditException>(() => store.Apply(_w.Root, game, plan));

        Assert.Contains("Desfazer", e.Message);
        Directory.Move(away, _w.Root);
        Store().Undo(_w.Root, game);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void A_pack_file_changed_after_the_preview_stops_everything()
    {
        var path = _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var (game, plan) = Ready();
        var before = _w.StickTree();
        File.WriteAllBytes(path, Ps1FixWorld.FixBytes("PATCH_1.BIN", 64, 1));

        var e = Assert.Throws<StickEditException>(() => Store().Apply(_w.Root, game, plan));

        Assert.Equal(PS2Kit.Core.Texts.Ps1FixStore_ChangedText, e.Message);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void A_pack_cheats_file_changed_after_the_preview_stops_everything()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var cheats = _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n");
        var (game, plan) = Ready();
        File.WriteAllText(cheats, "$SAFEMODE\n$SMOOTH\n");
        Assert.Equal(PS2Kit.Core.Texts.Ps1FixStore_ChangedText, Assert.Throws<StickEditException>(() => Store().Apply(_w.Root, game, plan)).Message);
    }

    [Fact]
    public void A_stick_changed_after_the_preview_stops_everything()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var (game, plan) = Ready();
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "TROJAN_3.BIN"), [1]);
        var before = _w.StickTree();

        Assert.Equal(PS2Kit.Core.Texts.Ps1FixStore_ChangedText, Assert.Throws<StickEditException>(() => Store().Apply(_w.Root, game, plan)).Message);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void Too_little_space_changes_nothing()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var (game, plan) = Ready();
        var before = _w.StickTree();
        var e = Assert.Throws<StickEditException>(() => Store(free: 1000).Apply(_w.Root, game, plan));
        Assert.Contains("MB", e.Message);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void A_set_aside_name_already_there_without_our_record_refuses()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "PATCH_2.BIN.antes-da-correcao"), [1]);
        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Contains("PATCH_2.BIN.antes-da-correcao", plan.Refused);
        Assert.True(Store().Status(_w.Root, game).ByHand);
    }

    [Fact]
    public void Another_fix_takes_the_place_of_the_one_there_and_undo_still_brings_the_first_state()
    {
        _w.PackFile(@"Jogo [SLUS-01234] A\PATCH_1.BIN");
        _w.PackFile(@"Jogo [SLUS-01234] B\TROJAN_1.BIN");
        _w.PackText(@"Jogo [SLUS-01234] B\CHEATS.TXT", "$SAFEMODE\n$SMOOTH\n");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN"), [4, 4]);
        var before = _w.StickTree();

        Store().Apply(_w.Root, game, Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234] A")));
        var second = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234] B"));
        Assert.Equal("Jogo [SLUS-01234] A", second.Replaces);
        Assert.Equal(["PATCH_1.BIN"], second.Discs[0].SetAside);   // the person's file, back from the first fix
        Store().Apply(_w.Root, game, second);

        Assert.True(File.Exists(Path.Combine(_w.Disc("Jogo"), "TROJAN_1.BIN")));
        Assert.Equal([4, 4], File.ReadAllBytes(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN.antes-da-correcao")));
        Assert.Equal("Jogo [SLUS-01234] B", Store().Status(_w.Root, game).Applied);
        Store().Undo(_w.Root, game);
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void Undo_keeps_what_was_changed_after_and_says_so()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n$SMOOTH\n");
        var (game, plan) = Ready();
        Store().Apply(_w.Root, game, plan);
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN"), Ps1FixWorld.FixBytes("PATCH_1.BIN", 64, 2));
        File.AppendAllText(Cheats("Jogo"), "// mexi\r\n");

        var left = Store().Undo(_w.Root, game);

        Assert.Equal(2, left.Count);
        Assert.Contains(left, l => l.Contains("PATCH_1.BIN"));
        Assert.Contains(left, l => l.Contains("CHEATS.TXT"));
        Assert.True(File.Exists(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN")));
        Assert.False(File.Exists(Path.Combine(_w.Disc("Jogo"), "correcao-ps2kit.json")));
        Assert.Null(Store().Status(_w.Root, game).Applied);
    }

    [Fact]
    public void Undo_without_a_record_says_there_is_nothing_to_undo()
    {
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN"), [1]);
        Assert.Equal(PS2Kit.Core.Texts.Ps1FixStore_NoRecordText, Assert.Throws<StickEditException>(() => Store().Undo(_w.Root, game)).Message);
        Assert.Equal(new Ps1FixStatus(null, true, false), Store().Status(_w.Root, game));
    }

    [Theory]
    [InlineData("""{"versao":1,"correcao":"x","entram":[{"nome":"..\\SLOT0.VMC","sha256":"0000000000000000000000000000000000000000000000000000000000000000"}],"saem":[],"cheatsAntes":null,"cheatsDepois":null}""")]
    [InlineData("""{"versao":1,"correcao":"x","entram":[{"nome":"SLOT0.VMC","sha256":"0000000000000000000000000000000000000000000000000000000000000000"}],"saem":[],"cheatsAntes":null,"cheatsDepois":null}""")]
    [InlineData("""{"versao":1,"correcao":"x","entram":[],"saem":[{"nome":"PATCH_1.BIN","guardadoComo":"..\\..\\Jogo.VCD"}],"cheatsAntes":null,"cheatsDepois":null}""")]
    [InlineData("""{"versao":1,"correcao":"x","entram":[{"nome":"PATCH_1.BIN","sha256":"curto"}],"saem":[],"cheatsAntes":null,"cheatsDepois":null}""")]
    [InlineData("""{"versao":2,"correcao":"x","entram":[],"saem":[],"cheatsAntes":null,"cheatsDepois":null}""")]
    [InlineData("""não é json""")]
    public void A_record_not_in_our_form_is_never_followed(string json)
    {
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        File.WriteAllText(Path.Combine(_w.Disc("Jogo"), "correcao-ps2kit.json"), json);
        var before = _w.StickTree();

        var e = Assert.Throws<StickEditException>(() => Store().Undo(_w.Root, game));

        Assert.Contains("correcao-ps2kit.json", e.Message);
        Ps1FixWorld.SameTree(before, _w.StickTree());
        Assert.True(Store().Status(_w.Root, game).BrokenRecord);
    }

    [Fact]
    public void The_image_and_the_memory_card_are_never_opened()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n$SMOOTH\n");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        using var vcd = new FileStream(Path.Combine(_w.Pops, "Jogo.VCD"), FileMode.Open, FileAccess.Read, FileShare.None);
        using var vmc = new FileStream(Path.Combine(_w.Disc("Jogo"), "SLOT0.VMC"), FileMode.Open, FileAccess.Read, FileShare.None);

        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Store().Status(_w.Root, game);
        Store().Apply(_w.Root, game, plan);
        Store().Undo(_w.Root, game);
    }

    [Fact]
    public void A_refused_folder_cannot_be_applied()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN", Ps1FixWorld.FixBytes("PATCH_2.BIN"));
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.NotNull(plan.Refused);
        Assert.Throws<StickEditException>(() => Store().Apply(_w.Root, game, plan));
    }

    [Fact]
    public void Files_numbered_2_or_3_warn_to_keep_a_copy_of_the_memory_cards()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\TROJAN_2.BIN");
        var (_, plan) = Ready();
        Assert.Contains(PS2Kit.Core.Texts.Ps1FixPlan_SpeedText, plan.Warnings);
    }

    [Fact]
    public void A_missing_disc_folder_is_made_and_goes_again_on_undo()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        Directory.Delete(_w.Disc("Jogo"), true);
        var before = _w.StickTree();

        Store().Apply(_w.Root, game, Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]")));
        Assert.True(File.Exists(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN")));
        Store().Undo(_w.Root, game);

        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void A_disc_folder_that_is_a_link_refuses()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        Directory.Delete(_w.Disc("Jogo"), true);
        var elsewhere = Path.Combine(_w.Temp, "outra");
        Directory.CreateDirectory(elsewhere);
        Assert.True(Ps1FixWorld.Junction(_w.Disc("Jogo"), elsewhere));
        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Contains("atalho", plan.Refused);
    }

    // ---- after the review of 17/12/2026 ----

    [Fact]
    public void Replacing_a_fix_whose_cheats_changed_after_it_refuses_before_touching_anything()
    {
        _w.PackFile(@"A [SLUS-01234]\PATCH_1.BIN");
        _w.PackText(@"A [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n$CODECACHE_ADDON_0\n");
        _w.PackFile(@"B [SLUS-01234]\TROJAN_0.BIN");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        Store().Apply(_w.Root, game, Store().Plan(_w.Root, game, _w.Match(game, "A [SLUS-01234]")));
        File.AppendAllText(Cheats("Jogo"), "$HDTVFIX\r\n");   // the person changed it in Configurar…
        var before = _w.StickTree();

        var plan = Store().Plan(_w.Root, game, _w.Match(game, "B [SLUS-01234]"));

        Assert.Contains("Desfazer correção", plan.Refused);
        Assert.Throws<StickEditException>(() => Store().Apply(_w.Root, game, plan));
        Ps1FixWorld.SameTree(before, _w.StickTree());
        Assert.Equal("A [SLUS-01234]", Store().Status(_w.Root, game).Applied);
    }

    [Fact]
    public void Undo_names_our_file_that_stays_when_the_copy_of_the_persons_file_is_gone()
    {
        _w.PackFile(@"Jogo [SLUS-01234]\PATCH_1.BIN");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        Directory.CreateDirectory(_w.Disc("Jogo"));
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN"), Ps1FixWorld.FixBytes("PATCH_1", 64, 1));
        Store().Apply(_w.Root, game, Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]")));
        File.Delete(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN.antes-da-correcao"));

        var left = Store().Undo(_w.Root, game);

        Assert.Contains("PATCH_1.BIN", Assert.Single(left));
        Assert.True(File.Exists(Path.Combine(_w.Disc("Jogo"), "PATCH_1.BIN")));
    }

    [Fact]
    public void A_very_long_fix_name_still_makes_a_record_that_can_be_undone()
    {
        var deep = string.Join('\\', Enumerable.Repeat(new string('n', 120), 5)) + " [SLUS-01234]";
        var file = Path.Combine(_w.Pack, deep, "PATCH_1.BIN");
        try { _w.PackFile(deep + @"\PATCH_1.BIN"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }   // no long paths on this machine
        if (!File.Exists(file)) return;
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        var before = _w.StickTree();
        var pack = new Ps1FixPackReader().Read(_w.Pack);
        var match = Ps1FixMatcher.Match(pack, game.Code, "Jogo", Ps1FixTable.Empty).All.First(m => m.Folder.Files.Count > 0);

        Store().Apply(_w.Root, game, Store().Plan(_w.Root, game, match));
        Assert.NotNull(Store().Status(_w.Root, game).Applied);
        Assert.Empty(Store().Undo(_w.Root, game));
        Ps1FixWorld.SameTree(before, _w.StickTree());
    }

    [Fact]
    public void A_fix_with_only_cheats_lines_leaves_the_fix_files_of_the_person_where_they_are()
    {
        _w.PackText(@"Jogo [SLUS-01234]\CHEATS.TXT", "$SAFEMODE\n$COMPATIBILITY_0x04\n");
        var game = _w.Game("Jogo", 1, "SLUS_012.34");
        Directory.CreateDirectory(_w.Disc("Jogo"));
        File.WriteAllBytes(Path.Combine(_w.Disc("Jogo"), "TROJAN_0.BIN"), Ps1FixWorld.FixBytes("TROJAN_0", 200, 3));

        var plan = Store().Plan(_w.Root, game, _w.Match(game, "Jogo [SLUS-01234]"));
        Assert.Null(plan.Refused);
        Assert.Empty(plan.Discs[0].SetAside);
        Store().Apply(_w.Root, game, plan);
        Assert.True(File.Exists(Path.Combine(_w.Disc("Jogo"), "TROJAN_0.BIN")));
    }
}
