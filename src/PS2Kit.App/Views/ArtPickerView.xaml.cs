using System.Windows;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

public partial class ArtPickerView : Window
{
    public ArtPickerView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ArtPickerViewModel old) old.CloseRequested -= OnCloseRequested;
            if (e.NewValue is ArtPickerViewModel now) now.CloseRequested += OnCloseRequested;
        };
    }

    private ArtPickerViewModel? Vm => DataContext as ArtPickerViewModel;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) await vm.LoadAsync();
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    private void OnClosed(object? sender, EventArgs e) => Vm?.Cancel();

    private void OnSpoken(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (e.TargetObject is System.Windows.Controls.TextBlock text) LiveRegion.Announce(text);
    }
}
