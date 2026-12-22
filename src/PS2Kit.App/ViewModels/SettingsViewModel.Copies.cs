using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Progress;
using PS2Kit.Core;
using PS2Kit.Core.Library;
using PS2Kit.Core.Redump;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Conferir as cópias" of the library: the MD5 of every PS2 game and of every PS1 data track, compared with the Redump lists. Only reads;
/// the sums are kept in the program's data folder, so a second round reads only new or changed games.
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>True while the games are being read (the progress and its Cancelar show; organizing and converting wait).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCopiesCommand), nameof(CancelCopiesCommand), nameof(ChooseLibraryCommand))]
    [NotifyCanExecuteChangedFor(nameof(OrganizeLibraryCommand), nameof(UndoLibraryCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConvertZsoCommand), nameof(UndoZsoCommand), nameof(DeleteZsoLeftoversCommand))]
    public partial bool IsCheckingCopies { get; private set; }

    /// <summary>"Conferindo 3 de 120: Nome".</summary>
    [ObservableProperty] public partial string? CopiesProgressTitle { get; private set; }

    [ObservableProperty] public partial double CopiesProgressValue { get; private set; }

    [ObservableProperty] public partial string? CopiesProgressRemaining { get; private set; }

    /// <summary>Raised after a round, so the "Atualizar pendrive" list shows what each copy is.</summary>
    public event Action? LibraryCopiesChecked;

    private CancellationTokenSource? _copiesCts;
    private OperationProgress? _copiesOperation;

    private bool CanCheckCopies() => !IsOrganizing && !IsCheckingCopies
        && (!string.IsNullOrWhiteSpace(LibraryFolder) || !string.IsNullOrWhiteSpace(Ps1Folder));

    private RomListPrompt Prompt(RomListKind kind) => new(_dialogs, kind, () => _backend.LoadRomList(kind),
        ct => _backend.DownloadRomListAsync(kind, ct), path => _backend.ImportRomList(kind, path), m => OrganizeMessage = m);

    /// <summary>The PS2 library and the PS1 folder, each with its list; a console without a list (the person said no) is left out.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckCopies))]
    private async Task CheckCopiesAsync()
    {
        OrganizeMessage = null;
        var ps2Folder = string.IsNullOrWhiteSpace(LibraryFolder) ? null : LibraryFolder;
        var ps1Folder = string.IsNullOrWhiteSpace(Ps1Folder) ? null : Ps1Folder;
        if (ps2Folder is null && ps1Folder is null) return;

        using var cts = new CancellationTokenSource();
        _copiesCts = cts;
        var op = _copiesOperation = new OperationProgress(_taskbar);
        CopiesProgressTitle = Strings.Copies_Starting;
        CopiesProgressValue = 0;
        CopiesProgressRemaining = null;
        IsCheckingCopies = true;
        var lines = new List<string>();
        var failures = new List<LibraryCopyFailure>();
        var checkedAny = false;
        try
        {
            var ps2List = ps2Folder is null ? null : await Prompt(RomListKind.Ps2).ObtainAsync(cts.Token);
            var ps1List = ps1Folder is null || cts.IsCancellationRequested ? null : await Prompt(RomListKind.Ps1).ObtainAsync(cts.Token);
            var message = OrganizeMessage;   // what getting a list said (a refused file, a failed download) stays on screen
            var both = ps2List is not null && ps1List is not null;
            if (ps2List is not null && !cts.IsCancellationRequested)
            {
                var report = await _backend.CheckLibraryCopiesAsync(ps2Folder!, new UiProgress<LibraryCopyProgress>(p => ShowCopiesProgress(op, p)), cts.Token);
                if (both) lines.Add(Strings.Copies_Ps2Heading);
                lines.AddRange(CopiesReport(ps2List, report));
                failures.AddRange(report.Failures);
                checkedAny = true;
            }
            if (ps1List is not null && !cts.IsCancellationRequested)
            {
                var report = await _backend.CheckPs1CopiesAsync(ps1Folder!, new UiProgress<LibraryCopyProgress>(p => ShowCopiesProgress(op, p)), cts.Token);
                if (both) lines.Add(Strings.Copies_Ps1Heading);
                lines.AddRange(CopiesReport(ps1List, report, RomListKind.Ps1));
                failures.AddRange(report.Failures);
                checkedAny = true;
            }
            OrganizeMessage = message;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            OrganizeMessage = FolderMessage(e);
            return;
        }
        finally
        {
            IsCheckingCopies = false;
            _copiesCts = null;
            _copiesOperation = null;
            op.Finish();
        }
        if (!checkedAny) return;

        if (failures.Count > 0)
            _dialogs.ShowError(ReportLines.AsError(Strings.Copies_SomeFailed, string.Join(" ", lines.Take(1)),
                failures.Select(f => $"{f.Name}: {ErrorReporter.Banner(f.Error, Strings.Copies_Unreadable)}").ToList()));
        _dialogs.ShowReport(Strings.Copies_Title, lines);
        LibraryCopiesChecked?.Invoke();
    }

    private void ShowCopiesProgress(OperationProgress op, LibraryCopyProgress p)
    {
        if (!ReferenceEquals(op, _copiesOperation)) return;   // a late report of a finished round
        const long Scale = 1_000_000;
        op.Report((long)(Math.Clamp(p.Fraction, 0, 1) * Scale), Scale);
        CopiesProgressTitle = p.Name.Length == 0 ? Strings.Copies_Starting : string.Format(Format.Culture, Strings.Copies_ProgressTitle, p.Game, p.Games, p.Name);
        CopiesProgressValue = Math.Clamp(100 * p.Fraction, 0, 100);
        CopiesProgressRemaining = op.RemainingText;
    }

    [RelayCommand(CanExecute = nameof(IsCheckingCopies))]
    private void CancelCopies() => _copiesCts?.Cancel();

    /// <summary>The summary: how many are equal to a known copy, how many differ (named), how many are CDs, what is left to read.</summary>
    /// <param name="kind">PS1: the sum is of the data track, compared as the list keeps it (no "CD" case).</param>
    internal static List<string> CopiesReport(RedumpList list, LibraryCopyReport report, RomListKind? kind = null)
    {
        int known = 0, cd = 0;
        var different = new List<string>();
        foreach (var s in report.Sums)
        {
            var answer = kind == RomListKind.Ps1 ? list.FindExact(s.Md5) : list.Find(s.Md5, s.ImageBytes);
            switch (answer.Verdict)
            {
                case RedumpVerdict.Known: known++; break;
                case RedumpVerdict.NotComparable: cd++; break;
                default: different.Add(Path.GetFileNameWithoutExtension(s.Path)); break;
            }
        }
        var lines = new List<string>
        {
            string.Format(Format.Culture, Strings.Copies_Summary, report.Sums.Count, report.ReadNow),
            string.Format(Format.Culture, Strings.Copies_Known, known),
        };
        if (different.Count > 0)
        {
            lines.Add(string.Format(Format.Culture, Strings.Copies_Different, different.Count));
            lines.AddRange(ReportLines.Capped(different.Order(StringComparer.CurrentCultureIgnoreCase).Select(n => "• " + n).ToList()));
        }
        if (cd > 0) lines.Add(string.Format(Format.Culture, Strings.Copies_Cd, cd));
        if (report.Cancelled) lines.Add(Strings.Copies_Cancelled);
        return lines;
    }
}
