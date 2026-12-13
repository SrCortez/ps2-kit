using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The "Converter vários jogos" choice: a box per game, "Converter" or "Cancelar". The window only answers; the caller converts.</summary>
public partial class ConvertManyDialog : Window
{
    public ConvertManyDialog()
    {
        InitializeComponent();
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
}
