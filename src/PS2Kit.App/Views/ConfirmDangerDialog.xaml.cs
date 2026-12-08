using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>A question about something that cannot be undone. "Cancelar" is the default and the Esc button; only the other button says yes.</summary>
public partial class ConfirmDangerDialog : Window
{
    public ConfirmDangerDialog(string message, string confirmText)
    {
        InitializeComponent();
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
