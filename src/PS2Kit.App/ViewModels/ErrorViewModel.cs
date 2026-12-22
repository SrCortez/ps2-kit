using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Services;

namespace PS2Kit.App.ViewModels;

/// <summary>The error window: the four parts word for word, a button that copies them and one that opens the record folder.</summary>
public sealed partial class ErrorViewModel(ErrorInfo info, string logFolder, IShellService? shell = null, Action<string>? copy = null) : ObservableObject
{
    private readonly IShellService _shell = shell ?? new ShellService();

    public string What => info.What;
    public string Safe => info.Safe;
    public string Do => info.Do;
    public string Details => info.Details;
    public bool HasSafe => !string.IsNullOrWhiteSpace(info.Safe);

    /// <summary>The four parts with their titles and the program version, as put on the clipboard.</summary>
    public string CopyText => string.Format(Format.Culture, Strings.Failure_CopyText, info.What, info.Safe, info.Do, info.Details)
        + Environment.NewLine + string.Format(Format.Culture, Strings.Failure_CopyVersion, AppInfo.Version);

    [ObservableProperty] public partial string? CopyStatus { get; private set; }

    [RelayCommand]
    private void Copy()
    {
        try
        {
            (copy ?? System.Windows.Clipboard.SetText)(CopyText);
            CopyStatus = Strings.Failure_Copied;
        }
        catch (Exception)
        {
            // Another program may hold the clipboard, and that must not take the error away from the user.
            CopyStatus = Strings.Failure_CopyFailed;
        }
    }

    [RelayCommand]
    private void OpenLogFolder() => _shell.OpenFolder(logFolder);
}
