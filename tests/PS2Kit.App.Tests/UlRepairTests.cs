using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.App.Tests;

/// <summary>"Recuperar jogos…" and its window. The backend and the windows are fakes; the window model runs the real simulation.</summary>
public sealed class UlRepairTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-ulfix-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly GameCode Tekken = new("SLUS_212.32");
    private static readonly GameCode Other = new("SLES_500.01");

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeDialogs _dialogs = new();

    private async Task<GamesViewModel> WithDrive()
    {
        var target = new DriveTarget(Root, TargetFileSystem.Fat32, 1_000_000);
        var drives = new FakeDriveService();
        drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, new FakeArtService(), drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    /// <summary>A loose set of parts whose names were written for <paramref name="name"/>, as the repair finds it.</summary>
    private static UlSetInspection Set(string name, GameCode code, int parts = 2, DiscMedia media = DiscMedia.DVD)
    {
        var entry = new UlEntry(name, code, (byte)parts, media);
        Assert.True(UlCfgFile.TryParsePartName(entry.PartFileName(0), out var crc, out _, out _));
        var list = Enumerable.Range(0, parts).Select(i => new UlPart(i, Path.Combine(Root, entry.PartFileName(i)), 1L << 30)).ToList();
        return new UlSetInspection(new UlPartSet(crc, code, list), UlSetProblem.None, null, code, media);
    }

    private static UlRepairRow Add(string partsName, string suggestion, bool matches) =>
        new(UlFixKind.Add, partsName, Tekken, Set(partsName, Tekken), null, new UlName(suggestion, matches), null, null, true, null);

    private static UlRepairRow Locked(string why) =>
        new(UlFixKind.None, Other.Value, Other, Set("Outro", Other), null, null, null, null, false, why);

    private static UlRepairPlan Plan(params UlRepairRow[] rows) =>
        new(Root, null, [], 0, rows.Select(r => r.Set).OfType<UlSetInspection>().Select(s => s.Set).ToList(), rows, false);

    private void PartsOutOfTheList(bool listLost = false)
    {
        _backend.OrphanParts.Add(Path.Combine(Root, "ul.0A1B2C3D.SLUS_212.32.00"));
        _backend.UlListLost = listLost;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Banner_offers_recover_before_delete(bool listLost)
    {
        PartsOutOfTheList(listLost);
        var vm = await WithDrive();

        Assert.Contains("Recuperar jogos", vm.OrphanPartsMessage);
        Assert.DoesNotContain("apague", vm.OrphanPartsMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(vm.RepairUlCommand.CanExecute(null));
        Assert.Equal(!listLost, vm.DeleteOrphanPartsCommand.CanExecute(null));
    }

    [Fact]
    public async Task Without_parts_out_of_the_list_there_is_nothing_to_recover()
    {
        var vm = await WithDrive();
        Assert.Null(vm.OrphanPartsMessage);
        Assert.False(vm.RepairUlCommand.CanExecute(null));
    }

    [Fact]
    public async Task Delete_question_warns_that_there_is_no_way_back()
    {
        PartsOutOfTheList();
        var vm = await WithDrive();
        _dialogs.Answers.Enqueue(false);

        await vm.DeleteOrphanPartsCommand.ExecuteAsync(null);

        var q = Assert.Single(_dialogs.Questions);
        Assert.Contains("não tem volta", q);
        Assert.Contains("Recuperar jogos", q);
        Assert.Empty(_backend.OrphanDeletes);
    }

    [Fact]
    public async Task Recover_examines_shows_and_writes_the_choices()
    {
        PartsOutOfTheList();
        var vm = await WithDrive();
        _backend.UlPlan = _ => Plan(Add("Tekken 5", "Tekken 5", true));
        _dialogs.OnUlRepair = _ => true;

        await vm.RepairUlCommand.ExecuteAsync(null);

        var window = Assert.Single(_dialogs.UlRepairWindows);
        Assert.Single(window.Rows);
        var (_, choices) = Assert.Single(_backend.UlRepairs);
        var c = Assert.Single(choices);
        Assert.Equal(UlFixKind.Add, c.Row.Kind);
        Assert.Equal("Tekken 5", c.TypedName);
        Assert.False(vm.StatusIsError);
        Assert.StartsWith("Lista gravada: 1 jogo(s) em partes.", vm.StatusMessage);
        Assert.Null(vm.OrphanPartsMessage);   // the drive was read again
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Cancel_writes_nothing()
    {
        PartsOutOfTheList();
        var vm = await WithDrive();
        _backend.UlPlan = _ => Plan(Add("Tekken 5", "Tekken 5", true));

        await vm.RepairUlCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.UlRepairWindows);
        Assert.Empty(_backend.UlRepairs);
        Assert.NotNull(vm.OrphanPartsMessage);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Nothing_to_repair_is_a_status_and_opens_no_window()
    {
        PartsOutOfTheList();
        var vm = await WithDrive();
        _backend.UlPlan = _ => Plan(Locked("Falta a parte 2."));

        await vm.RepairUlCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.UlRepairWindows);
        Assert.Equal("A lista já confere com as partes que estão no pendrive.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public async Task Interrupted_repair_only_tells_to_undo()
    {
        PartsOutOfTheList();
        var vm = await WithDrive();
        _backend.UlPlan = _ => Plan(Add("Tekken 5", "Tekken 5", true)) with { Interrupted = true };

        await vm.RepairUlCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.UlRepairWindows);
        Assert.Equal(UlRepair.InterruptedText, vm.StatusMessage);
        Assert.Contains("Devolver o ul.cfg antigo", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Refusal_is_shown_and_the_screen_is_free_again()
    {
        PartsOutOfTheList();
        var vm = await WithDrive();
        _backend.UlPlan = _ => Plan(Add("Tekken 5", "Tekken 5", true));
        _backend.UlRepairError = new StickEditException(UlRepair.ChangedText);
        _dialogs.OnUlRepair = _ => true;

        await vm.RepairUlCommand.ExecuteAsync(null);

        Assert.Equal(UlRepair.ChangedText, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
        Assert.True(vm.RepairUlCommand.CanExecute(null));
    }

    [Fact]
    public async Task Unreadable_list_is_said_and_no_window_opens()
    {
        PartsOutOfTheList();
        var vm = await WithDrive();
        _backend.UlExamineError = new StickEditException(UlRepair.CfgUnreadableText);

        await vm.RepairUlCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.UlRepairWindows);
        Assert.Equal(UlRepair.CfgUnreadableText, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Title_base_offline_still_examines()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ps2kit-ulfix-backend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var titles = new SharedTitles(_ => throw new System.Net.Http.HttpRequestException("sem internet"), () => DateTimeOffset.UtcNow);
            var backend = new GamesBackend(titles, null!, null!, null!);

            var plan = await backend.ExamineUlAsync(dir, CancellationToken.None);

            Assert.Equal(dir, plan.Root);
            Assert.False(plan.HasWork);
            Assert.Null(backend.LatestUlRepair(dir));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Lines_follow_boxes_and_typed_names()
    {
        var w = new UlRepairViewModel(Plan(Add("Tekken 5", "Tekken 5", true)));
        var line = Assert.Single(w.Rows);

        Assert.True(line.Checked);
        Assert.True(line.CanEditName);
        Assert.Equal("Entra na lista. O nome confere com as partes.", line.ActionText);
        Assert.Equal("Entram: 1 · Corrigidos: 0 · Saem: 0 · Sem mudança: 0 · Arquivos renomeados: 0.", w.SummaryText);
        Assert.Equal(["Tekken 5 · SLUS_212.32 · 2 partes · DVD"], w.PreviewLines);
        Assert.Equal("2,0 GB em 2 partes, DVD", line.SizeText);
        Assert.True(w.CanConfirm);

        line.NameText = "Tekken Cinco";
        Assert.StartsWith("Entra na lista. O nome original não foi encontrado: as 2 partes serão renomeadas", line.ActionText);
        Assert.EndsWith("Arquivos renomeados: 2.", w.SummaryText);
        Assert.Equal(["Tekken Cinco · SLUS_212.32 · 2 partes · DVD"], w.PreviewLines);
        Assert.Equal("Tekken Cinco", Assert.Single(w.Choices).TypedName);

        line.NameText = "Tekken 5";
        Assert.Equal("Entra na lista. O nome confere com as partes.", line.ActionText);

        line.Checked = false;
        Assert.Empty(w.Choices);
        Assert.Empty(w.PreviewLines);
        Assert.StartsWith("Entram: 0", w.SummaryText);
        Assert.False(w.CanConfirm);
        Assert.Null(w.RefusalText);
    }

    [Fact]
    public void Blocked_line_is_unchecked_and_locked()
    {
        var w = new UlRepairViewModel(Plan(Add("Tekken 5", "Tekken 5", true), Locked("Falta a parte 2. Adicione o jogo de novo.")));
        var locked = w.Rows[1];

        Assert.False(locked.CanCheck);
        Assert.False(locked.Checked);
        Assert.False(locked.CanEditName);
        Assert.Equal("Falta a parte 2. Adicione o jogo de novo.", locked.ActionText);

        locked.Checked = true;
        locked.NameText = "Outro nome";
        Assert.False(locked.Checked);
        Assert.Equal(Other.Value, locked.NameText);
        Assert.Single(w.Choices);
    }

    [Fact]
    public void Refused_name_turns_confirm_off()
    {
        var w = new UlRepairViewModel(Plan(Add("Tekken 5", "Tekken 5", true)));
        var line = w.Rows[0];

        line.NameText = "   ";

        Assert.False(w.CanConfirm);
        Assert.Equal(UlRepair.NameEmptyText, w.RefusalText);
        Assert.True(line.IsRefused);
        Assert.Equal(UlRepair.NameEmptyText, line.ActionText);

        line.NameText = "Tekken 5";
        Assert.True(w.CanConfirm);
        Assert.False(line.IsRefused);
    }

    [Fact]
    public void Record_fixes_say_what_changes_and_the_cd_tip_comes_unchecked()
    {
        var record = new UlRawRecord(0, new UlEntry("Tekken 5", Tekken, 3, DiscMedia.CD).ToBytes());
        var set = Set("Tekken 5", Tekken, 2, DiscMedia.DVD);
        var count = new UlRepairRow(UlFixKind.FixRecord, "Tekken 5", Tekken, set, 0, null, 2, DiscMedia.DVD, true, null);
        var w = new UlRepairViewModel(new UlRepairPlan(Root, record.Bytes, [record], 0, [set.Set], [count], false));
        Assert.Equal("Corrige a quantidade de partes de 3 para 2. Corrige a mídia de CD para DVD.", w.Rows[0].ActionText);
        Assert.StartsWith("Entram: 0 · Corrigidos: 1", w.SummaryText);

        var dvd = new UlRawRecord(0, new UlEntry("Tekken 5", Tekken, 2, DiscMedia.DVD).ToBytes());
        var small = Set("Tekken 5", Tekken, 2, DiscMedia.CD);
        var tip = new UlRepairRow(UlFixKind.FixRecord, "Tekken 5", Tekken, small, 0, null, null, DiscMedia.CD, false, null);
        var w2 = new UlRepairViewModel(new UlRepairPlan(Root, dvd.Bytes, [dvd], 0, [small.Set], [tip], false));
        Assert.False(w2.Rows[0].Checked);
        Assert.Contains("Só marque se tiver certeza", w2.Rows[0].ActionText);
        Assert.False(w2.CanConfirm);
        w2.Rows[0].Checked = true;
        Assert.True(w2.CanConfirm);
        Assert.Equal(["Tekken 5 · SLUS_212.32 · 2 partes · CD"], w2.PreviewLines);
    }

    [Fact]
    public void Loose_bytes_alone_can_be_written()
    {
        var record = new UlRawRecord(0, new UlEntry("Tekken 5", Tekken, 2, DiscMedia.DVD).ToBytes());
        var w = new UlRepairViewModel(new UlRepairPlan(Root, [.. record.Bytes, 1, 2, 3], [record], 3, [], [], false));

        Assert.True(w.HasTrailing);
        Assert.Contains("3 byte(s)", w.TrailingText);
        Assert.True(w.CanConfirm);
        Assert.Empty(w.Choices);
        Assert.StartsWith("Entram: 0 · Corrigidos: 0 · Saem: 0 · Sem mudança: 1", w.SummaryText);
    }

    [Fact]
    public async Task Delete_question_counts_only_what_will_be_deleted_and_says_whole_games_stay()
    {
        var gt4 = Path.Combine(Root, "ul.0A1B2C3D.SLES_500.01.00");
        var ffx = new[] { Path.Combine(Root, "ul.11111111.SLUS_203.12.00"), Path.Combine(Root, "ul.11111111.SLUS_203.12.02") };
        _backend.OrphanParts.AddRange([gt4, .. ffx]);
        _backend.OrphanPlan = new UlOrphanPlan(ffx, ["SLES_500.01"], [], false);
        var vm = await WithDrive();
        _dialogs.Answers.Enqueue(false);

        await vm.DeleteOrphanPartsCommand.ExecuteAsync(null);

        var q = Assert.Single(_dialogs.Questions);
        Assert.StartsWith("Apagar 2 arquivo(s)", q);
        Assert.Contains("SLUS_203.12 (2 arquivos)", q);
        Assert.DoesNotContain("SLES_500.01 (", q);
        Assert.Contains("SLES_500.01", q);
        Assert.Contains("Ficam no pendrive", q);
    }

    [Fact]
    public async Task Only_whole_games_out_of_the_list_means_nothing_to_delete()
    {
        PartsOutOfTheList();
        _backend.OrphanPlan = new UlOrphanPlan([], ["SLUS_212.32"], [], false);
        var vm = await WithDrive();

        await vm.DeleteOrphanPartsCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_backend.OrphanDeletes);
        Assert.Contains("Recuperar jogos", vm.StatusMessage);
        Assert.Contains("SLUS_212.32", vm.StatusMessage);
    }

    [Fact]
    public async Task Interrupted_repair_hides_delete_and_points_to_undo()
    {
        PartsOutOfTheList();
        _backend.UlRepairInterrupted = true;
        var vm = await WithDrive();

        Assert.Contains("Devolver o ul.cfg antigo", vm.OrphanPartsMessage);
        Assert.DoesNotContain("Apagar sobras", vm.OrphanPartsMessage);
        Assert.False(vm.CanOfferOrphanDelete);
        Assert.False(vm.DeleteOrphanPartsCommand.CanExecute(null));
    }
}
