using System.Windows;

namespace PS2Kit.App.Views;

/// <summary>
/// Carries a data context to what is not in the visual tree and so cannot bind to it by itself (the columns of a DataGrid): put
/// one in the resources with <c>Data="{Binding …}"</c> and bind to <c>Data</c> through <c>Source={StaticResource …}</c>.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy), new PropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
