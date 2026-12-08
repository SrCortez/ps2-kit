using System.Windows.Controls;
using System.Windows.Data;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

public partial class FormatView : UserControl
{
    public FormatView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Makes screen readers speak a text that changed by itself. The stage of the counterfeit test changes several times a
    /// second, so it is left out.
    /// </summary>
    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is not TextBlock text) return;
        if (text == Stage && DataContext is FormatViewModel { IsTesting: true }) return;
        LiveRegion.Announce(text);
    }
}
