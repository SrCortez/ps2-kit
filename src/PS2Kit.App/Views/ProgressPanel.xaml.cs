using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace PS2Kit.App.Views;

/// <summary>
/// The progress block of every long job. Bind <see cref="Value"/>/<see cref="Maximum"/> (or <see cref="IsIndeterminate"/> when
/// nothing can be measured), <see cref="Title"/> (what is being done), <see cref="Detail"/> ("x de y"), <see cref="Speed"/> and
/// <see cref="Remaining"/> (ready-made texts, empty or null hides them) and <see cref="CancelCommand"/> (null hides Cancelar).
/// The title is also the name a screen reader gives the bar.
/// </summary>
public partial class ProgressPanel : UserControl
{
    public static readonly DependencyProperty ValueProperty = Register<double>(nameof(Value), 0);
    public static readonly DependencyProperty MaximumProperty = Register<double>(nameof(Maximum), 100);
    public static readonly DependencyProperty IsIndeterminateProperty = Register<bool>(nameof(IsIndeterminate), false);
    public static readonly DependencyProperty TitleProperty = Register<string?>(nameof(Title), null);
    public static readonly DependencyProperty DetailProperty = Register<string?>(nameof(Detail), null);
    public static readonly DependencyProperty SpeedProperty = Register<string?>(nameof(Speed), null);
    public static readonly DependencyProperty RemainingProperty = Register<string?>(nameof(Remaining), null);
    public static readonly DependencyProperty CancelCommandProperty = Register<ICommand?>(nameof(CancelCommand), null);

    /// <summary>When on, a screen reader speaks the title each time it changes (for a job whose stages matter, like the stick update).</summary>
    public static readonly DependencyProperty AnnounceProperty = Register<bool>(nameof(Announce), false);

    public ProgressPanel()
    {
        InitializeComponent();
        // The panel itself carries the name too, for readers that stop on the control and not on the bar inside it.
        SetBinding(AutomationProperties.NameProperty, new System.Windows.Data.Binding(nameof(Title)) { Source = this });
    }

    public bool Announce { get => (bool)GetValue(AnnounceProperty); set => SetValue(AnnounceProperty, value); }

    private void OnTitleChanged(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (Announce && e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public bool IsIndeterminate { get => (bool)GetValue(IsIndeterminateProperty); set => SetValue(IsIndeterminateProperty, value); }
    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Detail { get => (string?)GetValue(DetailProperty); set => SetValue(DetailProperty, value); }
    public string? Speed { get => (string?)GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }
    public string? Remaining { get => (string?)GetValue(RemainingProperty); set => SetValue(RemainingProperty, value); }
    public ICommand? CancelCommand { get => (ICommand?)GetValue(CancelCommandProperty); set => SetValue(CancelCommandProperty, value); }

    private static DependencyProperty Register<T>(string name, T? defaultValue) =>
        DependencyProperty.Register(name, typeof(T), typeof(ProgressPanel), new PropertyMetadata(defaultValue));
}
