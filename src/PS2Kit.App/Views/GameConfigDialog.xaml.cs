using System.Windows;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

/// <summary>
/// The "Configurar jogo" window. It only answers (Salvar or Remover configuração close it with a true result,
/// Cancelar and Esc with false); the caller writes the file.
/// </summary>
public partial class GameConfigDialog : Window
{
    public GameConfigDialog()
    {
        InitializeComponent();
        // A card being created keeps the window open, so a creation error is not lost.
        Closing += (_, e) => { if (DataContext is GameConfigViewModel { CanLeave: false }) e.Cancel = true; };
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        // X and Y push their value when they lose focus, which the click on this button does before it arrives.
        if (DataContext is GameConfigViewModel { CanSave: false }) return;
        DialogResult = true;
    }

    private void OnEditCheats(object sender, RoutedEventArgs e)
    {
        if (DataContext is not GameConfigViewModel { CanLeave: true } vm) return;
        vm.EditCheatsCommand.Execute(null);
        DialogResult = false; // closes like Cancelar
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (DataContext is not GameConfigViewModel { CanRemoveNow: true } vm) return;
        vm.RemoveCommand.Execute(null);
        DialogResult = true;
    }
}
