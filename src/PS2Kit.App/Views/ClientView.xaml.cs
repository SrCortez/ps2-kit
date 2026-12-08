using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

/// <summary>The "Atualizar pendrive" screen: four steps, the run, the result and a half-done job.</summary>
public partial class ClientView : UserControl
{
    public ClientView()
    {
        InitializeComponent();
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }

    /// <summary>Double click on a game with missing art opens "Escolher artes".</summary>
    private void OnArtRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem row || DataContext is not ClientViewModel vm) return;
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != row; d = ParentOf(d))
            if (d is TextBoxBase or ComboBox or ButtonBase) return;
        e.Handled = true;
        vm.OpenArtCommand.Execute(row.DataContext);
    }

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
}
