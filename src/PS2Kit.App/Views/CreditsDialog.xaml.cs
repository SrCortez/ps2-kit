using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The credits of what the program downloads and of what travels inside it, out of the settings screen to keep it short.</summary>
public partial class CreditsDialog : Window
{
    public CreditsDialog()
    {
        InitializeComponent();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
