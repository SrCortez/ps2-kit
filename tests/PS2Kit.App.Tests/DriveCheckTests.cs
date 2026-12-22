using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Check;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.App.Tests;

/// <summary>"Verificar pendrive…" of the Games screen. The check and the fix are fakes: no drive or folder is touched.</summary>
public sealed class DriveCheckTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-check-tests-" + Guid.NewGuid().ToString("N"));

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeDialogs _dialogs = new();

    private static CheckIssue Issue(CheckSeverity s, CheckFix? fix = null) =>
        new(s, CheckArea.Games, "Título", "Explicação", Path.Combine(Root, "CD", "a.iso"), fix);

    private static readonly CheckFix Move = new(FixKind.MoveFile, Path.Combine(Root, "DVD", "a.iso"), Path.Combine(Root, "CD", "a.iso"), "Mover \"a.iso\" para CD");

    private async Task<GamesViewModel> WithDrive()
    {
        var target = new DriveTarget(Root, TargetFileSystem.Fat32, 1_000_000);
        var drives = new FakeDriveService();
        drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, new FakeArtService(), drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    [Fact]
    public async Task Opens_the_window_with_the_findings_worst_first_and_changes_nothing()
    {
        var vm = await WithDrive();
        var applied = 0;
        vm.DriveCheck = r => new CheckReport(r, [Issue(CheckSeverity.Problem, Move), Issue(CheckSeverity.Tip)], 3);
        vm.DriveCheckFix = (_, _) => applied++;

        await vm.CheckDriveCommand.ExecuteAsync(null);

        var w = Assert.Single(_dialogs.DriveChecks);
        Assert.Equal(2, w.Rows.Count);
        Assert.True(w.Rows[0].HasFix);
        Assert.False(w.Rows[1].HasFix);
        Assert.Equal(Path.Combine("CD", "a.iso"), w.Rows[0].WhereText);
        Assert.Contains("1 problema", w.SummaryText);
        Assert.Equal(0, applied);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Fix_asks_first_and_does_nothing_when_refused()
    {
        var w = new DriveCheckViewModel(Root, r => new CheckReport(r, [Issue(CheckSeverity.Warning, Move)], 1), (_, _) => throw new Xunit.Sdk.XunitException("não devia corrigir"), _dialogs.Confirm);
        await w.RecheckAsync();
        _dialogs.Answers.Enqueue(false);

        await w.FixAsync(w.Rows[0]);

        Assert.Contains("Mover", Assert.Single(_dialogs.Questions));
        Assert.False(w.FixedAny);
    }

    [Fact]
    public async Task Fix_applies_rechecks_and_the_screen_reads_the_drive_again()
    {
        var vm = await WithDrive();
        var fixedNow = false;
        CheckFix? got = null;
        vm.DriveCheck = r => new CheckReport(r, fixedNow ? [] : [Issue(CheckSeverity.Warning, Move)], 1);
        vm.DriveCheckFix = (_, f) => { got = f; fixedNow = true; };
        _dialogs.Answers.Enqueue(true);
        _dialogs.OnDriveCheck = w => w.RecheckAsync().ContinueWith(_ => w.FixAsync(w.Rows[0])).Unwrap().GetAwaiter().GetResult();

        await vm.CheckDriveCommand.ExecuteAsync(null);

        var w = Assert.Single(_dialogs.DriveChecks);
        Assert.Same(Move, got);
        Assert.True(w.FixedAny);
        Assert.Empty(w.Rows);
        Assert.Contains("Tudo certo", w.SummaryText);
        Assert.Equal(Strings.Check_Fixed, vm.StatusMessage);
    }

    [Fact]
    public async Task Converting_art_asks_with_its_own_words_and_a_partial_result_still_reads_the_drive_again()
    {
        var convert = new CheckFix(FixKind.ConvertArt, Path.Combine(Root, "ART"), Path.Combine(Root, "ARTES-ORIGINAIS", "2026-12-13"), "Converter 2 artes", []);
        var w = new DriveCheckViewModel(Root, r => new CheckReport(r, [Issue(CheckSeverity.Warning, convert)], 1),
            (_, _) => throw new CheckFixException("Converti 1 de 2 artes."), _dialogs.Confirm);
        await w.RecheckAsync();
        _dialogs.Answers.Enqueue(true);

        await w.FixAsync(w.Rows[0]);

        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains("Converter 2 artes", question);
        Assert.Contains("original", question);
        Assert.DoesNotContain("sobrescrito", question);
        Assert.True(w.FixResultIsError);
        Assert.True(w.FixedAny);
    }

    [Fact]
    public async Task Fix_error_is_shown_in_the_window()
    {
        var w = new DriveCheckViewModel(Root, r => new CheckReport(r, [Issue(CheckSeverity.Warning, Move)], 1),
            (_, _) => throw new CheckFixException("Já existe \"CD\\a.iso\"."), _dialogs.Confirm);
        await w.RecheckAsync();
        _dialogs.Answers.Enqueue(true);

        await w.FixAsync(w.Rows[0]);

        Assert.True(w.FixResultIsError);
        Assert.Contains("Já existe", w.FixResult);
        Assert.False(w.FixedAny);
        Assert.Single(w.Rows);
    }

    [Fact]
    public async Task Read_error_becomes_the_summary()
    {
        var w = new DriveCheckViewModel(Root, _ => throw new IOException("sumiu"), (_, _) => { }, _ => true);
        await w.RecheckAsync();
        Assert.Empty(w.Rows);
        Assert.Contains("Não consegui ler o pendrive", w.SummaryText);
        Assert.False(w.IsRunning);
    }

    private static readonly CheckFix RepairList = new(FixKind.RepairUl, null, Path.Combine(Root, "ul.cfg"), "Consertar a lista de jogos em partes");

    private static UlRepairPlan LoosePlan(string root)
    {
        var code = new GameCode("SLUS_212.32");
        var entry = new UlEntry("Tekken 5", code, 1, DiscMedia.DVD);
        Assert.True(UlCfgFile.TryParsePartName(entry.PartFileName(0), out var crc, out _, out _));
        var set = new UlPartSet(crc, code, [new UlPart(0, Path.Combine(root, entry.PartFileName(0)), 1000)]);
        var ins = new UlSetInspection(set, UlSetProblem.None, null, code, DiscMedia.DVD);
        var row = new UlRepairRow(UlFixKind.Add, "Tekken 5", code, ins, null, new UlName("Tekken 5", true), null, null, true, null);
        return new UlRepairPlan(root, null, [], 0, [set], [row], false);
    }

    [Fact]
    public async Task Fix_of_the_list_opens_the_repair_and_not_the_simple_question()
    {
        var vm = await WithDrive();
        var applied = 0;
        var repaired = false;
        vm.DriveCheck = r => new CheckReport(r, repaired ? [] : [Issue(CheckSeverity.Problem, RepairList)], 1);
        vm.DriveCheckFix = (_, _) => applied++;
        _backend.UlPlan = LoosePlan;
        _dialogs.OnUlRepair = _ => { repaired = true; return true; };
        _dialogs.OnDriveCheck = w => w.RecheckAsync().ContinueWith(_ => w.FixAsync(w.Rows[0])).Unwrap().GetAwaiter().GetResult();

        await vm.CheckDriveCommand.ExecuteAsync(null);

        var w = Assert.Single(_dialogs.DriveChecks);
        Assert.Empty(_dialogs.Questions);
        Assert.Single(_dialogs.UlRepairWindows);
        Assert.Single(_backend.UlRepairs);
        Assert.Equal(0, applied);
        Assert.True(w.FixedAny);
        Assert.False(w.FixResultIsError);
        Assert.StartsWith("Lista gravada: 1 jogo(s) em partes.", w.FixResult);
        Assert.Empty(w.Rows);   // checked again
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Cancelled_repair_changes_nothing_in_the_window()
    {
        var vm = await WithDrive();
        vm.DriveCheck = r => new CheckReport(r, [Issue(CheckSeverity.Problem, RepairList)], 1);
        _backend.UlPlan = LoosePlan;
        _dialogs.OnDriveCheck = w => w.RecheckAsync().ContinueWith(_ => w.FixAsync(w.Rows[0])).Unwrap().GetAwaiter().GetResult();

        await vm.CheckDriveCommand.ExecuteAsync(null);

        var w = Assert.Single(_dialogs.DriveChecks);
        Assert.Single(_dialogs.UlRepairWindows);
        Assert.Empty(_backend.UlRepairs);
        Assert.False(w.FixedAny);
        Assert.Equal("", w.FixResult);
    }

    [Fact]
    public async Task Undo_button_shows_only_with_a_kept_list_and_asks_first()
    {
        var vm = await WithDrive();
        vm.DriveCheck = r => new CheckReport(r, [], 1);
        var states = new List<bool>();
        _dialogs.OnDriveCheck = w =>
        {
            w.RecheckAsync().GetAwaiter().GetResult();
            states.Add(w.HasUlUndo);
            _backend.UlUndo = new UlUndoInfo(Path.Combine(Root, "PS2KIT", "ul", "20261217-101500"), new DateTime(2026, 12, 17, 10, 15, 0), false);
            w.RecheckAsync().GetAwaiter().GetResult();
            states.Add(w.HasUlUndo);
            states.Add(w.UndoUlCommand.CanExecute(null));

            _dialogs.Answers.Enqueue(false);
            w.UndoUlCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            states.Add(_backend.UlUndos.Count == 0);

            _dialogs.Answers.Enqueue(true);
            w.UndoUlCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        };

        await vm.CheckDriveCommand.ExecuteAsync(null);

        Assert.Equal([false, true, true, true], states);
        Assert.Equal(2, _dialogs.Questions.Count);
        Assert.Equal("Devolver a lista como estava em 17/12/2026 às 10:15? As partes que foram renomeadas voltam ao nome antigo. Nenhum jogo é apagado.",
            _dialogs.Questions[0]);
        Assert.Single(_backend.UlUndos);
        var w = Assert.Single(_dialogs.DriveChecks);
        Assert.Equal("A lista de jogos em partes voltou a ser como era em 17/12/2026 às 10:15.", w.FixResult);
        Assert.False(w.HasUlUndo);   // checked again: nothing more to give back
        Assert.True(w.FixedAny);
        Assert.Equal("O pendrive foi corrigido e a lista foi lida de novo.", vm.StatusMessage);
    }

    [Fact]
    public async Task Refused_undo_is_shown_in_the_window()
    {
        var vm = await WithDrive();
        vm.DriveCheck = r => new CheckReport(r, [], 1);
        _backend.UlUndo = new UlUndoInfo(Path.Combine(Root, "PS2KIT", "ul", "20261217-101500"), new DateTime(2026, 12, 17, 10, 15, 0), false);
        _backend.UlUndoError = new StickEditException("A lista mudou depois do conserto. A cópia antiga está em PS2KIT\\ul\\20261217-101500.");
        _dialogs.Answers.Enqueue(true);
        _dialogs.OnDriveCheck = w =>
        {
            w.RecheckAsync().GetAwaiter().GetResult();
            w.UndoUlCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        };

        await vm.CheckDriveCommand.ExecuteAsync(null);

        var w = Assert.Single(_dialogs.DriveChecks);
        Assert.True(w.FixResultIsError);
        Assert.StartsWith("A lista mudou depois do conserto.", w.FixResult);
        Assert.True(w.HasUlUndo);
    }

    [Fact]
    public async Task Undo_that_kept_the_list_says_so()
    {
        var vm = await WithDrive();
        vm.DriveCheck = r => new CheckReport(r, [], 1);
        _backend.UlUndo = new UlUndoInfo(Path.Combine(Root, "PS2KIT", "ul", "20261217-101500"), new DateTime(2026, 12, 17, 10, 15, 0), true);
        _backend.UlUndoResult = new UlUndoResult(true, UlRepairUndo.CfgKeptText);
        _dialogs.Answers.Enqueue(true);
        _dialogs.OnDriveCheck = w =>
        {
            w.RecheckAsync().GetAwaiter().GetResult();
            w.UndoUlCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        };

        await vm.CheckDriveCommand.ExecuteAsync(null);

        var w = Assert.Single(_dialogs.DriveChecks);
        Assert.False(w.FixResultIsError);
        Assert.Equal(UlRepairUndo.CfgKeptText, w.FixResult);
    }

    [Fact]
    public async Task Window_without_the_repair_hooks_shows_no_undo()
    {
        var w = new DriveCheckViewModel(Root, r => new CheckReport(r, [], 1), (_, _) => { }, _ => true)
        {
            FindUlUndo = () => new UlUndoInfo(Root, DateTime.Now, false),
        };
        await w.RecheckAsync();
        Assert.False(w.HasUlUndo);
        Assert.False(w.UndoUlCommand.CanExecute(null));
    }

    [Fact]
    public void Summary_says_the_count_is_of_PS2_games()
    {
        // The check counts only PS2 games; PS1 games in POPS are not counted (seen on a real stick, 18/12/2026).
        var issue = new CheckIssue(CheckSeverity.Tip, CheckArea.FileSystem, "T", "E");
        Assert.Contains("7 jogo(s) de PS2 conferido(s)", DriveCheckViewModel.Summary(new CheckReport(Root, [issue], 7)));
        Assert.Contains("2 jogos de PS2 conferidos", DriveCheckViewModel.Summary(new CheckReport(Root, [], 2)));
        Assert.Contains("1 jogo de PS2 conferido", DriveCheckViewModel.Summary(new CheckReport(Root, [], 1)));
    }
}
