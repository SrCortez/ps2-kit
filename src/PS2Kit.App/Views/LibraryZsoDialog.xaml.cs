using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The "Converter ZSO para ISO" choice: a box per .zso, "Converter" or "Cancelar". The window only answers; the caller converts.</summary>
public partial class LibraryZsoDialog : Window
{
    public LibraryZsoDialog()
    {
        InitializeComponent();
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
}
