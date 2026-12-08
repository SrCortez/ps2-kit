using System.ComponentModel;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// Why each button of the library card is off, for its tip (docs/interface.md, section 4). Each reason follows the same
/// conditions as the command's CanExecute, in the same order; empty while the button is on.
/// </summary>
public sealed partial class SettingsViewModel
{
    private string BusyOrNoLibrary =>
        IsOrganizing ? Strings.Reason_Busy
        : string.IsNullOrWhiteSpace(LibraryFolder) ? Strings.Reason_NoLibrary
        : "";

    public string ChooseLibraryDisabledReason => IsOrganizing ? Strings.Reason_Busy : "";

    public string OrganizeDisabledReason => BusyOrNoLibrary;

    public string UndoDisabledReason =>
        BusyOrNoLibrary is { Length: > 0 } first ? first : UndoCount > 0 ? "" : Strings.Reason_NoRenamesToUndo;

    public string UndoZsoDisabledReason =>
        BusyOrNoLibrary is { Length: > 0 } first ? first : ZsoUndoCount > 0 ? "" : Strings.Reason_NoZsoToUndo;

    /// <summary>The button only shows while there are leftovers, so the only reason left is a job in course.</summary>
    public string DeleteZsoLeftoversDisabledReason => BusyOrNoLibrary;

    private static readonly string[] ReasonSources =
        [nameof(IsOrganizing), nameof(LibraryFolder), nameof(UndoCount), nameof(ZsoUndoCount), nameof(ZsoLeftoversText)];

    private static readonly string[] Reasons =
    [
        nameof(ChooseLibraryDisabledReason), nameof(OrganizeDisabledReason), nameof(UndoDisabledReason),
        nameof(UndoZsoDisabledReason), nameof(DeleteZsoLeftoversDisabledReason),
    ];

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (Array.IndexOf(ReasonSources, e.PropertyName) < 0) return;
        foreach (var reason in Reasons) base.OnPropertyChanged(new PropertyChangedEventArgs(reason));
    }
}
