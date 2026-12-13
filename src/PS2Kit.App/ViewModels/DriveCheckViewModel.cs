using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.Core.Check;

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
    [NotifyCanExecuteChangedFor(nameof(RecheckCommand), nameof(FixCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>At least one fix changed the drive (the Jogos screen reads it again after the window closes).</summary>
    public bool FixedAny { get; private set; }

    private bool CanRun() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task RecheckAsync()
    {
        IsRunning = true;
        SummaryText = Strings.Check_Running;
        try
        {
            var report = await Task.Run(() => _check(_root));
            Rows.Clear();
            foreach (var i in report.Issues) Rows.Add(new CheckRow(i, report.Root));
            SummaryText = Summary(report);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Rows.Clear();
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
        if (!_confirm(string.Format(Format.PtBr, fix.Kind == FixKind.ConvertArt ? Strings.Check_ConfirmConvert : Strings.Check_ConfirmFix, fix.Description))) return;

        IsRunning = true;
        try
        {
            await Task.Run(() => _apply(_root, fix));
            FixedAny = true;
            FixResult = string.Format(Format.PtBr, Strings.Check_FixDone, fix.Description);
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

    internal static string Summary(CheckReport r)
    {
        if (r.Issues.Count == 0)
            return r.GamesSeen == 1 ? Strings.Check_AllGoodOne : string.Format(Format.PtBr, Strings.Check_AllGood, r.GamesSeen);
        return string.Format(Format.PtBr, Strings.Check_Totals,
            r.Count(CheckSeverity.Problem), r.Count(CheckSeverity.Warning), r.Count(CheckSeverity.Tip), r.GamesSeen);
    }
}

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
