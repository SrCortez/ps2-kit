using System.Windows;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

/// <summary>"Correções prontas" of a PS1 game. The view model reads and writes; the window only shows. It never closes while the stick is written.</summary>
public partial class Ps1FixesDialog : Window
{
    public Ps1FixesDialog()
    {
        InitializeComponent();
        Closing += (_, e) => { if (DataContext is Ps1FixesViewModel { CanClose: false }) e.Cancel = true; };
    }
}
