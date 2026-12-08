using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>
/// The question of the old backups: a box for each one, "Apagar os marcados" or "Agora não". The window only answers;
/// whoever asked confirms once more and deletes.
/// </summary>
public partial class BackupCleanupDialog : Window
{
    public BackupCleanupDialog()
    {
        InitializeComponent();
    }

    private void OnDelete(object sender, RoutedEventArgs e) => DialogResult = true;
}
