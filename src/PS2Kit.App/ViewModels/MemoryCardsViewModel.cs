using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Services;
using PS2Kit.Core.Client;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.ViewModels;

/// <summary>A card of the "Cartão" box: its name and size, or that it does not open.</summary>
public sealed record McCardRow(VmcEntry Entry, string Text)
{
    /// <summary>What a screen reader says for the item: the text alone, not the record.</summary>
    public override string ToString() => Text;
}

/// <summary>A save of the list. <see cref="Game"/>: the name in the title base, else the title of its icon.sys, else the folder.</summary>
public sealed record McSaveRow(McSave Save, string Game, string Title, string SizeText, string DateText, string Folder, bool CanExport);

/// <summary>
/// The "Memory cards do pendrive" window: the cards of <c>VMC</c>, the saves of the chosen one, and what can be done with them.
/// Reading never changes a card. Everything that writes a card on the stick is behind <see cref="PendingFeatures.MemoryCardWrites"/>.
/// </summary>
public sealed partial class MemoryCardsViewModel : ObservableObject
{
    private readonly string _root;
    private readonly IMemoryCardBackend _backend;
    private readonly IDialogService _dialogs;
    private readonly PendingFeatures _pending;
    private Task<ITitleLookup?>? _titles;
    private int _generation;
    private bool _loading;
    private readonly List<Task> _opens = [];

    /// <param name="exFat">The stick is exFAT: the window repeats the note of <see cref="VmcStore.ExFatText"/>.</param>
    public MemoryCardsViewModel(string root, IMemoryCardBackend backend, IDialogService dialogs, PendingFeatures? pending = null, bool exFat = false)
    {
        _root = root;
        _backend = backend;
        _dialogs = dialogs;
        _pending = pending ?? PendingFeatures.Current;
        ExFatNote = exFat ? VmcStore.ExFatText : null;
    }

    /// <summary>On an exFAT stick the OPL may refuse a virtual card; null otherwise.</summary>
    public string? ExFatNote { get; }

    public ObservableCollection<McCardRow> Cards { get; } = [];
    public ObservableCollection<McSaveRow> Saves { get; } = [];

    /// <summary>Changing it reads the other card; an answer that comes after another choice is dropped.</summary>
    [ObservableProperty] public partial McCardRow? SelectedCard { get; set; }

