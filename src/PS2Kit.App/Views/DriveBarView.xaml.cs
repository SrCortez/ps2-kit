using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace PS2Kit.App.Views;

/// <summary>The drive box on top of Jogos and Atualizar pendrive (bound to the shared <see cref="ViewModels.DriveViewModel"/>).</summary>
public partial class DriveBarView : UserControl
{
    /// <summary>
    /// "Escolha o pendrive na caixa acima." under the box while none is chosen. A screen whose own list already says it
    /// (Jogos, Apps) turns it off, so that the same orientation is not on the screen twice.
    /// </summary>
    public static readonly DependencyProperty ShowPickHintProperty =
        DependencyProperty.Register(nameof(ShowPickHint), typeof(bool), typeof(DriveBarView), new PropertyMetadata(true));

    public bool ShowPickHint
    {
        get => (bool)GetValue(ShowPickHintProperty);
        set => SetValue(ShowPickHintProperty, value);
    }

    public DriveBarView()
    {
        InitializeComponent();
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
