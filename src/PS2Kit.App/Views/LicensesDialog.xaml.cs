using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace PS2Kit.App.Views;

/// <summary>The licenses of the program and of what it uses, as one read-only text.</summary>
public partial class LicensesDialog : Window
{
    public LicensesDialog()
    {
        InitializeComponent();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