    partial void OnSelectedCardChanged(McCardRow? value)
    {
        if (!_loading) Track(OpenSelectedAsync());
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial McSaveRow? SelectedSave { get; set; }

    /// <summary>The card as last read: what a write must find unchanged on the stick.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial MemoryCardContents? Current { get; private set; }

    /// <summary>"Livre: 7.412 KB de 8.001 KB"; empty while no card is open.</summary>
    [ObservableProperty] public partial string FreeText { get; private set; } = "";

    /// <summary>Over the list: no card on the stick, or an empty card; null otherwise.</summary>
    [ObservableProperty] public partial string? EmptyText { get; private set; }

    [ObservableProperty] public partial string? Message { get; private set; }
    [ObservableProperty] public partial bool MessageIsError { get; private set; }

    /// <summary>A save or card is being written: the window does not close and no other action starts.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>The title of the progress bar while <see cref="IsBusy"/>.</summary>
    [ObservableProperty] public partial string? BusyText { get; private set; }

    /// <summary>Whatever the stick held changed (a card was written): the Jogos tab reads it again after the window closes.</summary>
    public bool ChangedStick { get; private set; }

    private void SetMessage(string? text, bool isError = false)
    {
        Message = text;
        MessageIsError = isError && text is not null;
    }

    /// <summary>Waits for every card reading started so far (for tests).</summary>
    internal Task WaitIdleAsync() => Task.WhenAll(_opens.ToArray());

    private void Track(Task t) => _opens.Add(t);

    /// <summary>Lists the cards and opens the first one.</summary>
    public Task LoadAsync() => LoadAsync(null, null);

    /// <summary>Lists the cards again and opens <paramref name="select"/> (else the first); <paramref name="doneMessage"/> is shown after.</summary>
    private async Task LoadAsync(string? select, string? doneMessage)
    {
        _loading = true;
        try
        {
            Cards.Clear();
            IReadOnlyList<VmcEntry> list;
            try
            {
                (list, var recover) = await Task.Run(() => (_backend.Cards(_root), _pending.MemoryCardWrites ? _backend.CardsToRecover(_root) : Array.Empty<McStuck>()));
                OnRecoverListed(recover);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                SetMessage(ErrorReporter.Banner(e, Strings.Mc_ReadFailed), true);
                return;
            }
            foreach (var c in list) Cards.Add(Row(c));
            SelectedCard = Cards.FirstOrDefault(c => string.Equals(c.Entry.Name, select, StringComparison.OrdinalIgnoreCase)) ?? Cards.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }
        await OpenAndTrack(doneMessage);
    }

    /// <summary>The cards a stopped write left under another name (only looked for where writes are on).</summary>
    partial void OnRecoverListed(IReadOnlyList<McStuck> cards);

    private Task OpenAndTrack(string? doneMessage)
    {
        var t = OpenSelectedAsync(doneMessage);
        Track(t);
        return t;
    }

    private static McCardRow Row(VmcEntry c) =>
        new(c, c.Valid ? string.Format(Format.Culture, Strings.Mc_CardItem, c.Name, c.SizeMb) : string.Format(Format.Culture, Strings.Mc_CardItemBroken, c.Name));

    private async Task OpenSelectedAsync(string? doneMessage = null)
    {
        var generation = ++_generation;
        var row = SelectedCard;
        Saves.Clear();
        SelectedSave = null;
        Current = null;
        FreeText = "";
        EmptyText = null;
        if (row is null)
        {
            EmptyText = Cards.Count == 0 ? Strings.Mc_NoCards : null;
            SetMessage(doneMessage);
            return;
        }
        SetMessage(Strings.Mc_Reading);
        try
        {
            var contents = await _backend.OpenAsync(_root, row.Entry.Name, CancellationToken.None);
            var titles = await TitlesAsync();
            if (generation != _generation) return;
            Current = contents;
            foreach (var s in contents.Saves) Saves.Add(SaveRow(s, titles));
            FreeText = string.Format(Format.Culture, Strings.Mc_Free, contents.FreeKb.ToString("N0", Format.Culture), contents.TotalKb.ToString("N0", Format.Culture));
            EmptyText = Saves.Count == 0 ? Strings.Mc_NoSaves : null;
            SetMessage(doneMessage);
        }
        catch (MemoryCardException e)
        {
            if (generation == _generation) SetMessage(MemoryCardText.For(e, _pending.MemoryCardWrites), true);
        }
        catch (StickEditException e)
        {
            if (generation == _generation) SetMessage(ErrorReporter.DoText(e), true);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (generation == _generation) SetMessage(ErrorReporter.BannerOrWindow(_dialogs, e, Strings.Mc_ReadFailed), true);
        }
        finally
        {
            if (generation == _generation) OnCardRead();
        }
    }

    /// <summary>Called after each reading of the chosen card (the write commands refresh here).</summary>
    partial void OnCardRead();

    /// <summary>The title base, loaded once; a failure only means no names from it.</summary>
    private Task<ITitleLookup?> TitlesAsync() => _titles ??= LoadTitlesAsync();

    private async Task<ITitleLookup?> LoadTitlesAsync()
    {
        try { return await _backend.TitlesAsync(CancellationToken.None); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    private static McSaveRow SaveRow(McSave s, ITitleLookup? titles)
    {
        string? fromBase = null;
        if (s.Code is { } code && titles is not null)
        {
            try { fromBase = titles.Find(code); }
            catch (Exception e) when (e is IOException or InvalidOperationException) { fromBase = null; }
        }
        var game = !string.IsNullOrWhiteSpace(fromBase) ? fromBase : !string.IsNullOrWhiteSpace(s.Title) ? s.Title : s.Folder;
        if (s.Damaged) game = $"{game} {Strings.Mc_SaveBroken}";
        var date = s.Modified is { } m ? m.ToLocalTime().ToString("g", Format.Culture) : Strings.Mc_NoDate;
        var size = string.Format(Format.Culture, Strings.Mc_SizeKb, s.SizeKb.ToString("N0", Format.Culture));
        return new McSaveRow(s, game, s.Title ?? "", size, date, s.Folder, !s.Damaged && !s.HasFolders);
    }

    // ---- export ----

    private bool CanExport() => !IsBusy && Current is not null && SelectedSave is { CanExport: true };

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        if (SelectedSave is not { CanExport: true } save || Current is not { } card) return;
        var destination = _dialogs.PickSaveFile(Strings.Mc_ExportTitle, MemoryCardStore.SuggestedFileName(save.Folder), Strings.Mc_ExportFilter);
        if (destination is null) return;
        await RunAsync(Strings.Mc_Exporting, Strings.Mc_ExportFailed, async () =>
        {
            await _backend.ExportAsync(_root, card.Name, save.Folder, destination, CancellationToken.None);
            SetMessage(string.Format(Format.Culture, Strings.Mc_Exported, destination));
        });
    }

    /// <summary>One action with the bar on and every error turned into the window's message.</summary>
    private async Task RunAsync(string busyText, string failedText, Func<Task> work)
    {
        IsBusy = true;
        BusyText = busyText;
        SetMessage(null);
        try
        {
            await work();
        }
        catch (MemoryCardException e)
        {
            SetMessage(MemoryCardText.For(e, _pending.MemoryCardWrites), true);
        }
        catch (StickEditException e)
        {
            SetMessage(ErrorReporter.DoText(e), true);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            SetMessage(ErrorReporter.BannerOrWindow(_dialogs, e, failedText), true);
        }
        finally
        {
            IsBusy = false;
            BusyText = null;
        }
    }
}
