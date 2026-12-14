using System.Windows;
using System.Windows.Controls;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Copy;
using static PS2Kit.App.Tests.Fakes.ClientSample;

namespace PS2Kit.App.Tests;

/// <summary>The drive box at the top of Jogos and Atualizar pendrive, and the menu. Real controls, fake drives.</summary>
public sealed class DriveBarViewTests
{
    private const long Gib = 1024L * 1024 * 1024;
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private (MainViewModel Main, FrameworkElement Content) Window()
    {
        _drives.Drives.Add(new DriveChoice(Root, "PS2", "exFAT", 10 * Gib, 32 * Gib, false));
        _drives.Targets[Root] = Target();
        var client = new FakeClientBackend();
        var main = new MainViewModel(new DriveViewModel(_drives, _dialogs),
            new GamesViewModel(new FakeGamesBackend(), new FakeArtService(), _drives, _dialogs),
            FakeFormat.Screen(_dialogs, new FakeDiskCatalog(), new FakeFormatClient()),
            new ClientViewModel(client, new FakeArtService(), _dialogs), new SettingsViewModel(client, _dialogs), Ui.Apps(), Ui.Themes());
        var window = new MainWindow { DataContext = main }; // never shown: only its content is used
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        content.DataContext = main;
        foreach (var key in window.Resources.Keys) content.Resources[key] = window.Resources[key];
        Ui.Host(content, 1084, 661);
        return (main, content);
    }

    private static IEnumerable<TextBlock> Texts(DependencyObject root) => Ui.All<TextBlock>(root).Where(t => t.IsVisible);

    [Fact]
    public void Both_screens_have_the_bar_and_the_window_has_no_Unidade_button() => Ui.Run(async () =>
    {
        var (main, content) = Window();
        await Ui.Settle();

        Assert.Same(main.Client, main.CurrentPage);
        Assert.Single(Ui.All<DriveBarView>(content));
        main.ShowGames.Execute(null);
        await Ui.Settle();
        Assert.Single(Ui.All<DriveBarView>(content));

        var nav = Ui.All<RadioButton>(content).Select(r => r.Content).ToList();
        Assert.Equal(["Atualizar pendrive", "Jogos", "Apps", "Temas", "Formatar", "Configurações"], nav);
    });

    // A screen whose own list says "Escolha o pendrive…" turns the bar's hint off; the others keep it.
    [Fact]
    public void The_pick_hint_can_be_turned_off_by_the_screen() => Ui.Run(async () =>
    {
        var drive = new DriveViewModel(new FakeDriveService(), new FakeDialogs());
        var bar = new DriveBarView { DataContext = drive, ShowPickHint = false };
        Ui.Host(bar, 800, 200);
        await Ui.Settle();
        Assert.DoesNotContain(Ui.All<TextBlock>(bar), t => t.IsVisible && t.Text == Strings.Drive_PickHint);

        bar.ShowPickHint = true;
        await Ui.Settle();
        Assert.Contains(Ui.All<TextBlock>(bar), t => t.IsVisible && t.Text == Strings.Drive_PickHint);

        foreach (var view in new[] { "GamesView.xaml", "AppsView.xaml", "ThemesView.xaml" })
            Assert.Contains("ShowPickHint=\"False\"", File.ReadAllText(Path.Combine(ViewsFolder(), view)));
        Assert.DoesNotContain("ShowPickHint", File.ReadAllText(Path.Combine(ViewsFolder(), "ClientView.xaml")));
        Assert.Equal("Abrir pasta", Strings.Drive_OpenInExplorer);
    });

    private static string ViewsFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "PS2Kit.App", "Views");
    }

    [Fact]
    public void Bar_lists_the_drives_and_follows_the_lock() => Ui.Run(async () =>
    {
        var (main, content) = Window();
        await main.Drive.RefreshAsync();
        await Ui.Settle();
        var box = Ui.All<ComboBox>(content).Single(c => c.DataContext is DriveViewModel);

        Assert.Single(box.Items);
        Assert.True(box.IsEnabled);
        Assert.Contains(Texts(content), t => t.Text == Strings.Drive_PickHint);   // nothing chosen yet

        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        await Ui.Settle();
        Assert.Same(main.Drive.Drives[0], box.SelectedItem);
        Assert.DoesNotContain(Texts(content), t => t.Text == Strings.Drive_PickHint);

        main.Drive.IsLocked = true;
        main.Drive.LockedText = "texto da trava";
        await Ui.Settle();
        Assert.False(box.IsEnabled);
        Assert.Contains(Texts(content), t => t.Text == "texto da trava");
    });

    [Fact]
    public void Open_in_explorer_button_is_off_without_a_drive_and_opens_the_root() => Ui.Run(async () =>
    {
        var (main, content) = Window();
        await main.Drive.RefreshAsync();
        await Ui.Settle();
        var button = Ui.All<Button>(content).Single(b => Equals(b.Content, Strings.Drive_OpenInExplorer));
        Assert.False(button.IsEnabled);

        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        await Ui.Settle();
        Assert.True(button.IsEnabled);
        button.Command.Execute(null);
        Assert.Equal([Root], _dialogs.OpenedFolders);
    });
}
