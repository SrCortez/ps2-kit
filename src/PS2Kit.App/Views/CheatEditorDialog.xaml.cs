using System.Windows;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

/// <summary>
/// The cheat editor window. It only answers (Salvar closes it with a true result, Cancelar and Esc with false);
/// the caller writes the file.
/// </summary>
public partial class CheatEditorDialog : Window
{
    public CheatEditorDialog() => InitializeComponent();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (DataContext is CheatEditorViewModel { CanSave: false }) return;
        DialogResult = true;
    }
}
