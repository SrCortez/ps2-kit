using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The repair of the split-game list: a box per line, "Gravar a lista" or "Cancelar". The window only answers; the caller writes.</summary>
public partial class UlRepairDialog : Window
{
    public UlRepairDialog()
    {
        InitializeComponent();
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
}
