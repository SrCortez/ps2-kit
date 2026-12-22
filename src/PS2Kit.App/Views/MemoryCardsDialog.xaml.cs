using System.Windows;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

/// <summary>"Memory cards do pendrive". The view model reads and writes; the window only shows. It never closes while a card is written.</summary>
public partial class MemoryCardsDialog : Window
{
    public MemoryCardsDialog()
    {
        InitializeComponent();
        Closing += (_, e) => { if (DataContext is MemoryCardsViewModel { IsBusy: true }) e.Cancel = true; };
    }
}
