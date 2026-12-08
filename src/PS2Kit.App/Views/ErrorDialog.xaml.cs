using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace PS2Kit.App.Views;

/// <summary>An error in four parts, shown exactly as they came.</summary>
public partial class ErrorDialog : Window
{
    public ErrorDialog()
    {
        InitializeComponent();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
