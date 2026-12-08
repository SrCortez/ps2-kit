using System.Windows.Controls;
using System.Windows.Data;

namespace PS2Kit.App.Views;

/// <summary>
/// The space bar of the "Atualizar pendrive" screen, bound to the <see cref="ViewModels.ClientViewModel"/>: how full the
/// stick will be with what is marked. Shown under "Escolher" (and meant for the review too).
/// </summary>
public partial class SpaceBarView : UserControl
{
    public SpaceBarView()
    {
        InitializeComponent();
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
