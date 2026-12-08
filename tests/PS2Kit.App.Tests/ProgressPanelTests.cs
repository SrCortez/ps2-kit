using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.Views;

namespace PS2Kit.App.Tests;

public sealed class ProgressPanelTests
{
    [Fact]
    public void The_title_is_the_name_of_the_panel_and_of_its_bar() => Ui.Run(async () =>
    {
        var panel = new ProgressPanel { Title = "Copiando 2 de 5: Gran Turismo 4", Value = 40, Maximum = 100 };
        Ui.Host(panel);
        await Ui.Settle();

        Assert.Equal("Copiando 2 de 5: Gran Turismo 4", AutomationProperties.GetName(panel));
        var bar = Ui.All<ProgressBar>(panel).Single();
        Assert.Equal("Copiando 2 de 5: Gran Turismo 4", AutomationProperties.GetName(bar));
        Assert.Equal(40, bar.Value);
        Assert.False(bar.IsIndeterminate);

        panel.Title = "Lendo as ISOs…";
        panel.IsIndeterminate = true;
        Assert.Equal("Lendo as ISOs…", AutomationProperties.GetName(panel));
        Assert.True(bar.IsIndeterminate);
    });

    [Fact]
    public void Speed_time_left_and_cancel_show_only_when_given() => Ui.Run(async () =>
    {
        var panel = new ProgressPanel { Title = "Baixando", Detail = "1 de 3" };
        Ui.Host(panel);
        await Ui.Settle();
        Assert.DoesNotContain(Ui.All<Button>(panel), b => b.IsVisible);
        Assert.DoesNotContain(Ui.All<TextBlock>(panel), t => t.IsVisible && (t.Text.StartsWith("Falta") || t.Text.EndsWith("MB/s")));

        var cancelled = false;
        panel.Speed = "4,2 MB/s";
        panel.Remaining = "Falta cerca de 2 min";
        panel.CancelCommand = new RelayCommand(() => cancelled = true);
        await Ui.Settle();

        Assert.Contains(Ui.All<TextBlock>(panel), t => t.IsVisible && t.Text == "4,2 MB/s");
        Assert.Contains(Ui.All<TextBlock>(panel), t => t.IsVisible && t.Text == "Falta cerca de 2 min");
        var cancel = Ui.All<Button>(panel).Single(b => b.IsVisible);
        Assert.Equal("Cancelar", cancel.Content);
        cancel.Command.Execute(null);
        Assert.True(cancelled);
    });
}
