using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Trazer do PCSX2…" writes a new card on the stick, so it is behind <see cref="PendingFeatures.MemoryCardWrites"/> like the
/// import. "Levar para o PCSX2…" only writes the file chosen on the computer and is always there.
/// </summary>
public sealed partial class MemoryCardsViewModel
{
    private const int MaxCardName = 31;   // the limit of VmcStore.NameProblem
    private string? _bringPath;

    /// <summary>The strip with the name of the new card is open (a PCSX2 file was chosen).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmBringCommand))]
    public partial bool IsBringing { get; private set; }

    /// <summary>The name the brought card gets on the stick; suggested from the file, editable.</summary>
    [ObservableProperty] public partial string BringName { get; set; } = "";

    partial void OnIsBusyChanged(bool oldValue, bool newValue)
    {
        BringCommand.NotifyCanExecuteChanged();
        ConfirmBringCommand.NotifyCanExecuteChanged();
        SendCommand.NotifyCanExecuteChanged();
    }

    partial void OnCurrentChanged(MemoryCardContents? oldValue, MemoryCardContents? newValue)
    {
        SendDisabledReason = newValue is { CanWrite: false } c
            ? (c.Interrupted ? Strings.Mc_ErrInterruptedWrite : _pending.MemoryCardWrites ? Strings.Mc_ErrHasDamagedSaves : Strings.Mc_ErrHasDamagedSavesRead)
            : null;
        SendCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Why "Levar para o PCSX2…" is off for the chosen card; null otherwise.</summary>
    [ObservableProperty] public partial string? SendDisabledReason { get; private set; }

    // ---- bring ----

    private bool CanBring() => _pending.MemoryCardWrites && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanBring))]
    private Task BringAsync()
    {
        if (!CanBring()) return Task.CompletedTask;
        var path = _dialogs.PickFile(Strings.Mc_BringTitle, Strings.Mc_BringFilter);
        if (path is null) return Task.CompletedTask;
        _bringPath = path;
        BringName = SuggestedName(path);
        IsBringing = true;
        SetMessage(null);
        return Task.CompletedTask;
    }

    /// <summary>The file name as a card name: accents dropped, only plain characters, at most 31; "Cartao" when nothing is left.</summary>
    internal static string SuggestedName(string path)
    {
        var plain = new StringBuilder();
        foreach (var ch in Path.GetFileNameWithoutExtension(path).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (ch is >= ' ' and <= '~' && "\\/:*?\"<>|".IndexOf(ch) < 0) plain.Append(ch);
        }
        var name = plain.ToString();
        if (name.Length > MaxCardName) name = name[..MaxCardName];
        name = name.Trim().TrimEnd('.').Trim();
        return name.Length == 0 || VmcStore.NameProblem(name) is not null ? Strings.Mc_BringDefaultName : name;
    }

    private bool CanConfirmBring() => _pending.MemoryCardWrites && IsBringing && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanConfirmBring))]
    private async Task ConfirmBringAsync()
    {
        if (!CanConfirmBring() || _bringPath is not { } path) return;
        var name = BringName.Trim();
        if (VmcStore.NameProblem(name) is { } problem) { SetMessage(problem, true); return; }
        if (Cards.Any(c => string.Equals(c.Entry.Name, name, StringComparison.OrdinalIgnoreCase))) { SetMessage(VmcStore.ExistsText, true); return; }
        if (_recover.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) { SetMessage(VmcStore.KeptCopyText, true); return; }

        await RunAsync(Strings.Mc_Bringing, Strings.Mc_BringFailed, async () =>
        {
            try
            {
                ChangedStick = true;
                await _backend.BringAsync(path, _root, name, CancellationToken.None);
            }
            catch (ArgumentException)
            {
                SetMessage(VmcStore.NameProblem(name) ?? Strings.Mc_BringFailed, true);
                return;
            }
            catch (InvalidOperationException)
            {
                SetMessage(Cards.Any(c => string.Equals(c.Entry.Name, name, StringComparison.OrdinalIgnoreCase)) ? VmcStore.ExistsText : VmcStore.KeptCopyText, true);
                return;
            }
            IsBringing = false;
            _bringPath = null;
            await LoadAsync(name, string.Format(Format.Culture, Strings.Mc_Brought, name));
        });
    }

    [RelayCommand]
    private void CancelBring()
    {
        IsBringing = false;
        _bringPath = null;
    }

    // ---- send ----

    private bool CanSend() => !IsBusy && Current is { CanWrite: true };

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (!CanSend() || Current is not { } card) return;
        var destination = _dialogs.PickSaveFile(Strings.Mc_SendTitle, card.Name + ".ps2", Strings.Mc_SendFilter);
        if (destination is null) return;
        await RunAsync(Strings.Mc_Sending, Strings.Mc_SendFailed, async () =>
        {
            await _backend.SendAsync(_root, card.Name, destination, CancellationToken.None);
            SetMessage(string.Format(Format.Culture, Strings.Mc_Sent, destination));
        });
    }
}
