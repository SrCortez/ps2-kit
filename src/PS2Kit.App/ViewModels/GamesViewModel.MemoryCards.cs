using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.ViewModels;

/// <summary>"Memory cards…": the window of the virtual memory cards of the drive of the screen.</summary>
public sealed partial class GamesViewModel
{
    private bool CanUseMemoryCards() => CanUseDrive() && _memoryCards is not null && !IsNetworkLibrary;

    [RelayCommand(CanExecute = nameof(CanUseMemoryCards))]
    private async Task MemoryCardsAsync()
    {
        if (Target is not { } t || _memoryCards is null) return;
        IsPanelBusy = true;
        try
        {
            var vm = new MemoryCardsViewModel(t.Root, _memoryCards, _dialogs, exFat: t.FileSystem == TargetFileSystem.ExFat);
            var load = vm.LoadAsync();
            _dialogs.ShowMemoryCards(vm);
            await load;
            await vm.WaitIdleAsync();
            // A card written or brought shows in the list of cards of "Configurar…": read the stick again.
            if (vm.ChangedStick && SameRoot(Target, t)) await RescanAsync();
        }
        finally
        {
            IsPanelBusy = false;
        }
    }
}
