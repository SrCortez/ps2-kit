using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace PS2Kit.App.Views;

/// <summary>
/// Says, as a tooltip, why a button is off. Bind <c>views:DisabledReason.Text</c> to the ViewModel's <c>...DisabledReason</c>
/// (empty when the button works): while it has text the tooltip is that text, and it shows even though the button is
/// disabled; when it is empty the button goes back to the tooltip it had (its own description, or none).
/// </summary>
public static class DisabledReason
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(DisabledReason), new PropertyMetadata("", OnTextChanged));

    public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);

    public static void SetText(DependencyObject d, string value) => d.SetValue(TextProperty, value);

    // The tooltip the element had before a reason replaced it (set only while a reason is on screen).
    private static readonly DependencyProperty SavedProperty =
        DependencyProperty.RegisterAttached("Saved", typeof(object), typeof(DisabledReason));

    private static readonly DependencyProperty ShowingProperty =
        DependencyProperty.RegisterAttached("Showing", typeof(bool), typeof(DisabledReason));

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.SetValue(ToolTipService.ShowOnDisabledProperty, true);
        var text = e.NewValue as string;
        var showing = (bool)element.GetValue(ShowingProperty);
        if (!string.IsNullOrEmpty(text))
        {
            if (!showing)
            {
                // Remember the description: a local value is kept as it is (a bound one by its binding, which cannot be set twice);
                // a styled one comes back by clearing ours.
                var local = element.ReadLocalValue(FrameworkElement.ToolTipProperty);
                element.SetValue(SavedProperty, local == DependencyProperty.UnsetValue ? null
                    : local is BindingExpressionBase bound ? bound.ParentBindingBase : local);
                element.SetValue(ShowingProperty, true);
            }
            element.SetValue(FrameworkElement.ToolTipProperty, text);
            return;
        }
        if (!showing) return;
        element.SetValue(ShowingProperty, false);
        var saved = element.GetValue(SavedProperty);
        element.ClearValue(SavedProperty);
        if (saved is BindingBase binding) BindingOperations.SetBinding(element, FrameworkElement.ToolTipProperty, binding);
        else if (saved is not null) element.SetValue(FrameworkElement.ToolTipProperty, saved);
        else element.ClearValue(FrameworkElement.ToolTipProperty);
    }
}
