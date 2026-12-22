using System.Windows;
using System.Windows.Controls;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;

namespace PS2Kit.App.Tests;

/// <summary>The memory cards window built with the program's styles (never shown on the desktop).</summary>
public sealed class MemoryCardsViewTests
{
    internal static async Task<MemoryCardsViewModel> Loaded(PendingFeatures pending)
    {
        var cards = new FakeMemoryCardBackend();
        cards.Add("A", FakeMemoryCardBackend.Save("BASLUS-20312X"), FakeMemoryCardBackend.Save("OUTRO"));
        var vm = new MemoryCardsViewModel(@"X:\", cards, new FakeDialogs(), pending);
        await vm.LoadAsync();   // on the window's thread: the answers come back to it
        return vm;
    }

    internal static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T hit) yield return hit;
            if (child is DependencyObject d)
                foreach (var deep in Logical<T>(d)) yield return deep;
        }
    }

    [Fact]
    public void Dialog_loads_and_shows_one_row_per_save() => Ui.Run(async () =>
    {
        // Built, not shown: loading the XAML is what resolves every style and resource it names.
        var dialog = new MemoryCardsDialog { DataContext = await Loaded(new PendingFeatures(MemoryCardWrites: true)) };
        await Ui.Settle();

        var grid = Assert.Single(Logical<DataGrid>(dialog));
        Assert.Equal(2, grid.Items.Count);
        Assert.False(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(grid)));
        Assert.Contains(Logical<Button>(dialog), b => Equals(b.Content, Strings.Mc_Export));
        Assert.Single(Logical<Button>(dialog), b => b.IsCancel);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Write_buttons_exist_only_where_the_switch_is_on(bool on) => Ui.Run(async () =>
    {
        var dialog = new MemoryCardsDialog { DataContext = await Loaded(new PendingFeatures(MemoryCardWrites: on)) };
        await Ui.Settle();

        var import = (Button)dialog.FindName("ImportButton");
        var previous = (Button)dialog.FindName("PreviousButton");
        var bar = (FrameworkElement)dialog.FindName("WriteActions");
        Assert.Equal(on ? Visibility.Visible : Visibility.Collapsed, bar.Visibility);
        Assert.Equal(on, import.Command.CanExecute(null));
        Assert.False(previous.Command.CanExecute(null));   // nothing kept in this card
        Assert.Equal(on, ((Button)dialog.FindName("BringButton")).Command.CanExecute(null));
        var send = (Button)dialog.FindName("SendButton");   // writes only on the computer: always there
        Assert.True(send.IsVisible || send.Visibility == Visibility.Visible);
        Assert.True(send.Command.CanExecute(null));
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)dialog.FindName("BringStrip")).Visibility);
        Assert.All(Logical<Button>(dialog), b => Assert.False(b.IsDefault));   // Enter never writes a card
    });
}
