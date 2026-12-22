using System.Windows;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

/// <summary>
/// The "Configurar jogo de PS1" window. It only answers (Salvar closes it with a true result, Cancelar and Esc with
/// false); the Games tab writes the file.
/// </summary>
public partial class Ps1ConfigDialog : Window
{
    public Ps1ConfigDialog() => InitializeComponent();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (DataContext is Ps1ConfigViewModel { CanSave: false }) return;
        DialogResult = true;
    }
}
