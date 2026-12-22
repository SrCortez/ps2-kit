using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Xml.Linq;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>
/// The Jogos tab in small windows: the two lists keep a useful height (header + 2 rows), what does not fit
/// scrolls as one page, and "Adicionar ao pendrive" never leaves the screen. Measured with the drive box present, as in the
/// real window.
/// </summary>
public sealed class GamesLayoutTests
{
    // What the main window takes from its size before the tab: the navigation (190) and the side margins (28 + 28) in width;
    // the title bar and frame (about 40), the bar with the chosen drive (about 50) and the 22 + 22 margins in height.
    private const int WidthAroundTab = 190 + 28 + 28;
    private const int HeightAboveTab = 40 + 50 + 22 + 22;

    /// <summary>The header of the columns (32) and two rows of the list of the stick (36 each), with a little slack.</summary>
    private const double HeaderAndTwoRows = 108;

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-games-layout-" + Guid.NewGuid().ToString("N"));

    private static async Task<(GamesView View, GamesViewModel Vm, int Width, int Height)> ViewAsync(
        int windowWidth, int windowHeight, int games, int pending, bool chooseDrive = true)
    {
        var backend = new FakeGamesBackend();
        for (var i = 0; i < games; i++)
            backend.OnDrive.Add(new InstalledGame(new GameCode($"SLUS_{200 + i}.{10 + i % 90:00}"), $"Jogo {i}", GameStorage.IsoDvd, Path.Combine(Root, "DVD", $"{i}.iso"), 1_000, []));
        for (var i = 0; i < pending; i++) backend.ToPrepare.Add(Sample.Pending($"Novo {i}", $"SLES_{500 + i}.{10 + i % 90:00}"));
        var drives = new FakeDriveService();
        var dialogs = new FakeDialogs();
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, 50L * 1024 * 1024 * 1024);
        drives.Targets[Root] = target;
        drives.Drives.Add(new DriveChoice(Root, "PS2", "exFAT", 10L << 30, 32L << 30, false));
        var vm = new GamesViewModel(backend, new FakeArtService(), drives, dialogs);
        var bar = new DriveViewModel(drives, dialogs);
        await bar.RefreshAsync();
        vm.DriveBar = bar;   // the drive box is part of the tab: it takes its height from the lists
        if (chooseDrive)
        {
            await vm.SetDriveAsync(target);
            if (pending > 0) await vm.AddPathsAsync([@"C:\isos"]);
        }

