using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Services;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Correções prontas…" (stage 16): the window that copies the fixes of a pack the person downloaded to the folder of a
/// PS1 game on the stick. Hidden while <see cref="PendingFeatures.Ps1Fixes"/> is off; closed in the network library.
/// </summary>
public sealed partial class GamesViewModel
{
    private readonly bool _ps1Fixes;

    /// <summary>The button shows only with the function on and one PS1 game of the stick chosen.</summary>
    public bool ShowPs1Fixes => _ps1Fixes && Selected is { IsPs1: true };

    private bool CanPs1Fixes() => _ps1Fixes && CanUseDrive() && !IsNetworkLibrary && Selected is { IsPs1: true };

    public string Ps1FixesDisabledReason => PanelReason(g => g.IsPs1 ? NetReason(TargetAction.Ps1) : Strings.Fix_OnlyPs1);

    /// <summary>Opens the window; the tab stays busy while it is open, and reads the stick again when it wrote there.</summary>
    [RelayCommand(CanExecute = nameof(CanPs1Fixes))]
    private async Task Ps1FixesAsync()
    {
        // Asked again here: hidden, nothing reaches the window, not even a direct call.
        if (!CanPs1Fixes() || Target is not { } t || Selected is not { IsPs1: true } row) return;
        IsPanelBusy = true;
        try
        {
            var vm = new Ps1FixesViewModel(row.Title, Ps1FixPorts(t, row.Model), _dialogs);
            var load = vm.LoadAsync();
            _dialogs.ShowPs1Fixes(vm);
            await load;
            await vm.WaitIdleAsync();
            if (vm.ChangedStick && SameRoot(Target, t)) await RescanAsync(StickExam.KeyOf(row.Model));
        }
        finally
        {
            IsPanelBusy = false;
        }
    }

    /// <summary>
    /// What the window may do: read the pack, and read or write the game's folders on the drive it was opened on. A drive
    /// that changed meanwhile is refused with the text of a stick taken out.
    /// </summary>
    private Ps1FixesPorts Ps1FixPorts(DriveTarget t, InstalledGame game) => new(
        (folder, ct) => Task.Run(() => _backend.ReadPs1FixPack(folder, ct), ct),
        pack => _backend.MatchPs1Fixes(pack, game),
        () => OnDrive(t, () => _backend.Ps1FixStatus(t.Root, game)),
        match => OnDrive(t, () => _backend.PlanPs1Fix(t.Root, game, match)),
        (plan, ct) => OnDrive(t, () => { _backend.ApplyPs1Fix(t.Root, game, plan, ct); return true; }),
        () => OnDrive(t, () => _backend.UndoPs1Fix(t.Root, game)),
        _backend.LoadPs1FixesFolder,
        _backend.SavePs1FixesFolder);

    private Task<T> OnDrive<T>(DriveTarget t, Func<T> work) =>
        SameRoot(Target, t) ? Task.Run(work) : Task.FromException<T>(new StickEditException(StickGameEdits.StickMissingText));
}
