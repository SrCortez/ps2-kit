using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The "Verificar pendrive" list. The view model does the reading and the fixes; the window only shows them.</summary>
public partial class DriveCheckDialog : Window
{
    public DriveCheckDialog()
    {
        InitializeComponent();
    }
}
