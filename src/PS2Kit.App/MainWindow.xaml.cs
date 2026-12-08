using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PS2Kit.App.Services;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;

namespace PS2Kit.App;

public partial class MainWindow : Window
{
    // Set once the user confirmed closing during a copy or a conversion: the window closes by itself when it has stopped.
    private bool _closeWhenStopped;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }

    /// <summary>
    /// Refuses to close while a disk is formatted or tested (only asks, when the formatting has been silent for long).
    /// Asks before closing in the middle of anything that writes (covers, a panel action, the library being organized).
    /// In the middle of a copy or of a conversion (stick or library), if the user confirms, the window stays open until the job is
    /// cancelled and has cleaned up (its partial files removed), and only then closes: closing at once would kill the process
    /// mid-write and leave files behind.
    /// </summary>
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is not MainViewModel main) return;
        var dialogs = new DialogService();
        if (!main.AllowsClosing(
                question => dialogs.ConfirmWarning(question, this),
                refusal => dialogs.Inform(refusal, this)))
        {
            e.Cancel = true;
            // Asked again after the job was stopped and the answer was no: the window stays, and has to work again.
            if (_closeWhenStopped) { _closeWhenStopped = false; IsEnabled = true; }
            return;
        }
        if (main.CloseStopQuestion is not { } question) return;
        e.Cancel = true;
        if (_closeWhenStopped) return; // already stopping: wait
        if (!dialogs.ConfirmWarning(question, this)) return;
        _closeWhenStopped = true;
        IsEnabled = false;
        await main.StopForClosingAsync();
        Close();
    }
}
