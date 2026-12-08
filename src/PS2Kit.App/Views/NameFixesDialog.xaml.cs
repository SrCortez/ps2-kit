using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The name-fix preview: a box per game, "Trocar os nomes" or "Cancelar". The window only answers; the caller renames.</summary>
public partial class NameFixesDialog : Window
{
    public NameFixesDialog()
    {
        InitializeComponent();
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
}
