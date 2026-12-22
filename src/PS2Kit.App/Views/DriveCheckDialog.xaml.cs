using System.Windows;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

/// <summary>The "Verificar pendrive" list. The view model does the reading and the fixes; the window only shows them.</summary>
public partial class DriveCheckDialog : Window
{
    public DriveCheckDialog()
    {
        InitializeComponent();
        // "Voltar para ISO" goes on in the Jogos screen: the view model asks the window to close.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is DriveCheckViewModel old) old.CloseRequested -= OnCloseRequested;
            if (e.NewValue is DriveCheckViewModel now) now.CloseRequested += OnCloseRequested;
        };
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();
}