        var view = new GamesView { DataContext = vm };
        var width = windowWidth - WidthAroundTab;
        var height = windowHeight - HeightAboveTab;
        view.Width = width;     // in device-independent units, whatever the DPI of this PC
        view.Height = height;
        Ui.Host(view, width * 2, height * 2);
        await SettleAsync();
        return (view, vm, width, height);
    }

    private static async Task SettleAsync()
    {
        for (var i = 0; i < 4; i++) await Ui.Settle();
    }

    private static Rect BoundsIn(FrameworkElement element, FrameworkElement ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static T Named<T>(GamesView view, string name) where T : class => (T)view.FindName(name)!;

    private static void AssertUsable(GamesView view, int width, int height, bool withPending)
    {
        // The action bar: in sight, whatever the size.
        var add = Named<Button>(view, "AddToDriveButton");
        var box = BoundsIn(add, view);
        Assert.True(add.IsVisible);
        Assert.True(box.Top >= 0, $"Botão acima da área: {box}");
        Assert.True(box.Bottom <= height + 0.5, $"Botão passa da altura {height}: {box}");
        Assert.True(box.Right <= width + 0.5, $"Botão passa da largura {width}: {box}");
        Assert.True(view.ActualHeight <= height + 0.5);

        // The drive box is there and fits: the list of drives keeps its minimum width and the last button ends inside the view.
        var bar = Ui.All<DriveBarView>(view).Single();
        Assert.True(bar.IsVisible && bar.ActualHeight > 0);
        Assert.True(Ui.All<ComboBox>(bar).First().ActualWidth >= 260, "A caixa do pendrive ficou estreita demais.");
        Assert.True(BoundsIn(Ui.All<Button>(bar).Last(), view).Right <= width + 0.5, "Os botões da barra do pendrive passam da largura.");

        // The two lists: header + 2 rows at least, each inside its card, the cards one after the other.
        var installed = Named<DataGrid>(view, "InstalledGrid");
        var pendingGrid = Named<DataGrid>(view, "PendingGrid");
        Assert.True(installed.ActualHeight >= HeaderAndTwoRows, $"Lista do pendrive espremida: {installed.ActualHeight}");
        Assert.True(pendingGrid.ActualHeight >= (withPending ? GamesView.PendingListMin : HeaderAndTwoRows), $"Lista para adicionar espremida: {pendingGrid.ActualHeight}");
        var lists = Named<Grid>(view, "ListsGrid");
        var cards = lists.Children.OfType<Border>().ToList();
        Assert.Equal(2, cards.Count);
        Assert.True(BoundsIn(installed, cards[0]).Bottom <= cards[0].ActualHeight + 0.5, "Lista do pendrive cortada pelo cartão.");
        Assert.True(BoundsIn(pendingGrid, cards[1]).Bottom <= cards[1].ActualHeight + 0.5, "Lista para adicionar cortada pelo cartão.");
        Assert.True(BoundsIn(cards[0], lists).Bottom <= BoundsIn(cards[1], lists).Top + 0.5, "Os dois cartões se sobrepõem.");
        Assert.True(BoundsIn(cards[1], lists).Bottom <= lists.ActualHeight + 0.5, "O segundo cartão passa do fim.");

        // Whatever does not fit is reached by scrolling the middle: nothing is cut off beyond the end of the page.
        var scroll = Named<ScrollViewer>(view, "MiddleScroll");
        var page = (FrameworkElement)scroll.Content;
        Assert.True(BoundsIn(lists, page).Bottom <= scroll.ExtentHeight + 0.5, "As listas passam do fim da área que rola.");
        // And the middle ends above the action bar.
        Assert.True(BoundsIn(scroll, view).Bottom <= BoundsIn(add, view).Top + 0.5, "A área das listas invade a barra de baixo.");
    }

    [Theory]
    [InlineData(1280, 680, 0, 0, false)]
    [InlineData(1280, 680, 40, 6, false)]
    [InlineData(1280, 680, 40, 6, true)]
    [InlineData(1366, 728, 40, 6, false)]    // 1366 x 768 at 100 %, maximised
    [InlineData(1093, 576, 0, 0, false)]     // 1366 x 768 at 125 %
    [InlineData(1093, 576, 40, 6, false)]
    [InlineData(1093, 576, 40, 6, true)]
    [InlineData(1000, 560, 0, 0, false)]     // the smallest window the program allows
    [InlineData(1000, 560, 40, 6, false)]
    [InlineData(1000, 560, 40, 6, true)]
    public void A_small_window_keeps_the_add_button_in_sight_and_both_lists_usable(int windowWidth, int windowHeight, int games, int pending, bool optionsOpen) => Ui.Run(async () =>
    {
        var (view, vm, width, height) = await ViewAsync(windowWidth, windowHeight, games, pending);
        if (optionsOpen)
        {
            Named<Expander>(view, "OptionsExpander").IsExpanded = true;
            await SettleAsync();
        }
        AssertUsable(view, width, height, withPending: pending > 0);

        // With a game selected the bar of its buttons shows (two lines in a narrow window): the lists still keep their minimum.
        if (games > 0)
        {
            vm.Selected = vm.Shown[0];
            await SettleAsync();
            Assert.True(Named<WrapPanel>(view, "InstalledActions").IsVisible);
            AssertUsable(view, width, height, withPending: pending > 0);
        }
    });

    [Theory]
    [InlineData(1240, 820)]    // the size the window opens with
    [InlineData(1920, 1040)]
    public void A_window_of_the_usual_size_does_not_scroll_and_shares_the_room_between_the_lists(int windowWidth, int windowHeight) => Ui.Run(async () =>
    {
        var (view, vm, width, height) = await ViewAsync(windowWidth, windowHeight, games: 40, pending: 6);
        vm.Selected = vm.Shown[0];
        await SettleAsync();

        AssertUsable(view, width, height, withPending: true);
        var scroll = Named<ScrollViewer>(view, "MiddleScroll");
        Assert.True(scroll.ScrollableHeight < 1, $"A tela rola sem precisar: sobram {scroll.ScrollableHeight}");
        Assert.True(Named<TextBlock>(view, "TitleHint").IsVisible);
        // The lists take all the room there is, down to the action bar.
        var lists = Named<Grid>(view, "ListsGrid");
        Assert.True(BoundsIn(lists, view).Bottom >= BoundsIn(scroll, view).Bottom - 1.5);
    });

    /// <summary>A click on one answer clears the others, and an answer set by the program (a FAT32 drive) shows on the screen.</summary>
    [Fact]
    public void Each_question_of_the_options_shows_one_answer() => Ui.Run(async () =>
    {
        var (view, vm, _, _) = await ViewAsync(1240, 820, games: 0, pending: 0);
        Named<Expander>(view, "OptionsExpander").IsExpanded = true;
        await SettleAsync();
        RadioButton Radio(string text) => Ui.All<RadioButton>(view).Single(r => Equals(r.Content, text));
        RadioButton whole = Radio(Strings.Games_HowWhole), zso = Radio(Strings.Games_HowZso), parts = Radio(Strings.Games_HowParts);
        RadioButton code = Radio(Strings.Games_NameCode), plain = Radio(Strings.Games_NamePlain);
        (bool?, bool?, bool?) How() => (whole.IsChecked, zso.IsChecked, parts.IsChecked);

        Assert.Equal((true, false, false), How());
        zso.IsChecked = true;
        Assert.True(vm.Zso);
        Assert.Equal((false, true, false), How());
        parts.IsChecked = true;
        Assert.True(vm.OldOpl && !vm.Zso);
        Assert.Equal((false, false, true), How());
        whole.IsChecked = true;
        Assert.False(vm.OldOpl || vm.Zso);
        Assert.Equal((true, false, false), How());
        vm.OldOpl = true;   // what choosing a FAT32 drive does
        Assert.Equal((false, false, true), How());

        plain.IsChecked = true;
        Assert.True(vm.NewNames);
        Assert.False(code.IsChecked);
        code.IsChecked = true;
        Assert.False(vm.NewNames);
        Assert.False(plain.IsChecked);
    });

    [Fact]
    public void A_short_window_gives_the_line_under_the_title_to_the_lists() => Ui.Run(async () =>
    {
        var (view, _, _, _) = await ViewAsync(1000, 560, games: 40, pending: 6);
        Assert.False(Named<TextBlock>(view, "TitleHint").IsVisible);
        Assert.True(Named<ScrollViewer>(view, "MiddleScroll").ScrollableHeight > 0);
    });

    [Fact]
    public void The_phrase_of_the_list_to_add_wraps_instead_of_running_under_the_buttons() => Ui.Run(async () =>
    {
        var (view, _, _, _) = await ViewAsync(1000, 560, games: 0, pending: 0);
        var top = Named<DockPanel>(view, "PendingTop");
        var phrase = Ui.All<TextBlock>(top).Single(t => t.Text == Strings.Games_ArrasteIsosOuUma);
        var firstButton = Ui.All<Button>(top).First();
        Assert.Equal(TextWrapping.Wrap, phrase.TextWrapping);
        Assert.True(BoundsIn(phrase, top).Right <= BoundsIn(firstButton, top).Left + 0.5,
            $"A frase passa por baixo dos botões: {BoundsIn(phrase, top)} × {BoundsIn(firstButton, top)}");
    });

    // The cover of the selected game used to sit in a ScrollViewer of its own; inside a page that scrolls that would trap the
    // mouse wheel. Now it shrinks to the room there is.
    [Fact]
    public void The_details_of_the_selected_game_fit_without_a_scroll_of_their_own() => Ui.Run(async () =>
    {
        var (view, vm, _, _) = await ViewAsync(1240, 820, games: 40, pending: 0);
        vm.Selected = vm.Shown[0];
        await SettleAsync();

        var scroll = Named<ScrollViewer>(view, "MiddleScroll");
        var card = Named<Grid>(view, "ListsGrid").Children.OfType<Border>().First();
        Assert.DoesNotContain(Ui.All<ScrollViewer>(card), s => s.TemplatedParent is null);   // only the list's own, from its template
        var title = Ui.All<TextBlock>(card).Single(t => t.IsVisible && t.Text == vm.Selected!.Title && t.FontWeight == FontWeights.SemiBold);
        Assert.True(BoundsIn(title, card).Bottom <= card.ActualHeight);
        var noCover = Ui.All<TextBlock>(card).Single(t => t.Text == Strings.Games_SemCapa);
        Assert.True(noCover.IsVisible);
        Assert.True(BoundsIn(noCover, card).Bottom <= card.ActualHeight + 0.5, "A capa ficou fora do cartão.");
        Assert.True(scroll.ScrollableHeight < 1);
    });

    // One orientation per screen (the coordinator's note): with no drive chosen, only the empty list says "Escolha o pendrive…".
    [Fact]
    public void With_no_drive_chosen_the_screen_says_to_choose_it_only_once() => Ui.Run(async () =>
    {
        var (view, vm, _, _) = await ViewAsync(1240, 820, games: 0, pending: 0, chooseDrive: false);

        Assert.Null(vm.StatusMessage);
        var said = Ui.All<TextBlock>(view).Where(t => t.IsVisible && t.Text.StartsWith("Escolha o pendrive", StringComparison.Ordinal)).Select(t => t.Text).ToList();
        Assert.Equal([Strings.Games_InstalledEmptyNoDrive], said);

        // Trying to add with no drive still answers, as an error line.
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Equal(Strings.Games_ChooseDriveFirst, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    });

    // E-10: the result line of Jogos ("Renomeado.", "Não consegui…") is spoken by screen readers.
    [Fact]
    public void The_result_line_is_announced_to_screen_readers() => Ui.Run(async () =>
    {
        var (view, vm, _, _) = await ViewAsync(1240, 820, games: 0, pending: 0, chooseDrive: false);
        List<string> said = [];
        var before = LiveRegion.Raise;
        LiveRegion.Raise = peer =>
        {
            Assert.Equal(AutomationLiveSetting.Polite, peer.GetLiveSetting());
            said.Add(((TextBlock)((UIElementAutomationPeer)peer).Owner).Text);
        };
        try
        {
            await vm.AddPathsAsync([@"C:\isos"]);
            await SettleAsync();
            Assert.Contains(Strings.Games_ChooseDriveFirst, said);
        }
        finally
        {
            LiveRegion.Raise = before;
        }
        Assert.NotNull(view);
    });

    // E-09: what a screen reader says for the two lists and for the button that is only a symbol.
    [Fact]
    public void The_two_lists_and_the_symbol_button_have_names_for_screen_readers() => Ui.Run(async () =>
    {
        var (view, _, _, _) = await ViewAsync(1240, 820, games: 2, pending: 2);
        Assert.Equal(Strings.Apps_NoPendrive, AutomationProperties.GetName(Named<DataGrid>(view, "InstalledGrid")));
        var pendingGrid = Named<DataGrid>(view, "PendingGrid");
        Assert.Equal(Strings.Games_ParaAdicionar, AutomationProperties.GetName(pendingGrid));
        var remove = Ui.All<Button>(pendingGrid).First(b => Equals(b.Content, "✕"));
        Assert.Equal(Strings.Games_TirarDaListaTip, AutomationProperties.GetName(remove));
    });

    [Theory]
    [InlineData(1000, 560)]
    [InlineData(1240, 820)]
    public void The_title_of_the_stick_list_is_not_cut_by_its_buttons(int windowWidth, int windowHeight) => Ui.Run(async () =>
    {
        var (view, _, _, _) = await ViewAsync(windowWidth, windowHeight, games: 40, pending: 0);
        var title = Named<TextBlock>(view, "InstalledTitle");
        var shown = title.ActualWidth;
        title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Assert.True(shown + 0.5 >= title.DesiredSize.Width, $"O título da lista do pendrive foi cortado: {shown} de {title.DesiredSize.Width}");
    });
}
