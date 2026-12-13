using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Check;
using PS2Kit.Core.Copy;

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
}
