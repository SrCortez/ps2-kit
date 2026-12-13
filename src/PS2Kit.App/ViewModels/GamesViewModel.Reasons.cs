using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.Drive;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Jogos": what an empty list says and why a button is off. Every <c>...DisabledReason</c> is built from the same
/// conditions as the command's <c>CanExecute</c> (empty when the command works) and is raised whenever the command
/// reports that its state may have changed, so the tooltip on the disabled button is never stale.
/// </summary>
public sealed partial class GamesViewModel
{
    // ---- empty lists ----

    /// <summary>Over "Jogos no pendrive" when it has no row; empty otherwise (a filter that hides everything has <see cref="FilterEmptyText"/>).</summary>
    public string InstalledEmptyText =>
        Installed.Count > 0 || IsUsingDrive ? ""
        : HasDrive ? Strings.Games_InstalledEmpty
        : Strings.Games_InstalledEmptyNoDrive;

    /// <summary>Over "Para adicionar" when it has no row; empty otherwise.</summary>
    public string PendingEmptyText => Pending.Count == 0 ? Strings.Games_PendingEmpty : "";

    // ---- why a button is off ----

    /// <summary>No drive, or the drive is in use; empty when drive actions can run (the same test as <c>CanUseDrive</c>).</summary>
    private string DriveReason() => !HasDrive ? Strings.Reason_NoDrive : !IsIdle ? Strings.Reason_Busy : "";

    private string SelectedReason() => DriveReason() is { Length: > 0 } drive ? drive : Selected is null ? Strings.Reason_ChooseGame : "";

    private string PanelReason(Func<InstalledGameViewModel, string> kindReason) =>
        SelectedReason() is { Length: > 0 } reason ? reason : kindReason(Selected!);

    public string AddToDriveDisabledReason =>
        DriveReason() is { Length: > 0 } drive ? drive
        : Pending.Any(p => p.CanAdd) ? ""
        : Pending.Count == 0 ? Strings.Reason_NothingToAdd
        : Strings.Reason_NothingReady;

    public string AddFilesDisabledReason => DriveReason();
    public string AddFolderDisabledReason => DriveReason();
    public string ReadFromDiscDisabledReason => DriveReason();
    public string RefreshDisabledReason => DriveReason();
    public string FillArtDisabledReason => DriveReason();
    public string ImportArtFolderDisabledReason => DriveReason();
    public string FixNamesDisabledReason => DriveReason();
    public string LeftoversDisabledReason => DriveReason();
    public string CheckDriveDisabledReason => DriveReason();
    /// <summary>Same test as <c>CanExportList</c>: it needs games in the list and no panel action working.</summary>
    public string ExportListDisabledReason =>
        Installed.Count == 0 ? (HasDrive ? Strings.Reason_NoGamesToExport : Strings.Reason_NoDrive)
        : IsPanelBusy ? Strings.Reason_Busy
        : "";
    public string RenameDisabledReason => SelectedReason();
    public string DeleteDisabledReason => SelectedReason();

    public string HashDisabledReason => PanelReason(g => g.IsPs1 ? Strings.Reason_NotForPs1 : "");

    public string ConvertDisabledReason => PanelReason(g =>
        g.IsPs1 ? Strings.Reason_NotForPs1
        : g.Model.Storage is GameStorage.IsoCd or GameStorage.IsoDvd ? ""
        : Strings.Reason_ConvertOnlyIso);

    /// <summary>Same test as <c>CanConvertMany</c>.</summary>
    public string ConvertManyDisabledReason =>
        DriveReason() is { Length: > 0 } drive ? drive : Installed.Any(IsWholeGame) ? "" : Strings.ConvertMany_Nothing;

    public string ConfigureDisabledReason => PanelReason(g =>
        g.IsPs1 ? Strings.Reason_NotForPs1
        : g.Model.Code is null ? Strings.Config_NoCode
        : "");

    public string CheatsDisabledReason => PanelReason(g =>
        g.IsPs1 ? Strings.Reason_NotForPs1
        : g.Model.Code is null ? Strings.Cheats_NoCode
        : "");

    private void WatchReasons()
    {
        Watch(AddToDriveCommand, nameof(AddToDriveDisabledReason));
        Watch(AddFilesCommand, nameof(AddFilesDisabledReason));
        Watch(AddFolderCommand, nameof(AddFolderDisabledReason));
        Watch(ReadFromDiscCommand, nameof(ReadFromDiscDisabledReason));
        Watch(RefreshCommand, nameof(RefreshDisabledReason));
        Watch(FillArtCommand, nameof(FillArtDisabledReason));
        Watch(ImportArtFolderCommand, nameof(ImportArtFolderDisabledReason));
        Watch(FixNamesCommand, nameof(FixNamesDisabledReason));
        Watch(LeftoversCommand, nameof(LeftoversDisabledReason));
        Watch(CheckDriveCommand, nameof(CheckDriveDisabledReason));
        Watch(ExportListCommand, nameof(ExportListDisabledReason));
        Watch(RenameCommand, nameof(RenameDisabledReason));
        Watch(DeleteCommand, nameof(DeleteDisabledReason));
        Watch(HashCommand, nameof(HashDisabledReason));
        Watch(ConvertCommand, nameof(ConvertDisabledReason));
        Watch(ConvertManyCommand, nameof(ConvertManyDisabledReason));
        Watch(ConfigureCommand, nameof(ConfigureDisabledReason));
        Watch(CheatsCommand, nameof(CheatsDisabledReason));
        Installed.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(InstalledEmptyText));
            ConvertManyCommand.NotifyCanExecuteChanged();
        };
        Pending.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(PendingEmptyText));
            OnPropertyChanged(nameof(AddToDriveDisabledReason));
        };
    }

    private void Watch(IRelayCommand command, string reason) => command.CanExecuteChanged += (_, _) => OnPropertyChanged(reason);

    /// <summary>
    /// The header of the closed "Opções de gravação" box: what will be written, e.g. "OPL novo · ISO inteira · nomes novos".
    /// "Gravar como ZSO" and "OPL antigo" exclude each other, so the layout part says one thing.
    /// </summary>
    public string OptionsSummary
    {
        get
        {
            var opl = OldOpl ? Strings.Games_OptOplOld : Strings.Games_OptOplNew;
            var layout = Zso ? Strings.Games_OptZso : OldOpl ? Strings.Games_OptParts : Strings.Games_OptWhole;
            var names = NewNames ? Strings.Games_OptNamesNew : Strings.Games_OptNamesOld;
            return string.Format(Format.PtBr, Strings.Games_OptionsSummary, $"{opl} · {layout} · {names}");
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(OldOpl) or nameof(Zso) or nameof(NewNames)) OnPropertyChanged(nameof(OptionsSummary));
        if (e.PropertyName is nameof(HasDrive) or nameof(IsUsingDrive)) OnPropertyChanged(nameof(InstalledEmptyText));
    }
}
