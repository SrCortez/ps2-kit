using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Services;
using PS2Kit.Core.Client;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// What the "Correções prontas" window asks of the Games tab. The stick is only reached through the tab, under its lock;
/// the pack is only read.
/// </summary>
public sealed record Ps1FixesPorts(
    Func<string, CancellationToken, Task<Ps1FixPack>> ReadPack,
    Func<Ps1FixPack, Ps1FixMatches> Match,
    Func<Task<Ps1FixStatus>> Status,
    Func<Ps1FixMatch, Task<Ps1FixPlan>> Plan,
    Func<Ps1FixPlan, CancellationToken, Task> Apply,
    Func<Task<IReadOnlyList<string>>> Undo,
    Func<string?> LoadFolder,
    Action<string?> SaveFolder);

/// <summary>One folder of the pack in the list of the window.</summary>
public sealed class Ps1FixRow(Ps1FixMatch match)
{
    public Ps1FixMatch Match { get; } = match;
    public string Name => Match.Folder.Name;

    /// <summary>How it was found: "pelo código do jogo", "pelo nome, confira" or "não achada para este jogo".</summary>
    public string HowText => Match.How switch
    {
        Ps1FixHow.Code => Strings.Fix_HowCode,
        Ps1FixHow.Title => Strings.Fix_HowTitle,
        _ => Strings.Fix_HowNone,
    };

    public string FilesText => Match.Folder.Files.Count > 0
        ? string.Join(", ", Match.Folder.Files.Select(f => f.Name))
        : Match.Folder.Refused is null ? Strings.Fix_OnlyCheats : "";

    /// <summary>Why it cannot be applied; null when it can.</summary>
    public string? Reason => Match.Folder.Refused;

    public bool CanApply => Match.Folder.Refused is null;

    /// <summary>What a screen reader says of the row.</summary>
    public override string ToString() => $"{Name}, {HowText}, {FilesText}";
}

/// <summary>
/// The "Correções prontas" window of a PS1 game (stage 16): the folder of the pack the person downloaded, the folders of it
/// found for this game, what applying one would change, and Aplicar / Desfazer correção. The window never says a fix works.
/// </summary>
public sealed partial class Ps1FixesViewModel : ObservableObject
{
    private readonly Ps1FixesPorts _ports;
    private readonly IDialogService _dialogs;
    private readonly List<Task> _work = [];
    private Ps1FixMatches? _matches;
    private int _planTurn;
    private CancellationTokenSource? _applyCts;

    public Ps1FixesViewModel(string title, Ps1FixesPorts ports, IDialogService dialogs)
    {
        _ports = ports;
        _dialogs = dialogs;
        WindowTitle = string.Format(Format.Culture, Strings.Fix_Title, title);
        PackFolder = ports.LoadFolder();
    }

    public string WindowTitle { get; }

    /// <summary>The folder of the pack; null when none was chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PackFolderText))]
    public partial string? PackFolder { get; private set; }

    public string PackFolderText => PackFolder ?? Strings.Fix_NoFolder;

    /// <summary>Why the pack could not be read; null otherwise.</summary>
    [ObservableProperty] public partial string? PackError { get; private set; }

