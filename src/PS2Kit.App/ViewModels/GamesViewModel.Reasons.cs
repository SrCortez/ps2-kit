using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Services;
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
    public string ReadFromDiscDisabledReason => DriveReason() is { Length: > 0 } drive ? drive : NetReason(TargetAction.OtherSource);
    public string RefreshDisabledReason => DriveReason();
    public string FillArtDisabledReason => DriveReason();
    public string ImportArtFolderDisabledReason => DriveReason();
    public string FixNamesDisabledReason => DriveReason();
    public string LeftoversDisabledReason => DriveReason();
    public string CheckDriveDisabledReason => DriveReason();
    public string MemoryCardsDisabledReason => DriveReason() is { Length: > 0 } drive ? drive : NetReason(TargetAction.MemoryCards);
    /// <summary>Same test as <c>CanExportList</c>: it needs games in the list and no panel action working.</summary>
    public string ExportListDisabledReason =>
        Installed.Count == 0 ? (HasDrive ? Strings.Reason_NoGamesToExport : Strings.Reason_NoDrive)
        : IsPanelBusy ? Strings.Reason_Busy
        : "";
    public string RenameDisabledReason => PanelReason(NetGameReason);
    public string DeleteDisabledReason => PanelReason(NetGameReason);

    public string HashDisabledReason => PanelReason(g => g.IsPs1 ? Strings.Reason_NotForPs1 : "");

    // Every PS2 game converts: a whole one ISO ↔ ZSO, a split one back to ISO.
    public string ConvertDisabledReason => PanelReason(g => g.IsPs1 ? Strings.Reason_NotForPs1 : NetReason(TargetAction.Convert));

    /// <summary>Same test as <c>CanConvertMany</c>.</summary>
    public string ConvertManyDisabledReason =>
        DriveReason() is { Length: > 0 } drive ? drive
        : NetReason(TargetAction.Convert) is { Length: > 0 } net ? net
        : Installed.Any(IsWholeGame) ? "" : Strings.ConvertMany_Nothing;

    // A PS1 game has its own "Configurar…" window, code or not.
    public string ConfigureDisabledReason => PanelReason(g =>
        g.IsPs1 ? NetReason(TargetAction.Ps1)
        : g.Model.Code is null ? Strings.Config_NoCode
        : "");

    public string CheatsDisabledReason => PanelReason(g =>
        g.IsPs1 ? Strings.Reason_CheatsPs1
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
        Watch(MemoryCardsCommand, nameof(MemoryCardsDisabledReason));
        Watch(ExportListCommand, nameof(ExportListDisabledReason));
        Watch(RenameCommand, nameof(RenameDisabledReason));
        Watch(DeleteCommand, nameof(DeleteDisabledReason));
        Watch(HashCommand, nameof(HashDisabledReason));
        Watch(ConvertCommand, nameof(ConvertDisabledReason));
        Watch(ConvertManyCommand, nameof(ConvertManyDisabledReason));
        Watch(ConfigureCommand, nameof(ConfigureDisabledReason));
        Watch(CheatsCommand, nameof(CheatsDisabledReason));
        Watch(Ps1FixesCommand, nameof(Ps1FixesDisabledReason));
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
    /// The header of the closed "Opções de gravação" box: what will be written, e.g. "jogo inteiro · nome com o código".
    /// Games in parts have a naming of their own (ul.cfg), so nothing is said of the name then.
    /// </summary>
    public string OptionsSummary
    {
        get
        {
            var names = NewNames ? Strings.Games_OptNamesNew : Strings.Games_OptNamesOld;
            var text = OldOpl ? Strings.Games_OptParts : $"{(Zso ? Strings.Games_OptZso : Strings.Games_OptWhole)} · {names}";
            return string.Format(Format.Culture, Strings.Games_OptionsSummary, text);
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(OldOpl) or nameof(Zso) or nameof(NewNames))
        {
            OnPropertyChanged(nameof(OptionsSummary));
            OnPropertyChanged(nameof(WritesWhole));
            OnPropertyChanged(nameof(NamesWithCode));
            OnPropertyChanged(nameof(HowHint));
            OnPropertyChanged(nameof(NameHint));
        }
        if (e.PropertyName is nameof(HasDrive) or nameof(IsUsingDrive)) OnPropertyChanged(nameof(InstalledEmptyText));
    }
}
