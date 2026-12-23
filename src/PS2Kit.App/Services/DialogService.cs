using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using PS2Kit.App.Errors;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Client;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using System.Windows.Controls;

namespace PS2Kit.App.Services;

/// <summary>Real Windows dialogs.</summary>
public sealed class DialogService : IDialogService
{
    private static Window? Owner => Application.Current is { } app ? OwnerAmong(app.Windows.OfType<Window>().ToList(), app.MainWindow) : null;

    /// <summary>
    /// The window a new dialog belongs to: the active one; with the program in the background (no window is active), the
    /// dialog opened last — it is modal, so the new one must sit over it, not over the main window behind it.
    /// </summary>
    internal static Window? OwnerAmong(IReadOnlyList<Window> windows, Window? main) =>
        windows.FirstOrDefault(w => w.IsActive)
        ?? windows.LastOrDefault(w => w.IsVisible && !ReferenceEquals(w, main))
        ?? main;

    public IReadOnlyList<string> PickIsoFiles()
    {
        var dialog = new OpenFileDialog { Title = Strings.Dialog_IsoTitle, Filter = Strings.Dialog_IsoFilter, Multiselect = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileNames : [];
    }

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    public OpticalDrive? PickOpticalDrive(IReadOnlyList<OpticalDrive> drives)
    {
        var (window, list) = OpticalWindow(drives, Owner);
        return window.ShowDialog() == true && list.SelectedIndex >= 0 ? drives[list.SelectedIndex] : null;
    }

    /// <summary>The "Qual leitor?" window, built in code, with the font and the colours of the theme like every other window.</summary>
    internal static (Window Window, ListBox List) OpticalWindow(IReadOnlyList<OpticalDrive> drives, Window? owner)
    {
        var list = new ListBox { ItemsSource = drives.Select(d => $"{d.Letter} {d.Label}".TrimEnd()).ToList(), SelectedIndex = 0, MinHeight = 80 };
        var ok = new Button { Content = Strings.Dialog_OpticalRead, IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Strings.Dialog_Cancel, IsCancel = true, MinWidth = 90 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var body = new StackPanel { Margin = new Thickness(16) };
        body.Children.Add(new TextBlock { Text = Strings.Dialog_OpticalWhich, Margin = new Thickness(0, 0, 0, 8) });
        body.Children.Add(list);
        body.Children.Add(buttons);
        var window = new Window
        {
            Title = Strings.Dialog_OpticalTitle, Content = body, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 320, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
        };
        // By reference, not by value: the colours change when Windows turns High Contrast on.
        window.SetResourceReference(Control.FontSizeProperty, "FontSizeBody");
        window.SetResourceReference(Control.ForegroundProperty, "BrushText");
        window.SetResourceReference(Control.BackgroundProperty, "BrushBackground");
        Views.WorkAreaFit.SetMode(window, Views.WorkAreaMode.Contain);
        ok.Click += (_, _) => window.DialogResult = true;
        list.MouseDoubleClick += (_, _) => { if (list.SelectedIndex >= 0) window.DialogResult = true; };
        return (window, list);
    }

    public string? PickImage()
    {
        var dialog = new OpenFileDialog { Title = Strings.Dialog_ImageTitle, Filter = Strings.Dialog_ImageFilter };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? PickFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? PickSaveFile(string title, string suggestedName, string filter)
    {
        var dialog = new SaveFileDialog { Title = title, FileName = suggestedName, Filter = filter, OverwritePrompt = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public void ShowArtPicker(ArtPickerViewModel picker)
    {
        var window = new ArtPickerView { DataContext = picker, Owner = Owner };
        window.ShowDialog();
    }

    /// <summary>
    /// The only place with a Windows message box: Yes/No questions and plain notices, all titled from the resource.
    /// <paramref name="owner"/> null means the active window.
    /// </summary>
    private static MessageBoxResult Box(string text, MessageBoxButton buttons, MessageBoxImage icon, MessageBoxResult defaultResult = MessageBoxResult.None, Window? owner = null)
    {
        owner ??= Owner;
        return owner is null
            ? MessageBox.Show(text, Strings.App_Title, buttons, icon, defaultResult)
            : MessageBox.Show(owner, text, Strings.App_Title, buttons, icon, defaultResult);
    }

    /// <summary>A plain notice with no window of ours: for the moments before the main window exists, or when the error window itself failed.</summary>
    public static void ShowPlain(string text, bool isError = false) =>
        Box(text, MessageBoxButton.OK, isError ? MessageBoxImage.Error : MessageBoxImage.Information);

    public bool Confirm(string message) => Box(message, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public bool ConfirmWarning(string message, Window? owner = null) =>
        Box(message, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, owner) == MessageBoxResult.Yes;

    public void Inform(string message, Window? owner = null) => Box(message, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.None, owner);

    public bool ConfirmDanger(string message, string confirmText) =>
        new ConfirmDangerDialog(message, confirmText) { Owner = Owner }.ShowDialog() == true;

    public void ShowFailure(DiskFailure failure) => ShowError(ErrorInfo.From(failure));

    public void ShowError(ErrorInfo info) =>
        new ErrorDialog { DataContext = new ErrorViewModel(info, ErrorLog.Default.Folder, new ShellService(), Clipboard.SetText), Owner = Owner }.ShowDialog();

    /// <summary>The cleanup window: the boxes that were checked, or null for "Agora não" (or closing it): nothing is deleted then.</summary>
    public IReadOnlyList<BackupEntry>? PickBackupsToDelete(BackupCleanupViewModel vm) =>
        new BackupCleanupDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true ? vm.Chosen : null;

    public bool AskRename(RenameViewModel vm) =>
        new RenameDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public bool PickNameFixes(NameFixesViewModel vm) =>
        new NameFixesDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public bool PickLibraryNames(LibraryNamesViewModel vm) =>
        new LibraryNamesDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public bool PickLibraryZsos(LibraryZsoViewModel vm) =>
        new LibraryZsoDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public bool PickConversions(ConvertManyViewModel vm) =>
        new ConvertManyDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public void ShowHash(HashViewModel vm)
    {
        vm.CopyAction ??= Clipboard.SetText;
        new HashDialog { DataContext = vm, Owner = Owner }.ShowDialog();
    }

    public bool PickLeftovers(LeftoversViewModel vm) =>
        new LeftoversDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public void ShowDriveCheck(DriveCheckViewModel vm) =>
        new DriveCheckDialog { DataContext = vm, Owner = Owner }.ShowDialog();

    public void ShowMemoryCards(MemoryCardsViewModel vm) =>
        new MemoryCardsDialog { DataContext = vm, Owner = Owner }.ShowDialog();

    public bool PickUlRepair(UlRepairViewModel vm) =>
        new UlRepairDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public bool ShowGameConfig(GameConfigViewModel vm) =>
        new GameConfigDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public bool ShowPs1Config(Ps1ConfigViewModel vm) =>
        new Ps1ConfigDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public void ShowPs1Fixes(Ps1FixesViewModel vm) =>
        new Ps1FixesDialog { DataContext = vm, Owner = Owner }.ShowDialog();

    public bool ShowCheatEditor(CheatEditorViewModel vm) =>
        new CheatEditorDialog { DataContext = vm, Owner = Owner }.ShowDialog() == true;

    public void ShowReport(string title, IReadOnlyList<string> lines)
    {
        var text = string.Join(Environment.NewLine, lines);
        if (Owner is { } owner) MessageBox.Show(owner, text, title, MessageBoxButton.OK, MessageBoxImage.Information);
        else MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information);   // the title is the report's own
    }

    public void ShowLicenses(string text) =>
        new LicensesDialog { DataContext = new LicensesViewModel(text, Clipboard.SetText), Owner = Owner }.ShowDialog();

    public void ShowCredits(IReadOnlyList<CreditRow> downloaded, IReadOnlyList<CreditRow> bundled) =>
        new CreditsDialog { DataContext = new CreditsViewModel(downloaded, bundled), Owner = Owner }.ShowDialog();

    public void OpenFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            Inform(string.Format(Format.Culture, Strings.Dialog_FolderMissing, path));
            return;
        }
        // The path is one argument of its own: never parsed as options of the Explorer.
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false })?.Dispose();
    }
}