    /// <summary>What the program applied to this game, and files put there by hand.</summary>
    [ObservableProperty] public partial string StatusText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    public partial bool HasApplied { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChooseFolderCommand), nameof(ApplyCommand), nameof(UndoCommand), nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(CanClose))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Aplicar is running: Cancelar shows, and the window does not close.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsApplying { get; private set; }

    public bool CanClose => !IsBusy;

    /// <summary>The line of what was just done (or why not).</summary>
    [ObservableProperty] public partial string? Message { get; private set; }

    [ObservableProperty] public partial bool MessageIsError { get; private set; }

    /// <summary>A write reached the stick: the tab reads it again when the window closes.</summary>
    public bool ChangedStick { get; private set; }

    /// <summary>The rows shown: the folders found for this game, or every folder with <see cref="ShowAll"/> (filtered by <see cref="Search"/>).</summary>
    public ObservableCollection<Ps1FixRow> Rows { get; } = [];

    [ObservableProperty] public partial bool ShowAll { get; set; }

    partial void OnShowAllChanged(bool value) => Rebuild();

    [ObservableProperty] public partial string Search { get; set; } = "";

    partial void OnSearchChanged(string value) => Rebuild();

    /// <summary>Said when the pack was read and nothing was found for this game.</summary>
    [ObservableProperty] public partial string? NoneFoundText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial Ps1FixRow? Selected { get; set; }

    partial void OnSelectedChanged(Ps1FixRow? value) => Track(PlanAsync(value));

    /// <summary>The plan of the chosen row; null while none is chosen or it is being read.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyPropertyChangedFor(nameof(PlanLines), nameof(Warnings), nameof(Refused), nameof(PlanHint))]
    public partial Ps1FixPlan? Plan { get; private set; }

    /// <summary>"O que vai mudar": files that go in, files set aside, lines of the CHEATS.TXT, sound mode and discs.</summary>
    public IReadOnlyList<string> PlanLines
    {
        get
        {
            if (Plan is not { } p) return [];
            var lines = new List<string>();
            if (p.Entering.Count > 0) lines.Add(string.Format(Format.Culture, Strings.Fix_Entering, string.Join(", ", p.Entering.Select(f => f.Name))));
            var aside = p.Discs.SelectMany(d => d.SetAside.Select(a => p.Discs.Count > 1 ? $"{a} ({d.Folder})" : a)).ToList();
            if (aside.Count > 0) lines.Add(string.Format(Format.Culture, Strings.Fix_SetAside, string.Join(", ", aside)));
            if (p.CheatsLines.Count > 0) lines.Add(string.Format(Format.Culture, Strings.Fix_CheatsLines, string.Join("  ", p.CheatsLines)));
            if (p.SoundFrom is { } from && p.SoundTo is { } to) lines.Add(string.Format(Format.Culture, Strings.Fix_SoundSwap, from, to));
            lines.Add(string.Format(Format.Culture, p.Discs.Count == 1 ? Strings.Fix_OneDisc : Strings.Fix_Discs,
                string.Join(", ", p.Discs.Select(d => @"POPS\" + d.Folder))));
            return lines;
        }
    }

    public IReadOnlyList<string> Warnings => Plan?.Warnings ?? [];

    /// <summary>Why the chosen fix cannot be applied; null when it can.</summary>
    public string? Refused => Plan?.Refused;

    /// <summary>Under "O que vai mudar" while no plan shows.</summary>
    public string? PlanHint => Plan is null && Rows.Count > 0 ? Strings.Fix_ChooseOne : null;

    /// <summary>Reads what the game has now and, when a folder was chosen before, the pack. Called once, when the window opens.</summary>
    public Task LoadAsync() => Track(LoadCoreAsync());

    private async Task LoadCoreAsync()
    {
        await RefreshStatusAsync();
        if (PackFolder is { } folder) await ReadPackAsync(folder);
    }

    /// <summary>Waits for what the window started (reading, planning, writing); for the tab and the tests.</summary>
    internal async Task WaitIdleAsync()
    {
        // What finishes may start more (reading the pack chooses a row, which plans it): wait until nothing is left.
        while (true)
        {
            Task[] open;
            lock (_work) open = _work.Where(t => !t.IsCompleted).ToArray();
            if (open.Length == 0) return;
            await Task.WhenAll(open);
        }
    }

    private Task Track(Task t)
    {
        lock (_work) _work.Add(t);
        return t;
    }

    [RelayCommand(CanExecute = nameof(CanChooseFolder))]
    private Task ChooseFolderAsync()
    {
        var folder = _dialogs.PickFolder(Strings.Fix_PickTitle);
        if (folder is null) return Task.CompletedTask;
        PackFolder = folder;
        _ports.SaveFolder(folder);
        return Track(ReadPackAsync(folder));
    }

    private bool CanChooseFolder() => !IsBusy;

    private async Task ReadPackAsync(string folder)
    {
        IsBusy = true;
        PackError = null;
        Message = Strings.Fix_Reading;
        MessageIsError = false;
        _matches = null;
        Selected = null;
        Rows.Clear();
        NoneFoundText = null;
        try
        {
            var pack = await _ports.ReadPack(folder, CancellationToken.None);
            _matches = _ports.Match(pack);
            Message = null;
        }
        catch (StickEditException e) { PackError = ErrorReporter.DoText(e); Message = null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            PackError = ErrorReporter.Banner(e, Strings.Fix_PackFailed);
            Message = null;
        }
        finally
        {
            IsBusy = false;
        }
        if (_matches is null) return;
        NoneFoundText = _matches.Suggested.Count == 0 ? Strings.Fix_NoneFound : null;
        Rebuild();
        if (_matches.Chosen is { } chosen) Selected = Rows.FirstOrDefault(r => r.Match == chosen);
    }

    private void Rebuild()
    {
        var keep = Selected?.Match;
        Rows.Clear();
        if (_matches is null) return;
        IEnumerable<Ps1FixMatch> list = ShowAll ? _matches.All : _matches.Suggested;
        if (ShowAll && Search.Trim().Length > 0)
        {
            var compare = CultureInfo.InvariantCulture.CompareInfo;
            list = list.Where(m => compare.IndexOf(m.Folder.Name, Search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
        }
        foreach (var m in list) Rows.Add(new Ps1FixRow(m));
        var again = keep is null ? null : Rows.FirstOrDefault(r => r.Match == keep);
        if (again != Selected) Selected = again;
        OnPropertyChanged(nameof(PlanHint));
    }

    private async Task PlanAsync(Ps1FixRow? row)
    {
        var turn = ++_planTurn;
        Plan = null;
        if (row is null) return;
        try
        {
            var plan = await _ports.Plan(row.Match);
            if (turn == _planTurn) Plan = plan;
        }
        catch (StickEditException e) { if (turn == _planTurn) Say(ErrorReporter.DoText(e), true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (turn == _planTurn) Say(ErrorReporter.Banner(e, Strings.Fix_StickFailed), true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private Task ApplyAsync() => Track(ApplyCoreAsync());

    private bool CanApply() => !IsBusy && Plan is { Refused: null };

    private async Task ApplyCoreAsync()
    {
        if (Plan is not { Refused: null } plan) return;
        IsBusy = true;
        IsApplying = true;
        Say(Strings.Fix_Applying, false);
        using var cts = new CancellationTokenSource();
        _applyCts = cts;
        string text;
        var error = false;
        try
        {
            await _ports.Apply(plan, cts.Token);
            text = Strings.Fix_Applied;
        }
        catch (StickEditException e) { text = ErrorReporter.DoText(e); error = true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            text = ErrorReporter.Banner(e, Strings.Fix_StickFailed);
            error = true;
        }
        finally
        {
            _applyCts = null;
            IsApplying = false;
            IsBusy = false;
            // Even a failure may have touched the stick (and put it back): the tab reads it again.
            ChangedStick = true;
        }
        await RefreshStatusAsync();
        if (Selected is { } row) await PlanAsync(row);
        Say(text, error);
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _applyCts?.Cancel();

    private bool CanCancel() => IsApplying;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync() => Track(UndoCoreAsync());

    private bool CanUndo() => !IsBusy && HasApplied;

    private async Task UndoCoreAsync()
    {
        IsBusy = true;
        string text;
        var error = false;
        try
        {
            var left = await _ports.Undo();
            text = left.Count == 0 ? Strings.Fix_Undone : string.Format(Format.Culture, Strings.Fix_UndoneLeft, string.Join(" ", left));
        }
        catch (StickEditException e) { text = ErrorReporter.DoText(e); error = true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            text = ErrorReporter.Banner(e, Strings.Fix_StickFailed);
            error = true;
        }
        finally
        {
            IsBusy = false;
            ChangedStick = true;
        }
        await RefreshStatusAsync();
        if (Selected is { } row) await PlanAsync(row);
        Say(text, error);
    }

    private async Task RefreshStatusAsync()
    {
        try
        {
            var s = await _ports.Status();
            HasApplied = s.Applied is not null;
            var parts = new List<string>
            {
                s.Applied is { } name ? string.Format(Format.Culture, Strings.Fix_StatusApplied, name) : Strings.Fix_StatusNone,
            };
            if (s.ByHand) parts.Add(Strings.Fix_StatusByHand);
            if (s.BrokenRecord) parts.Add(Strings.Fix_StatusBroken);
            StatusText = string.Join(" ", parts);
        }
        catch (StickEditException e)
        {
            HasApplied = false;
            StatusText = ErrorReporter.DoText(e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            HasApplied = false;
            StatusText = ErrorReporter.Banner(e, Strings.Fix_StickFailed);
        }
    }

    private void Say(string? text, bool error)
    {
        Message = text;
        MessageIsError = error;
    }
}
