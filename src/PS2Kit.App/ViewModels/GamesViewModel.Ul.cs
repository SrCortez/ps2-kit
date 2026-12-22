using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Ul;

namespace PS2Kit.App.ViewModels;

/// <summary>"Recuperar jogos…": rebuilds ul.cfg from the parts on the drive, through the repair window (the simulation).</summary>
public sealed partial class GamesViewModel
{
    private bool CanRepairUl() => CanUseDrive() && _orphanParts.Count > 0 && !IsNetworkLibrary;

    /// <summary>The button of the yellow notice of parts out of the list.</summary>
    [RelayCommand(CanExecute = nameof(CanRepairUl))]
    private async Task RepairUlAsync()
    {
        if (Target is not { } t) return;
        IsPanelBusy = true;
        try
        {
            var outcome = await RunUlRepairAsync(t);
            if (outcome is null) return;
            var reread = !outcome.Changed || await RescanAsync();
            SetStatusAfter(reread, outcome.Text, outcome.IsError);
        }
        finally
        {
            IsPanelBusy = false;
        }
        RevalidateAll();
    }

    /// <summary>
    /// Reads the split games, shows the repair window and writes what was chosen. Shared by the notice of the screen and by
    /// "Corrigir" of "Verificar pendrive" (the caller holds <see cref="IsPanelBusy"/>). Null when the window was cancelled.
    /// </summary>
    private async Task<FixOutcome?> RunUlRepairAsync(DriveTarget t)
    {
        UlRepairPlan plan;
        try
        {
            plan = await UseDriveAsync(() => _backend.ExamineUlAsync(t.Root, CancellationToken.None));
        }
        catch (StickEditException e)
        {
            return new FixOutcome(ErrorReporter.DoText(e), IsError: true, Changed: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new FixOutcome(ErrorReporter.Banner(e, Strings.UlFix_ReadFailed), IsError: true, Changed: false);
        }

        if (plan.Interrupted) return new FixOutcome(UlRepair.InterruptedText, IsError: true, Changed: false);
        if (!plan.HasWork) return new FixOutcome(Strings.UlFix_NothingToDo, IsError: false, Changed: false);

        var window = new UlRepairViewModel(plan);
        if (!_dialogs.PickUlRepair(window) || !window.CanConfirm) return null;
        var choices = window.Choices;

        try
        {
            var result = await UseDriveAsync(() => _backend.RepairUlAsync(plan, choices, CancellationToken.None));
            return new FixOutcome(string.Format(Format.Culture, Strings.UlFix_Done, result.GamesInList), IsError: false, Changed: true);
        }
        // A failure may have stopped in the middle: the drive is read again in every case.
        catch (StickEditException e)
        {
            return new FixOutcome(ErrorReporter.DoText(e), IsError: true, Changed: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new FixOutcome(ErrorReporter.Banner(e, Strings.UlFix_WriteFailed), IsError: true, Changed: true);
        }
    }

    /// <summary>"Devolver o ul.cfg antigo…" of "Verificar pendrive" (asked there).</summary>
    private async Task<FixOutcome?> RunUlUndoAsync(DriveTarget t, UlUndoInfo info)
    {
        try
        {
            var r = await UseDriveAsync(() => _backend.UndoUlRepair(t.Root, info));
            // A stopped repair with ul.cfg changed after it: only the part names went back (the Core says what stayed).
            return new FixOutcome(r.CfgKept && r.Note is { } note ? note
                : string.Format(Format.Culture, Strings.UlFix_UndoDone, DriveCheckViewModel.When(info)), IsError: false, Changed: true);
        }
        catch (StickEditException e)
        {
            return new FixOutcome(ErrorReporter.DoText(e), IsError: true, Changed: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new FixOutcome(ErrorReporter.Banner(e, Strings.UlFix_UndoFailed), IsError: true, Changed: true);
        }
    }
}
