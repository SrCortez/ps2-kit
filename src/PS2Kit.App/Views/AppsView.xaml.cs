using System.Windows.Controls;

namespace PS2Kit.App.Views;

public partial class AppsView : UserControl
{
    public AppsView()
    {
        InitializeComponent();
    }

    private void OnSpoken(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (e.TargetObject is System.Windows.Controls.TextBlock text) LiveRegion.Announce(text);
    }
}
