using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.Check;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.ViewModels;

/// <summary>"Verificar pendrive…": reads the drive of the screen and lists what is out of the OPL layout.</summary>
public sealed partial class GamesViewModel
{
    /// <summary>Reads a drive or folder. Replaced in tests.</summary>
    internal Func<string, CheckReport> DriveCheck { get; set; } = CheckWithVolume;

    /// <summary>Applies one fix. Replaced in tests.</summary>
    internal Action<string, CheckFix> DriveCheckFix { get; set; } = (root, fix) => DriveCheckFixer.Apply(root, fix);

    /// <summary>A drive root gets its file system judged too; a test folder does not.</summary>
    internal static CheckReport CheckWithVolume(string root) =>
        DriveChecker.Check(root, new CheckOptions(DriveChecker.ReadVolume(root)));

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task CheckDriveAsync()
    {
        if (Target is not { } t) return;
        GameCode? convert = null;
        IsPanelBusy = true;
        try
        {
            var vm = new DriveCheckViewModel(t.Root, DriveCheck, DriveCheckFix, _dialogs.Confirm)
            {
                RepairUl = () => RunUlRepairAsync(t),
                FindUlUndo = () => _backend.LatestUlRepair(t.Root),
                UndoUl = info => RunUlUndoAsync(t, info),
            };
            var first = vm.RecheckAsync();
            _dialogs.ShowDriveCheck(vm);
            await first;
            if (vm.FixedAny && SameRoot(Target, t))
            {
                var reread = await RescanAsync();
                SetStatusAfter(reread, Strings.Check_Fixed);
            }
            else if (vm.ConvertToIso is not null && SameRoot(Target, t))
            {
                await RescanAsync();   // the list must be the drive of now before the game is looked for
            }
            convert = vm.ConvertToIso;
        }
        finally
        {
            IsPanelBusy = false;
        }

        // "Voltar para ISO" asked from the check: the same question, progress and Cancelar as the button of the screen.
        if (convert is { } code && SameRoot(Target, t))
        {
            var row = Installed.FirstOrDefault(g => g.Model.Storage == GameStorage.Ul && g.Model.Code?.Value == code.Value);
            if (row is null) SetStatus(StickGameEdits.MissingGameText, isError: true);
            else await ConvertGamesAsync([row]);
        }
    }
}
