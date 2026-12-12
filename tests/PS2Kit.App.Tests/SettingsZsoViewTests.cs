using System.Windows;
using System.Windows.Controls;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Library;
using PS2Kit.Core.Settings;

namespace PS2Kit.App.Tests;

/// <summary>"Converter ZSO para ISO": the buttons of Configurações and the choice window, with real controls.</summary>
public sealed class SettingsZsoViewTests
{
    private const string Folder = @"X:\Acervo";
    private const long Mb = 1024L * 1024;

    private static LibraryZso Zso(string name, string? problem = null) =>
        new($@"{Folder}\{name}.zso", name, 303 * Mb, 518 * Mb, problem);

    private static Button ButtonOf(DependencyObject root, string text) =>
        Ui.All<Button>(root).Single(b => Equals(b.Content, text));

    [Fact]
    public void Settings_shows_the_convert_button_wired_to_the_command_and_says_why_it_is_off() => Ui.Run(async () =>
    {
        var backend = new FakeClientBackend { Settings = new AppSettings(Folder) };
        var vm = new SettingsViewModel(backend, new FakeDialogs());
        var view = new SettingsView { DataContext = vm };
        Ui.Host(view);
        await vm.ZsoRefresh; // the count comes from another thread
        await Ui.Settle();

        var button = ButtonOf(view, Strings.Settings_ConvertZsoButton);
        Assert.Same(vm.ConvertZsoCommand, button.Command);
        Assert.False(button.IsEnabled);
        Assert.Equal(Strings.Zso_CountNone, button.ToolTip);
        Assert.Same(vm.UndoZsoCommand, ButtonOf(view, Strings.Settings_UndoZsoButton).Command);
        Assert.Contains(Ui.All<TextBlock>(view), t => t.IsVisible && t.Text == Strings.Zso_CountNone);
        Assert.DoesNotContain(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, Strings.Settings_DeleteZsoLeftoversButton));
    });

    [Fact]
    public void Settings_enables_the_button_without_a_reason_when_there_are_zso() => Ui.Run(async () =>
    {
        var backend = new FakeClientBackend { Settings = new AppSettings(Folder), ZsoCount = 2 };
        var vm = new SettingsViewModel(backend, new FakeDialogs());
        var view = new SettingsView { DataContext = vm };
        Ui.Host(view);
        await vm.ZsoRefresh; // the count comes from another thread
        await Ui.Settle();

        var button = ButtonOf(view, Strings.Settings_ConvertZsoButton);
        Assert.True(button.IsEnabled);
        Assert.Equal("", vm.ZsoDisabledReason);
        Assert.Null(button.ToolTip);
    });

    [Fact]
    public void Leftovers_strip_shows_up_with_its_button() => Ui.Run(async () =>
    {
        var backend = new FakeClientBackend { Settings = new AppSettings(Folder), ZsoCount = 1, ZsoLeftovers = [@"X:\Acervo\x.iso.part"] };
        var vm = new SettingsViewModel(backend, new FakeDialogs());
        var view = new SettingsView { DataContext = vm };
        Ui.Host(view);
        await vm.ZsoRefresh; // the count comes from another thread
        await Ui.Settle();

        var delete = ButtonOf(view, Strings.Settings_DeleteZsoLeftoversButton);
        Assert.True(delete.IsVisible);
        Assert.Same(vm.DeleteZsoLeftoversCommand, delete.Command);
        Assert.Contains(Ui.All<TextBlock>(view), t => t.IsVisible && t.Text == Strings.Zso_Leftovers);
    });

    [Fact]
    public void Choice_window_loads_with_a_line_per_zso_and_the_right_buttons() => Ui.Run(async () =>
    {
        var vm = new LibraryZsoViewModel([Zso("A"), Zso("B", problem: "Já existe uma ISO com esse nome.")], 10_000 * Mb, replacesUndo: true);
        var dialog = new LibraryZsoDialog { DataContext = vm };
        var content = (FrameworkElement)dialog.Content;
        dialog.Content = null;
        content.DataContext = vm;
        foreach (var key in dialog.Resources.Keys) content.Resources[key] = dialog.Resources[key];
        Ui.Host(content, 860, 460);
        await Ui.Settle();

        var boxes = Ui.All<CheckBox>(content).Where(c => c.DataContext is LibraryZsoRow).ToList();
        Assert.Equal(2, boxes.Count);
        Assert.True(boxes[0].IsChecked);
        Assert.False(boxes[1].IsEnabled);
        Assert.Contains(Ui.All<TextBlock>(content), t => t.Text == vm.SpaceText);
        Assert.Contains(Ui.All<TextBlock>(content), t => t.Text == Strings.Zso_Keep);
        Assert.Contains(Ui.All<TextBlock>(content), t => t.Text == Strings.Zso_Warning);

        var apply = ButtonOf(content, Strings.Zso_Apply);
        Assert.False(apply.IsDefault);
        Assert.True(apply.IsEnabled);
        var cancel = ButtonOf(content, Strings.Zso_Cancel);
        Assert.True(cancel.IsCancel);
        Assert.True(cancel.IsDefault);
        Assert.Contains('_', Strings.Zso_Apply);
        Assert.Contains('_', Strings.Zso_Cancel);

        boxes[0].IsChecked = false;
        Assert.False(apply.IsEnabled);
    });
}
