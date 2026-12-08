using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The leftovers list: a box per item, "Apagar marcados" or "Cancelar". The window only answers; the caller asks again and deletes.</summary>
public partial class LeftoversDialog : Window
{
    public LeftoversDialog()
    {
        InitializeComponent();
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
}
