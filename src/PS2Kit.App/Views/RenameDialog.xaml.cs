using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>The rename question: a text box with today's name above and the final name below. It only answers; the caller renames.</summary>
public partial class RenameDialog : Window
{
    public RenameDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => NameBox.SelectAll();
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
