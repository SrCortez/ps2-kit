using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.Core.Check;
using PS2Kit.Core.Ul;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The "Verificar pendrive" window: the findings of <see cref="DriveChecker"/>, worst first, each with an optional
/// "Corrigir" that asks first, applies one safe change and checks the drive again. Reading never changes the drive.
/// </summary>
public sealed partial class DriveCheckViewModel : ObservableObject
{
    private readonly string _root;
    private readonly Func<string, CheckReport> _check;
    private readonly Action<string, CheckFix> _apply;
    private readonly Func<string, bool> _confirm;

    /// <param name="check">Reads the drive (runs off the UI thread).</param>
    /// <param name="apply">Applies one fix (runs off the UI thread); throws <see cref="CheckFixException"/> or IO errors.</param>
    /// <param name="confirm">Asks the user; true to go on.</param>
    public DriveCheckViewModel(string root, Func<string, CheckReport> check, Action<string, CheckFix> apply, Func<string, bool> confirm)
    {
        _root = root;
        _check = check;
        _apply = apply;
        _confirm = confirm;
    }

    public ObservableCollection<CheckRow> Rows { get; } = [];

    /// <summary>"Verificando…", the totals, or "Tudo certo".</summary>
    [ObservableProperty] public partial string SummaryText { get; private set; } = Strings.Check_Running;

    /// <summary>The result of the last "Corrigir" (success or what went wrong); empty before any.</summary>
    [ObservableProperty] public partial string FixResult { get; private set; } = "";

