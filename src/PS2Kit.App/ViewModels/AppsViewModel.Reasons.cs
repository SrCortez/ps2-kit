using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Apps;

namespace PS2Kit.App.ViewModels;

/// <summary>"Apps": what the empty list says and why a button is off (empty text when the button works; same conditions as <c>CanUseDrive</c>).</summary>
public sealed partial class AppsViewModel
{
    /// <summary>The app chosen in "No pendrive" (two-way with the list).</summary>
    [ObservableProperty] public partial StickAppRow? SelectedStick { get; set; }

    /// <summary>Over "No pendrive" when it has no row; empty otherwise.</summary>
    public string StickEmptyText =>
        OnStick.Count > 0 || IsBusy ? ""
        : HasDrive ? Strings.Apps_StickEmpty
        : Strings.Apps_StickEmptyNoDrive;

    private string DriveReason() => !HasDrive ? Strings.Reason_NoDrive : !IsIdle ? Strings.Reason_Busy : "";

    public string CheckNowDisabledReason => DriveReason();
    public string InstallDisabledReason => DriveReason();
    public string InstallLocalDisabledReason => DriveReason();
    public string BuildKitDisabledReason => DriveReason();

    public string UpdateDisabledReason =>
        DriveReason() is { Length: > 0 } drive ? drive
        : SelectedStick is null ? Strings.Reason_ChooseApp
        : SelectedStick.CanUpdate ? ""
        : SelectedStick.App.State == AppState.NewerThanTested ? Strings.Reason_NewerThanTested
        : Strings.Reason_NoUpdate;

    public string RemoveDisabledReason =>
        DriveReason() is { Length: > 0 } drive ? drive
        : SelectedStick is null ? Strings.Reason_ChooseApp
        : "";

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not (nameof(HasDrive) or nameof(IsIdle) or nameof(IsBusy) or nameof(SelectedStick))) return;
        OnPropertyChanged(nameof(StickEmptyText));
        OnPropertyChanged(nameof(CheckNowDisabledReason));
        OnPropertyChanged(nameof(InstallDisabledReason));
        OnPropertyChanged(nameof(InstallLocalDisabledReason));
        OnPropertyChanged(nameof(BuildKitDisabledReason));
        OnPropertyChanged(nameof(UpdateDisabledReason));
        OnPropertyChanged(nameof(RemoveDisabledReason));
    }
}
