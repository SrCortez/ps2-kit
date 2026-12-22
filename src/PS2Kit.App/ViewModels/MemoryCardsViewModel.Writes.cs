using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// What writes a card on the stick: "Importar save…" and "Voltar ao cartão anterior". Hidden while
/// <see cref="PendingFeatures.MemoryCardWrites"/> is off (the Release build until the test on a PS2): no button, the commands
/// never run, and even a forced call returns before asking anything.
/// </summary>
public sealed partial class MemoryCardsViewModel
{
    private IReadOnlyList<McStuck> _recover = [];

    /// <summary>The buttons that write a card are on the window.</summary>
    public bool ShowWrites => _pending.MemoryCardWrites;

    /// <summary>Why "Importar save…" is off (a card with a damaged save or an interrupted write); null otherwise.</summary>
    [ObservableProperty] public partial string? ImportDisabledReason { get; private set; }

    /// <summary>Why "Voltar ao cartão anterior" is off; null when it is on.</summary>
    [ObservableProperty] public partial string? PreviousDisabledReason { get; private set; }

    /// <summary>A card that a stopped write left only as its kept copy (<see cref="Strings.Mc_Recover"/>); null when none.</summary>
    [ObservableProperty] public partial string? RecoverText { get; private set; }

    partial void OnRecoverListed(IReadOnlyList<McStuck> cards)
    {
        _recover = cards;
        RecoverText = cards.Count == 0 ? null : cards[0] switch
        {
            { Kind: McStuckKind.SwapUnfinished } c => string.Format(Format.Culture, Strings.Mc_RecoverSwap, c.Name),
            { Kind: McStuckKind.ExtraCopy } c => string.Format(Format.Culture, Strings.Mc_RecoverExtra, c.Name, c.ExtraName),
            var c => string.Format(Format.Culture, Strings.Mc_Recover, c.Name),   // no .bin: the card is not in the list
        };
    }

    /// <summary>The chosen card has a swap left half way: nothing writes it until "Voltar ao cartão anterior" finishes it.</summary>
    private bool ChosenIsStuck() =>
        Current is { } c && _recover.Any(s => string.Equals(s.Name, c.Name, StringComparison.OrdinalIgnoreCase));

    partial void OnCardRead() => RefreshWrites();
    partial void OnIsBusyChanged(bool value) => RefreshWrites();
    partial void OnCurrentChanged(MemoryCardContents? value) => RefreshWrites();

    private void RefreshWrites()
    {
        ImportDisabledReason = ChosenIsStuck() ? Strings.Mc_ErrSwapPending
            : Current is { CanWrite: false } c ? (c.Interrupted ? Strings.Mc_ErrInterruptedWrite : Strings.Mc_ErrHasDamagedSaves) : null;
        PreviousDisabledReason = RestoreTarget() is null ? Strings.Mc_NoPreviousReason : null;
        ImportCommand.NotifyCanExecuteChanged();
        RestorePreviousCommand.NotifyCanExecuteChanged();
    }

    // ---- import ----

    private bool CanImport() => _pending.MemoryCardWrites && !IsBusy && Current is { CanWrite: true } && !ChosenIsStuck();

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task ImportAsync()
    {
        if (!CanImport() || Current is not { } card) return;
        var path = _dialogs.PickFile(Strings.Mc_ImportTitle, Strings.Mc_ImportFilter);
        if (path is null) return;

        McIncoming incoming;
        try
        {
            incoming = await _backend.InspectAsync(path, CancellationToken.None);
        }
        catch (MemoryCardException e)
        {
            SetMessage(MemoryCardText.For(e, _pending.MemoryCardWrites), true);
            return;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            SetMessage(ErrorReporter.BannerOrWindow(_dialogs, e, Strings.Mc_ImportFailed), true);
            return;
        }

        // Same card still chosen? The question names it, so it must be the one written.
        if (!ReferenceEquals(Current, card)) return;
        var name = string.IsNullOrWhiteSpace(incoming.Title) ? incoming.Folder : incoming.Title;
        var existing = Saves.FirstOrDefault(s => s.Folder == incoming.Folder);
        var question = existing is null
            ? string.Format(Format.Culture, Strings.Mc_ImportConfirm, name, card.Name)
            : string.Format(Format.Culture, Strings.Mc_ReplaceConfirm, name, card.Name, existing.DateText);
        if (!_dialogs.Confirm(question)) return;

        await RunAsync(Strings.Mc_Importing, Strings.Mc_ImportFailed, async () =>
        {
            ChangedStick = true;   // even a refused write may have touched the VMC folder: the Jogos tab reads it again
            await _backend.ImportAsync(_root, card.Name, card.Fingerprint, path, existing is not null, CancellationToken.None);
            await OpenAndTrack(Strings.Mc_Imported);
        });
    }

    // ---- previous card ----

    /// <summary>The card a swap applies to: one left half way first (the chosen one, else the first), else the chosen card when it has a kept one.</summary>
    private string? RestoreTarget() => StuckTarget()?.Name ?? (Current is { PreviousDate: not null } c
        && string.Equals(c.Name, SelectedCard?.Entry.Name, StringComparison.OrdinalIgnoreCase) ? c.Name : null);

    private McStuck? StuckTarget()
    {
        var chosen = SelectedCard?.Entry.Name;
        return _recover.FirstOrDefault(s => string.Equals(s.Name, chosen, StringComparison.OrdinalIgnoreCase)) ?? _recover.FirstOrDefault();
    }

    private bool CanRestore() => _pending.MemoryCardWrites && !IsBusy && RestoreTarget() is not null;

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestorePreviousAsync()
    {
        if (!CanRestore() || RestoreTarget() is not { } target) return;
        string question;
        if (StuckTarget() is not null) question = string.Format(Format.Culture, Strings.Mc_RecoverConfirm, target);
        else
        {
            var date = Current is { PreviousDate: { } d } ? d.ToLocalTime().ToString("g", Format.Culture) : Strings.Mc_NoDate;
            question = string.Format(Format.Culture, Strings.Mc_PreviousConfirm, target, date);
        }
        if (!_dialogs.Confirm(question)) return;

        await RunAsync(Strings.Mc_Importing, Strings.Mc_PreviousFailed, async () =>
        {
            ChangedStick = true;
            var extra = await _backend.RestorePreviousAsync(_root, target);
            await LoadAsync(target, extra is null ? Strings.Mc_PreviousDone : string.Format(Format.Culture, Strings.Mc_RecoverExtraDone, extra));
        });
    }
}
