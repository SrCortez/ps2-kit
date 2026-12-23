using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Tests;

/// <summary>Switches the language of the whole program: runs alone, after the tests that run side by side.</summary>
[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class LanguageCollection;

/// <summary>
/// In the smallest window the program allows (1000 px) and in a common narrow one (1240 px), no text of a screen is cut, in
/// Portuguese or in English (which is longer in some places).
/// </summary>
[Collection("Language")]
public sealed class EnglishLayoutTests
{
    // The frame and the title bar of the window take this much of its size.
    private const int Frame = 16;
    private const int Height = 521;

    private static async Task<(MainViewModel Main, FrameworkElement Content)> MainAsync(int width)
    {
        var dialogs = new FakeDialogs();
        var drives = new FakeDriveService();
        var games = new GamesViewModel(new FakeGamesBackend(), new FakeArtService(), drives, dialogs);
        var format = FakeFormat.Screen(dialogs, new FakeDiskCatalog(), new FakeFormatClient());
        var backend = new FakeClientBackend();
        var client = new ClientViewModel(backend, new FakeArtService(), dialogs);
        var main = new MainViewModel(new DriveViewModel(drives, dialogs), games, format, client, new SettingsViewModel(backend, dialogs),
            // The Apps tab with its Super Nintendo section (stage 14), with a ROM of long name and one with a problem.
            new AppsViewModel(new FakeAppsBackend(), dialogs, () => false, snes: new FakeSnesBackend
            {
                Folder = @"C:\ROMs de Super Nintendo",
                Roms =
                [
                    new PS2Kit.Core.Snes.SnesRomInfo(@"C:\r\a.sfc", "Super Mario World (USA) [!].sfc", 512 * 1024, "SUPER MARIOWORLD", 1, false, null, null),
                    new PS2Kit.Core.Snes.SnesRomInfo(@"C:\r\b.bin", "grande.bin", 20L << 20, null, 0, false, null, PS2Kit.Core.Snes.SnesRom.TooBigText),
                ],
            }),
            Ui.Themes());
        var window = new MainWindow { DataContext = main }; // never shown: only its content is used
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        content.DataContext = main;
        foreach (var key in window.Resources.Keys) content.Resources[key] = window.Resources[key];
        Ui.Host(content, width - Frame, Height);
        await Ui.Settle();
        return (main, content);
    }

    /// <summary>How much of the text can be seen: its box cut by the clips of everything around it, up to the area that scrolls.</summary>
    private static bool IsCut(TextBlock text, FrameworkElement root)
    {
        if (!text.IsVisible || string.IsNullOrEmpty(text.Text) || text.TextTrimming != TextTrimming.None) return false;
        var seen = text.TransformToAncestor(root).TransformBounds(new Rect(0, 0, text.ActualWidth, text.ActualHeight));
        var whole = seen;
        for (DependencyObject? at = text; at is not null && !ReferenceEquals(at, root); at = VisualTreeHelper.GetParent(at))
        {
            if (at is ScrollContentPresenter or DataGridColumnHeader) break;   // what is outside is reached by scrolling
            if (at is FrameworkElement e && LayoutInformation.GetLayoutClip(e) is { } clip)
                seen.Intersect(e.TransformToAncestor(root).TransformBounds(clip.Bounds));
            if (seen.IsEmpty) return true;
        }
        return seen.Width < whole.Width - 1 || seen.Height < whole.Height - 1;
    }

    private static async Task<Dictionary<string, List<string>>> CutTextsAsync(string language, int width)
    {
        Language.Apply(language);
        var (main, content) = await MainAsync(width);
        var cut = new Dictionary<string, List<string>>();
        foreach (var (name, page) in new (string, object)[]
                 {
                     ("Games", main.Games), ("Format", main.FormatPage), ("Client", main.Client),
                     ("Apps", main.Apps), ("Themes", main.Themes), ("Settings", main.Settings),
                 })
        {
            main.CurrentPage = page;
            for (var i = 0; i < 4; i++) await Ui.Settle();
            var texts = Ui.All<TextBlock>(content).ToList();
            cut[name] = texts.Select((t, i) => (t, i)).Where(x => IsCut(x.t, content)).Select(x => $"{name}#{x.i}: {x.t.Text}").ToList();
        }
        return cut;
    }

    /// <summary>The list shrinks its columns before it scrolls: the code (SLUS_213.76) must keep room for all of it.</summary>
    [Theory]
    [InlineData(1000)]
    [InlineData(1240)]
    public void In_a_narrow_window_the_code_column_keeps_room_for_the_whole_code(int width) => Ui.Run(async () =>
    {
        var (main, content) = await MainAsync(width);
        main.CurrentPage = main.Games;
        for (var i = 0; i < 4; i++) await Ui.Settle();
        var grid = Ui.All<DataGrid>(content).Single(g => g.Name == "InstalledGrid");
        Assert.True(grid.Columns[1].ActualWidth >= 104, $"{grid.Columns[1].ActualWidth}");
    });

    [Theory]
    [InlineData(1000)]
    [InlineData(1240)]
    public void In_a_narrow_window_no_text_is_cut_in_any_language(int width) => Ui.Run(async () =>
    {
        try
        {
            var portuguese = await CutTextsAsync(Language.Portuguese, width);
            var english = await CutTextsAsync(Language.English, width);
            var spanish = await CutTextsAsync(Language.Spanish, width);

            Assert.Empty(portuguese.SelectMany(p => p.Value).Select(t => "pt " + t).Concat(english.SelectMany(p => p.Value).Select(t => "en " + t))
                .Concat(spanish.SelectMany(p => p.Value).Select(t => "es " + t)));
        }
        finally
        {
            Language.Apply(Language.Portuguese);
        }
    });

    [Fact]
    public void The_check_finds_a_text_that_is_cut() => Ui.Run(async () =>
    {
        var text = new TextBlock { Text = "A text far too long for this narrow button" };
        var button = new Button { Content = text, Width = 60, HorizontalAlignment = HorizontalAlignment.Left };
        var fits = new TextBlock { Text = "OK" };
        var panel = new StackPanel();
        panel.Children.Add(button);
        panel.Children.Add(fits);
        Ui.Host(panel, 300, 100);
        await Ui.Settle();

        Assert.True(IsCut(text, panel));
        Assert.False(IsCut(fits, panel));
    });
}
