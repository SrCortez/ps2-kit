using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

/// <summary>
/// The "Conferir cópia" window. Its button says "Cancelar" while the calculation runs (it stops it and the window stays,
/// saying so) and "Fechar" after. Closing the window while it runs stops the calculation too.
/// </summary>
public partial class HashDialog : Window
{
    public HashDialog()
    {
        InitializeComponent();
        // Esc closes the window; closing while it runs cancels the calculation (see OnClosing).
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    private HashViewModel? Vm => DataContext as HashViewModel;

    private void OnAction(object sender, RoutedEventArgs e)
    {
        if (Vm is { IsRunning: true } vm) vm.CancelCommand.Execute(null);
        else Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        Vm?.CancelCommand.Execute(null);
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Vm?.Release();
        base.OnClosed(e);
    }

    private void OnSpoken(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (e.TargetObject is System.Windows.Controls.TextBlock text) LiveRegion.Announce(text);
    }
}