    [ObservableProperty] public partial bool FixResultIsError { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecheckCommand), nameof(FixCommand), nameof(UndoUlCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>At least one fix changed the drive (the Jogos screen reads it again after the window closes).</summary>
    public bool FixedAny { get; private set; }

    /// <summary>"Corrigir" of the split-game list: opens the repair window (it shows and asks by itself). Null: no such fix here.</summary>
    public Func<Task<FixOutcome?>>? RepairUl { get; init; }

    /// <summary>The repair that "Devolver o ul.cfg antigo…" would undo; read again at each check (off the UI thread).</summary>
    public Func<UlUndoInfo?>? FindUlUndo { get; init; }

    /// <summary>Puts the kept ul.cfg back (after the question of this window).</summary>
    public Func<UlUndoInfo, Task<FixOutcome?>>? UndoUl { get; init; }

    private UlUndoInfo? _ulUndo;

    /// <summary>
    /// The split game whose "Corrigir" asked to go back to ISO: set right before <see cref="CloseRequested"/>; the Jogos screen asks
    /// and converts after the window has closed, with its own progress and Cancelar.
    /// </summary>
    public PS2Kit.Core.Games.GameCode? ConvertToIso { get; private set; }

    /// <summary>The window must close (a fix goes on in the Jogos screen).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>A kept list can be put back: shows "Devolver o ul.cfg antigo…".</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoUlCommand))]
    public partial bool HasUlUndo { get; private set; }

    private bool CanRun() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task RecheckAsync()
    {
        IsRunning = true;
        SummaryText = Strings.Check_Running;
        try
        {
            var find = FindUlUndo;
            var (report, undo) = await Task.Run(() => (_check(_root), find?.Invoke()));
            _ulUndo = undo;
            HasUlUndo = undo is not null && UndoUl is not null;
            Rows.Clear();
            foreach (var i in report.Issues) Rows.Add(new CheckRow(i, report.Root));
            SummaryText = Summary(report);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Rows.Clear();
            _ulUndo = null;
            HasUlUndo = false;
            SummaryText = ErrorReporter.Banner(e, Strings.Check_ReadFailed);
        }
        finally
        {
            IsRunning = false;
        }
    }

    private bool CanFix(CheckRow? row) => !IsRunning && row?.Issue.Fix is not null;

    [RelayCommand(CanExecute = nameof(CanFix))]
    public async Task FixAsync(CheckRow? row)
    {
        if (row?.Issue.Fix is not { } fix || IsRunning) return;
        // The repair of the list has its own window, which is the question: no plain "Corrigir?" before it.
        if (fix.Kind == FixKind.RepairUl)
        {
            if (RepairUl is { } repair) await RunAsync(repair);
            return;
        }
        // Joining the parts takes long and has its progress on the Jogos screen, whose question comes after the window closes.
        if (fix.Kind == FixKind.UlToIso)
        {
            if (fix.Code is { } code)
            {
                ConvertToIso = code;
                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
            return;
        }
        if (!_confirm(string.Format(Format.Culture, fix.Kind == FixKind.ConvertArt ? Strings.Check_ConfirmConvert : Strings.Check_ConfirmFix, fix.Description))) return;

        IsRunning = true;
        try
        {
            await Task.Run(() => _apply(_root, fix));
            FixedAny = true;
            FixResult = string.Format(Format.Culture, Strings.Check_FixDone, fix.Description);
            FixResultIsError = false;
        }
        catch (CheckFixException e)
        {
            FixedAny |= fix.Kind == FixKind.ConvertArt;   // it goes art by art: some may have been converted
            FixResult = ErrorReporter.DoText(e);
            FixResultIsError = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            FixResult = ErrorReporter.Banner(e, Strings.Check_FixFailed);
            FixResultIsError = true;
        }
        finally
        {
            IsRunning = false;
        }
        await RecheckAsync();
    }

    private bool CanUndoUl() => !IsRunning && HasUlUndo;

    /// <summary>"Devolver o ul.cfg antigo…": asks with the date of the repair, then puts the list back.</summary>
    [RelayCommand(CanExecute = nameof(CanUndoUl))]
    private async Task UndoUlAsync()
    {
        if (_ulUndo is not { } info || UndoUl is not { } undo || IsRunning) return;
        if (!_confirm(string.Format(Format.Culture, Strings.UlFix_UndoConfirm, When(info)))) return;
        await RunAsync(() => undo(info));
    }

    /// <summary>"17/12/2026 às 10:15", as the question and the answer say it.</summary>
    internal static string When(UlUndoInfo info) => info.WhenLocal.ToString(Strings.Format_DateAt, Format.Culture);

    /// <summary>Runs an action that reports its own outcome (null: the user gave up), shows it and checks again.</summary>
    private async Task RunAsync(Func<Task<FixOutcome?>> action)
    {
        FixOutcome? outcome;
        IsRunning = true;
        try
        {
            outcome = await action();
        }
        finally
        {
            IsRunning = false;
        }
        if (outcome is null) return;
        FixedAny |= outcome.Changed;
        FixResult = outcome.Text;
        FixResultIsError = outcome.IsError;
        await RecheckAsync();
    }

    internal static string Summary(CheckReport r)
    {
        if (r.Issues.Count == 0)
            return r.GamesSeen == 1 ? Strings.Check_AllGoodOne : string.Format(Format.Culture, Strings.Check_AllGood, r.GamesSeen);
        return string.Format(Format.Culture, Strings.Check_Totals,
            r.Count(CheckSeverity.Problem), r.Count(CheckSeverity.Warning), r.Count(CheckSeverity.Tip), r.GamesSeen);
    }
}

/// <summary>What an action opened from "Corrigir" did (pt-BR, already with what to do); null when the user gave up.</summary>
/// <param name="Changed">The drive may have changed: the Jogos screen reads it again.</param>
public sealed record FixOutcome(string Text, bool IsError, bool Changed);

/// <summary>One finding in the window.</summary>
public sealed class CheckRow(CheckIssue issue, string root)
{
    public CheckIssue Issue { get; } = issue;

    public string SeverityText { get; } = issue.Severity switch
    {
        CheckSeverity.Problem => Strings.Check_SevProblem,
        CheckSeverity.Warning => Strings.Check_SevWarning,
        _ => Strings.Check_SevTip,
    };

    public bool IsProblem => Issue.Severity == CheckSeverity.Problem;
    public bool IsWarning => Issue.Severity == CheckSeverity.Warning;

    public string AreaText { get; } = issue.Area switch
    {
        CheckArea.FileSystem => Strings.Check_AreaFileSystem,
        CheckArea.Folders => Strings.Check_AreaFolders,
        CheckArea.Games => Strings.Check_AreaGames,
        CheckArea.Art => Strings.Check_AreaArt,
        _ => Strings.Check_AreaUl,
    };

    public string Title => Issue.Title;
    public string Explanation => Issue.Explanation;

    /// <summary>Where, relative to the drive ("CD\jogo.iso"); empty when the finding is about the whole drive.</summary>
    public string WhereText { get; } = issue.Path is { } p && !string.Equals(Path.GetFullPath(p).TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
        ? Path.GetRelativePath(root, p) : "";

    public bool HasFix => Issue.Fix is not null;
    public string FixTip => Issue.Fix?.Description ?? "";
}
