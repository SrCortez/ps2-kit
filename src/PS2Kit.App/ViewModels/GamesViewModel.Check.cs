using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.Check;

namespace PS2Kit.App.ViewModels;

/// <summary>"Verificar pendrive…": reads the drive of the screen and lists what is out of the OPL layout.</summary>
public sealed partial class GamesViewModel
{
    /// <summary>Reads a drive or folder. Replaced in tests.</summary>
    internal Func<string, CheckReport> DriveCheck { get; set; } = CheckWithVolume;

    /// <summary>Applies one fix. Replaced in tests.</summary>
    internal Action<string, CheckFix> DriveCheckFix { get; set; } = DriveCheckFixer.Apply;

    /// <summary>A drive root gets its file system judged too; a test folder does not.</summary>
    internal static CheckReport CheckWithVolume(string root) =>
        DriveChecker.Check(root, new CheckOptions(DriveChecker.ReadVolume(root)));

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task CheckDriveAsync()
    {
        if (Target is not { } t) return;
        IsPanelBusy = true;
        try
        {
            var vm = new DriveCheckViewModel(t.Root, DriveCheck, DriveCheckFix, _dialogs.Confirm);
            var first = vm.RecheckAsync();
            _dialogs.ShowDriveCheck(vm);
            await first;
            if (vm.FixedAny && SameRoot(Target, t))
            {
                var reread = await RescanAsync();
                SetStatusAfter(reread, Strings.Check_Fixed);
            }
        }
        finally
        {
            IsPanelBusy = false;
        }
    }
}
