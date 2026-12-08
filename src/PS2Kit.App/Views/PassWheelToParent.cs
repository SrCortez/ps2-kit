using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PS2Kit.App.Views;

/// <summary>
/// A list inside a page that scrolls owns an inner ScrollViewer that swallows the mouse wheel even when it cannot scroll (a list
/// that grows with its rows), or when it has reached its end. With this on, the wheel turned over the list goes to the page that
/// holds it whenever the list itself has nothing to scroll in that direction; a list that can still scroll keeps the wheel.
/// </summary>
public static class PassWheelToParent
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(PassWheelToParent), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        element.PreviewMouseWheel -= OnWheel;
        if ((bool)e.NewValue) element.PreviewMouseWheel += OnWheel;
    }

    /// <summary>True when the list's own scroll still has somewhere to go in the direction of the wheel (up for a positive delta).</summary>
    internal static bool CanScroll(DependencyObject list, int delta)
    {
        if (FindScroll(list) is not { } scroll || scroll.ScrollableHeight <= 0) return false;
        return delta > 0 ? scroll.VerticalOffset > 0.5 : scroll.VerticalOffset < scroll.ScrollableHeight - 0.5;
    }

    private static System.Windows.Controls.ScrollViewer? FindScroll(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.ScrollViewer hit) return hit;
            if (FindScroll(child) is { } deep) return deep;
        }
        return null;
    }

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not UIElement element) return;
        if (VisualTreeHelper.GetParent(element) is not UIElement parent) return;
        if (CanScroll(element, e.Delta)) return;
        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent,
            Source = sender,
        });
    }
}
