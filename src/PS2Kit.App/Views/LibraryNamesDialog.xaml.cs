using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The library-names preview: a box per file, "Organizar" or "Cancelar". The window only answers; the caller renames.</summary>
public partial class LibraryNamesDialog : Window
{
    public LibraryNamesDialog()
    {
        InitializeComponent();
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
}
