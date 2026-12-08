using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Views;

public partial class GamesView : UserControl
{
    public GamesView()
    {
        InitializeComponent();
        LayoutUpdated += (_, _) => FitLists();
    }

    /// <summary>The least the list of the stick shows: the header of the columns (32) and two rows (36 each), with a little slack.</summary>
    internal const double InstalledListMin = 108;

    /// <summary>The same for "Para adicionar", whose rows have two lines (62 each); empty, it only has to fit its "what to do" text.</summary>
    internal const double PendingListMin = 150;
    internal const double PendingEmptyMin = 108;

    // The height of the phrase under the title while it shows (kept for when it is hidden).
    private double _hintHeight = 23;

    /// <summary>
    /// Gives the two lists their height. In a tall window: all that is left under the header and the options, shared 1.5 to 1.
    /// In a short one: each card keeps what it needs around its list plus the list's minimum, the phrase under the title gives
    /// its line away, and if that is still not enough the middle scrolls.
    /// Runs after every layout pass; it only writes when a number really changed, so it settles at once.
    /// </summary>
    private void FitLists()
    {
        if (MiddleScroll.ActualHeight <= 0) return;
        // Border of the card (1 + 1), the 1 px around the list and, for the second card, its 10 px top margin.
        var installedMin = Math.Ceiling(Outer(InstalledTop) + Outer(InstalledActions) + Outer(InstalledStats) + InstalledListMin + 3);
        var pendingMin = Math.Ceiling(Outer(PendingTop) + (PendingGrid.Items.Count == 0 ? PendingEmptyMin : PendingListMin) + 3 + 10);
        Set(InstalledRow, installedMin);
        Set(PendingRow, pendingMin);

        // What is left for the lists, worked out as if the phrase were hidden, so that showing or hiding it cannot flip the answer.
        var hintShown = TitleHint.Visibility == Visibility.Visible;
        if (hintShown && TitleHint.ActualHeight > 0) _hintHeight = Outer(TitleHint);
        var withoutHint = MiddleScroll.ActualHeight - TopPart.ActualHeight + (hintShown ? _hintHeight : 0);
        var showHint = withoutHint - _hintHeight >= installedMin + pendingMin;
        if (showHint != hintShown)
        {
            TitleHint.Visibility = showHint ? Visibility.Visible : Visibility.Collapsed;
            return; // the layout runs again with the new height of the top part
        }

        // Floor: a fraction of a pixel too much would bring the scroll bar up for nothing.
        var room = Math.Floor(MiddleScroll.ActualHeight - TopPart.ActualHeight);
        var height = Math.Max(installedMin + pendingMin, room);
        if (double.IsNaN(ListsGrid.Height) || Math.Abs(ListsGrid.Height - height) > 0.5) ListsGrid.Height = height;

        static void Set(RowDefinition row, double min)
        {
            if (Math.Abs(row.MinHeight - min) > 0.5) row.MinHeight = min;
        }

        static double Outer(FrameworkElement e) => e.IsVisible ? e.ActualHeight + e.Margin.Top + e.Margin.Bottom : 0;
    }

    private void OnSpoken(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }

    private GamesViewModel? Vm => DataContext as GamesViewModel;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && Vm is { HasDrive: true, IsIdle: true }
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (Vm is not { } vm || e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        e.Handled = true;
        await vm.AddPathsAsync(paths);
    }

    /// <summary>Double click opens the art picker, except on the editable title and CD/DVD controls.</summary>
    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridRow row || Vm is not { } vm) return;
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != row; d = ParentOf(d))
            if (d is TextBoxBase or ComboBox or ButtonBase) return;
        e.Handled = true;
        vm.OpenArtCommand.Execute(row.DataContext);
    }

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
}
