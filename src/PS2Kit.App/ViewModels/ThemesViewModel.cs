using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Progress;
using PS2Kit.App.Services;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Themes;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Temas" screen: the PS2 themes of ThemeLab PS, the ones already in <c>THM</c> of the chosen stick, and installing from a zip or folder
/// of this computer. The list of the site needs no stick; what writes keeps the stick it began with.
/// </summary>
public sealed partial class ThemesViewModel(IThemesBackend backend, IDialogService dialogs, ITaskbarProgress? taskbar = null,
    IShellService? shell = null, Func<TimeSpan, Task>? errorDelay = null) : ObservableObject
{
    private const int NamesInQuestion = 10;

    /// <summary>Downloading is the first half of the bar, copying to the stick the second.</summary>
    private const double DownloadShare = 0.5;

    private readonly ITaskbarProgress _taskbar = taskbar ?? NullTaskbarProgress.Instance;

    public ObservableCollection<ThemeCard> OwnThemes { get; } = new();
    public ObservableCollection<ThemeCard> FanThemes { get; } = new();
    public ObservableCollection<StickThemeRow> OnStick { get; } = new();

    /// <summary>The drive box shown on top of the screen; set by <see cref="MainViewModel"/>.</summary>
    public DriveViewModel? DriveBar { get; set; }

    // ---- the stick and the locks (the same rules as the Apps tab)

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDrive))]
    public partial DriveTarget? Target { get; private set; }

    public bool HasDrive => Target is not null;

    /// <summary>The tab is reading or writing the stick.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Set by <see cref="MainViewModel"/> while another screen works on a drive: nothing is read or written here.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(LockNotice))]
    public partial bool IsLocked { get; set; }

    /// <summary>Set by <see cref="MainViewModel"/>: why <see cref="IsLocked"/> is on, when it is not a formatting or a test.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockNotice))]
    public partial string? LockedText { get; set; }

    public bool IsIdle => !IsBusy && !IsLocked;
    public string? LockNotice => IsLocked ? LockedText ?? Strings.Games_WaitForFormat : null;

    /// <summary>Something is being put on or taken from the stick: the window asks before closing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressCancel))]
    public partial bool IsWriting { get; private set; }

    // ---- what is being said

    [ObservableProperty] public partial string? Status { get; private set; }
    [ObservableProperty] public partial bool IsError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusError))]
    [NotifyCanExecuteChangedFor(nameof(ShowStatusErrorCommand))]
    public partial ErrorInfo? StatusError { get; private set; }

    public bool HasStatusError => StatusError is not null;

    [RelayCommand(CanExecute = nameof(HasStatusError))]
    private void ShowStatusError()
    {
        if (StatusError is { } info) dialogs.ShowError(info);
    }

    private void SetStatus(string? message, bool isError = false, ErrorInfo? error = null)
    {
        Status = message;
        IsError = isError;
        StatusError = error;
    }

    /// <summary>Over the cards: the list is on its way, why it did not come, or that it is empty; null when there is nothing to say.</summary>
    [ObservableProperty] public partial string? CatalogText { get; private set; }
    [ObservableProperty] public partial bool IsCatalogError { get; private set; }

    /// <summary>Over the list of the stick when it has no line; empty otherwise.</summary>
    public string StickEmptyText => OnStick.Count > 0 || IsBusy ? "" : HasDrive ? Strings.Themes_StickEmpty : Strings.Themes_StickEmptyNoDrive;

    /// <summary>More themes than the OPL lists; null otherwise.</summary>
    public string? LimitText => OnStick.Count > StickThemes.OplLimit ? string.Format(Format.Culture, Strings.Themes_Limit, OnStick.Count) : null;

    // ---- the progress block

    [ObservableProperty] public partial string? ProgressTitle { get; private set; }
    [ObservableProperty] public partial double ProgressValue { get; private set; }
    [ObservableProperty] public partial bool IsProgressIndeterminate { get; private set; } = true;
    [ObservableProperty] public partial string? ProgressDetail { get; private set; }

    private CancellationTokenSource? _writeCts;
    private bool _cancellable;
    private OperationProgress? _operation;

    /// <summary>"Cancelar" of the progress block; null when there is nothing to cancel. Until the last moment the old theme is whole.</summary>
    public IRelayCommand? ProgressCancel => IsWriting && _cancellable ? CancelWriteCommand : null;

    private bool CanCancelWrite() => _cancellable && _writeCts is { IsCancellationRequested: false };

    [RelayCommand(CanExecute = nameof(CanCancelWrite))]
    private void CancelWrite()
    {
        _writeCts?.Cancel();
        CancelWriteCommand.NotifyCanExecuteChanged();
    }

    private void ShowProgress(OperationProgress op, double fraction, string detail)
    {
        if (!ReferenceEquals(_operation, op)) return;   // a late report of a job that already ended
        fraction = Math.Clamp(fraction, 0, 1);
        IsProgressIndeterminate = false;
        op.Report((long)Math.Round(fraction * 1000), 1000);
        ProgressDetail = detail;
        ProgressValue = fraction * 100;
    }

    private void StartBar(string title)
    {
        ProgressTitle = title;
        ProgressValue = 0;
        IsProgressIndeterminate = true;
        ProgressDetail = null;
    }

    // ---- why a button is off (empty when it works)

    private bool CanUseDrive() => HasDrive && IsIdle;
    private string DriveReason() => !HasDrive ? Strings.Reason_NoDrive : !IsIdle ? Strings.Reason_Busy : "";
    public string InstallDisabledReason => DriveReason();
    public string InstallZipDisabledReason => DriveReason();
    public string InstallFolderDisabledReason => DriveReason();
    public string RemoveDisabledReason => DriveReason() is { Length: > 0 } drive ? drive : SelectedStick is null ? Strings.Reason_ChooseTheme : "";
    public string RefreshDisabledReason => CanRefresh() ? "" : Strings.Reason_Busy;

    /// <summary>The theme chosen in the list of the stick (two-way).</summary>
    [ObservableProperty] public partial StickThemeRow? SelectedStick { get; set; }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not (nameof(HasDrive) or nameof(IsIdle) or nameof(SelectedStick) or nameof(IsCatalogLoading))) return;
        foreach (var name in (string[])[nameof(StickEmptyText), nameof(InstallDisabledReason), nameof(InstallZipDisabledReason),
                     nameof(InstallFolderDisabledReason), nameof(RemoveDisabledReason), nameof(RefreshDisabledReason)])
            OnPropertyChanged(name);
        foreach (var command in (IRelayCommand[])[InstallCommand, InstallZipCommand, InstallFolderCommand, RemoveCommand, RefreshCommand])
            command.NotifyCanExecuteChanged();
    }

    // ---- the list of the site

    [ObservableProperty] public partial bool IsCatalogLoading { get; private set; }

    private bool _listed;
    private Task _previews = Task.CompletedTask;

    /// <summary>The pictures still coming, one after the other (tests wait for it).</summary>
    internal Task PreviewsLoading => _previews;

    private async Task LoadCatalogAsync()
    {
        if (IsCatalogLoading) return;
        IsCatalogLoading = true;
        IsCatalogError = false;
        CatalogText = Strings.Themes_CatalogLoading;
        try
        {
            var list = await backend.ListAsync(CancellationToken.None);
            // What is already known stays: the picture, and the folder a theme got when it was installed.
            var before = OwnThemes.Concat(FanThemes).ToDictionary(c => c.Theme.FileName, StringComparer.OrdinalIgnoreCase);
            OwnThemes.Clear();
            FanThemes.Clear();
            foreach (var theme in list)
            {
                var card = new ThemeCard(theme);
                if (before.TryGetValue(theme.FileName, out var old))
                {
                    if (old.Theme.Preview == theme.Preview) card.Preview = old.Preview;
                    if (theme.Folder is null) card.Folder = old.Folder;
                }
                (theme.ByFan ? FanThemes : OwnThemes).Add(card);
            }
            _listed = true;
            CatalogText = list.Count == 0 ? Strings.Themes_CatalogEmpty : null;
            MarkOnStick();
            _previews = LoadPreviewsAsync(OwnThemes.Concat(FanThemes).Where(c => c.Preview is null).ToList());
        }
        catch (ThemeLabException e)
        {
            CatalogText = ErrorReporter.DoText(e);
            IsCatalogError = true;
        }
        finally
        {
            IsCatalogLoading = false;
        }
    }

    /// <summary>One request at a time, not to load the site; a picture that does not come leaves its card without one.</summary>
    private async Task LoadPreviewsAsync(IReadOnlyList<ThemeCard> cards)
    {
        try
        {
            foreach (var card in cards)
            {
                if (!OwnThemes.Contains(card) && !FanThemes.Contains(card)) return;   // the list was read again
                card.Preview = await Task.Run(async () => ThemeCard.Decode(await backend.PreviewAsync(card.Theme, CancellationToken.None)));
            }
        }
        catch (Exception e)
        {
            ErrorReporter.Record(e, Strings.Themes_CatalogLoading);   // nobody waits for the pictures
        }
    }

    private void MarkOnStick()
    {
        var themes = OnStick.Select(r => r.Theme).ToList();
        foreach (var card in OwnThemes.Concat(FanThemes))
            card.IsOnStick = StickThemes.Find(themes, card.Folder) is not null;
    }

    [RelayCommand]
    private void OpenPage(ThemeCard? card)
    {
        if (card?.Theme.Page is { } page) shell?.OpenPage(page.AbsoluteUri);
    }

    // ---- reading the stick

    /// <summary>The tab was opened at least once: before that nothing is read and nothing is asked of the site.</summary>
    private bool _opened;

    private static bool SameRoot(DriveTarget? a, DriveTarget? b) =>
        a is not null && b is not null && string.Equals(a.Root, b.Root, StringComparison.OrdinalIgnoreCase);

    /// <summary>Called when the user picks a drive (or null when none).</summary>
    public async Task SetDriveAsync(DriveTarget? target)
    {
        var same = SameRoot(target, Target);
        Target = target;
        if (!same)
        {
            Show([]);
            SetStatus(null);
        }
        if (_opened) await ReadStickAsync();
    }

    /// <summary>Called when the user opens the tab: reads the stick, and the list of the site when it is not here yet.</summary>
    public Task OpenedAsync()
    {
        _opened = true;
        return Task.WhenAll(ReadStickAsync(), _listed ? Task.CompletedTask : LoadCatalogAsync());
    }

    private bool CanRefresh() => !IsBusy && !IsCatalogLoading;

    /// <summary>"Atualizar" and F5: the stick and the list of the site again.</summary>
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync()
    {
        SetStatus(null);
        return Task.WhenAll(ReadStickAsync(), LoadCatalogAsync());
    }

    private void Show(IReadOnlyList<StickTheme> themes)
    {
        OnStick.Clear();
        foreach (var theme in themes) OnStick.Add(new StickThemeRow(theme));
        OnPropertyChanged(nameof(StickEmptyText));
        OnPropertyChanged(nameof(LimitText));
        MarkOnStick();
    }

    // Two readings may overlap (the drive box rereads while the tab opens): busy until the last one ends.
    private int _readings;

    /// <summary>A reading was asked while another tab had the stick (choosing a drive makes Jogos read it first).</summary>
    internal bool ReadWaits { get; private set; }

    /// <summary>Makes the reading that waited; <see cref="MainViewModel"/> calls it when the tab is free again.</summary>
    internal Task ReadWaitingAsync()
    {
        ReadWaits = false;
        return ReadStickAsync();
    }

    private async Task ReadStickAsync()
    {
        if (Target is not { } t) return;
        if (IsLocked)
        {
            ReadWaits = true;
            return;
        }
        // A writing ends with its own reading.
        if (IsWriting) return;
        ReadWaits = false;
        _readings++;
        IsBusy = true;
        StartBar(Strings.Client_Reading);
        try
        {
            if (!await ReadAsync(t)) SetStatus(Strings.Apps_ReadFailed, isError: true);
        }
        finally
        {
            IsBusy = --_readings > 0;
        }
    }

    /// <summary>False only when the stick could not be read.</summary>
    private async Task<bool> ReadAsync(DriveTarget t)
    {
        try
        {
            var themes = await backend.ReadAsync(t.Root);
            if (SameRoot(Target, t)) Show(themes);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ErrorReporter.Record(e, Strings.Apps_ReadFailed);
            return false;
        }
    }

    // ---- writing

    /// <summary>The one way every action writes: locks the tab, runs the work, says how it ended and reads the stick again.</summary>
    private async Task WriteAsync(DriveTarget t, string title, bool cancellable, Func<OperationProgress, CancellationToken, Task<string>> work)
    {
        // A window was open before this: the stick may have changed, or another screen taken it.
        if (!SameRoot(Target, t))
        {
            SetStatus(StickGameEdits.StickMissingText, isError: true);
            return;
        }
        if (!IsIdle)
        {
            SetStatus(IsLocked ? LockNotice : Strings.Apps_WaitRead);
            return;
        }
        using var cts = new CancellationTokenSource();
        _writeCts = cts;
        _cancellable = cancellable;
        IsWriting = true;
        IsBusy = true;
        CancelWriteCommand.NotifyCanExecuteChanged();
        StartBar(title);
        SetStatus(Strings.Apps_Working);
        var op = new OperationProgress(_taskbar, delay: errorDelay);
        _operation = op;
        op.Indeterminate();
        var failed = true;
        try
        {
            string text;
            ErrorInfo? error = null;
            try
            {
                text = await work(op, cts.Token);
                failed = false;
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                text = Strings.Apps_Cancelled;
                failed = false;
            }
            catch (Exception e) when (e is StickEditException or ThemeLabException)
            {
                text = ErrorReporter.DoText(e);   // ours, and says what to do
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                text = ErrorReporter.Banner(e, Strings.Apps_WriteFailed, out error);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                text = Strings.Apps_Unexpected;
                error = ErrorReporter.Show(dialogs, e, Strings.Apps_Unexpected);
            }
            SetStatus(text, failed, error);
            if (!await ReadAsync(t)) SetStatus($"{text} {Strings.Apps_ReadFailed}", isError: true, error);
        }
        finally
        {
            _operation = null;
            if (failed) _ = op.FailAsync();
            else op.Finish();
            _writeCts = null;
            _cancellable = false;
            IsWriting = false;
            IsBusy = _readings > 0;
        }
    }

    /// <summary>"Pôr no pendrive" of a card: downloads, checks and installs.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task InstallAsync(ThemeCard? card)
    {
        if (Target is not { } t || card is null) return;
        await WriteAsync(t, Strings.Themes_Putting, true, async (op, ct) =>
        {
            using var package = await backend.DownloadAsync(card.Theme,
                new UiProgress<double>(f => ShowProgress(op, f * DownloadShare, Strings.Themes_Downloading)), ct);
            if (package.Themes.Count == 1) card.Folder = package.Themes[0].FolderName;
            return await PutAsync(t, package, op, DownloadShare, ct);
        });
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private Task InstallZipAsync() => InstallOwnAsync(dialogs.PickFile(Strings.Themes_PickZipTitle, Strings.Themes_ZipFilter));

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private Task InstallFolderAsync() => InstallOwnAsync(dialogs.PickFolder(Strings.Themes_PickFolderTitle));

    private async Task InstallOwnAsync(string? path)
    {
        if (Target is not { } t || path is null) return;
        await WriteAsync(t, Strings.Themes_Putting, true, async (op, ct) =>
        {
            using var package = await backend.OpenAsync(path);
            return await PutAsync(t, package, op, 0, ct);
        });
    }

    /// <summary>Puts every theme of the package on the stick, asking what must be asked. The text for the user.</summary>
    private async Task<string> PutAsync(DriveTarget t, ThemePackage package, OperationProgress op, double from, CancellationToken ct)
    {
        var themes = package.Themes;
        if (themes.Count > 1 && !dialogs.Confirm(string.Format(Format.Culture, Strings.Themes_AllQuestion, themes.Count, Names(themes.Select(x => x.Name).ToList()))))
            return Strings.Themes_Nothing;

        var there = await backend.ReadAsync(t.Root);
        var put = new List<ThemeCandidate>();
        for (var i = 0; i < themes.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var theme = themes[i];
            var replace = StickThemes.Find(there, theme.FolderName) is not null;
            if (replace && !dialogs.Confirm(string.Format(Format.Culture, Strings.Themes_ReplaceQuestion, theme.Name))) continue;
            var start = from + (1 - from) * i / themes.Count;
            var share = (1 - from) / themes.Count;
            try
            {
                await backend.InstallAsync(t.Root, package, theme, replace,
                    new UiProgress<double>(f => ShowProgress(op, start + share * f, Strings.Themes_Copying)), ct);
            }
            catch (StickEditException e) when (put.Count > 0)
            {
                throw new StickEditException(string.Format(Format.Culture, Strings.Themes_PutBefore, ErrorReporter.DoText(e), Names(put.Select(x => x.Name).ToList())));
            }
            put.Add(theme);
        }
        return put.Count == 0 ? Strings.Themes_Nothing : DoneText(put);
    }

    private static string DoneText(IReadOnlyList<ThemeCandidate> put)
    {
        var parts = new List<string>
        {
            put.Count == 1 ? string.Format(Format.Culture, Strings.Themes_Done, put[0].Name)
                : string.Format(Format.Culture, Strings.Themes_DoneMany, put.Count, Names(put.Select(x => x.Name).ToList())),
        };
        var skipped = put.SelectMany(x => x.Skipped).ToList();
        if (skipped.Count > 0)
            parts.Add(skipped.Count == 1 ? string.Format(Format.Culture, Strings.Themes_SkippedOne, skipped[0])
                : string.Format(Format.Culture, Strings.Themes_SkippedMany, skipped.Count, Names(skipped)));
        if (put.Any(x => x.HasJpeg)) parts.Add(Strings.Themes_Jpeg);
        return string.Join(" ", parts);
    }

    private static string Names(IReadOnlyList<string> names)
    {
        var shown = string.Join(", ", names.Take(NamesInQuestion));
        return names.Count <= NamesInQuestion ? shown : string.Format(Format.Culture, Strings.Themes_AndMore, shown, names.Count - NamesInQuestion);
    }

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task RemoveAsync(StickThemeRow? row)
    {
        if (Target is not { } t || row is null) return;
        if (!dialogs.ConfirmDanger(string.Format(Format.Culture, Strings.Themes_RemoveQuestion, row.Name), Strings.Apps_RemoveButton)) return;
        await WriteAsync(t, Strings.Themes_Removing, false, async (_, _) =>
            string.Format(Format.Culture, Strings.Themes_Removed, row.Name, await backend.RemoveAsync(t.Root, row.Theme)));
    }
}
