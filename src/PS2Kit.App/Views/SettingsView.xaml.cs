using System.Windows.Controls;

namespace PS2Kit.App.Views;

/// <summary>The Configurações screen: the folder of the game library.</summary>
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private void OnSpoken(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (e.TargetObject is System.Windows.Controls.TextBlock text) LiveRegion.Announce(text);
    }
}
