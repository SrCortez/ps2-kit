using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PS2Kit.App.ViewModels;

/// <summary>The licenses window: the whole text, and a button that puts it on the clipboard.</summary>
public sealed partial class LicensesViewModel(string text, Action<string>? copy = null) : ObservableObject
{
    public string Text => text;

    [ObservableProperty] public partial string? CopyStatus { get; private set; }

    [RelayCommand]
    private void Copy()
    {
        try
        {
            (copy ?? System.Windows.Clipboard.SetText)(text);
            CopyStatus = Strings.Licenses_Copied;
        }
        catch (Exception)
        {
            // Another program may hold the clipboard; the text stays on screen to be copied by hand.
            CopyStatus = Strings.Licenses_CopyFailed;
        }
    }
}
