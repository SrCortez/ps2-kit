using System.Windows.Controls;

namespace PS2Kit.App.Views;

public partial class ThemesView : UserControl
{
    public ThemesView()
    {
        InitializeComponent();
    }

    private void OnSpoken(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
