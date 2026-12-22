using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Formatting;
using static PS2Kit.App.Tests.Fakes.FakeFormat;

namespace PS2Kit.App.Tests;

/// <summary>The real controls with fake disks, in a message-only window: nothing appears on the desktop.</summary>
public sealed class FormatViewTests
{
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeFormatClient _client = new();
    private readonly FakeDiskCatalog _catalog = new(Disk(volumes: Volume(@"G:\")));

    /// <summary>The screen with everything confirmed: one click formats.</summary>
    private async Task<(FormatView View, Button Button)> ArmedAsync()
    {
        var vm = Screen(_dialogs, _catalog, _client);
        await vm.RefreshAsync();
        vm.Selected = vm.Disks[0];
        vm.Objective = vm.Objectives[0];
        vm.Typed = "G";
        var view = new FormatView { DataContext = vm };
        Ui.Host(view);
        await Ui.Settle();
        var button = Ui.All<Button>(view).Single(b => Equals(b.Content, Strings.Format_Button));
        Assert.True(button.IsEnabled);
        return (view, button);
    }

    [Fact]
    public void Tests_with_controls_never_start_the_program() => Ui.Run(async () =>
    {
        await Ui.Settle();
        Assert.IsType<Application>(Application.Current); // not the App of the program
        Assert.DoesNotContain(Application.Current.Windows.Cast<Window>(), w => w.IsVisible);
    });

    [Fact]
    public void Before_confirming_the_screen_says_not_to_remove_or_swap() => Ui.Run(async () =>
    {
        var (view, _) = await ArmedAsync();
        Assert.Contains(Ui.All<TextBlock>(view), t => t.Text == Strings.Format_DontSwap && t.IsVisible);
    });

    [Theory]
    [InlineData(nameof(Strings.Format_DontSwap))]
    [InlineData(nameof(Strings.Format_DontUnplug))]
    public void Warnings_cover_removing_and_swapping_sticks_and_cards(string name)
    {
        var text = Strings.ResourceManager.GetString(name, System.Globalization.CultureInfo.InvariantCulture)!;
        Assert.Contains("não tire nem troque o pendrive ou o cartão", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Enter_on_the_focused_format_button_does_not_format() => Ui.Run(async () =>
    {
        var (_, button) = await ArmedAsync();
        Ui.PressKey(button, Key.Enter);
        for (var i = 0; i < 5; i++) Ui.PressKey(button, Key.Enter, repeat: true); // held down
        await Ui.Settle();
        Assert.Empty(_client.Requests);

        // The same key does click a button that accepts it, so the silence above means something.
        KeyboardNavigation.SetAcceptsReturn(button, true);
        Ui.PressKey(button, Key.Enter);
        await Ui.Settle();
        Assert.Single(_client.Requests);
    });

    [Fact]
    public void Format_button_still_works_for_mouse_and_screen_readers() => Ui.Run(async () =>
    {
        var (_, button) = await ArmedAsync();
        ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke(); // ends in the same OnClick as the mouse and Space
        await Ui.Settle();
        Assert.Equal(ProfileId.Ps2ExFat, Assert.Single(_client.Requests).Profile);
    });

    [Fact]
    public void Enter_in_the_confirmation_box_does_not_format() => Ui.Run(async () =>
    {
        var (view, _) = await ArmedAsync();
        var box = Ui.All<TextBox>(view).Single();
        Ui.PressKey(box, Key.Enter);
        for (var i = 0; i < 5; i++) Ui.PressKey(box, Key.Enter, repeat: true);
        // A default button would be registered for this key in the whole window.
        Assert.False(AccessKeyManager.IsKeyRegistered(PresentationSource.FromVisual(box), "\x000D"));
        Assert.DoesNotContain(Ui.All<Button>(view), b => b.IsDefault);
        await Ui.Settle();
        Assert.Empty(_client.Requests);
    });

    [Fact]
    public void Focused_format_button_has_a_visible_ring() => Ui.Run(async () =>
    {
        var (_, button) = await ArmedAsync();
        var ring = button.Template.FindName("Ring", button) as Border;
        Assert.NotNull(ring);
        Assert.Equal(Brushes.Transparent.Color, ((SolidColorBrush)ring.BorderBrush).Color);
        Ui.ShowFocusCue(button);
        await Ui.Settle();
        Assert.Equal(255, ((SolidColorBrush)ring.BorderBrush).Color.A);
        Assert.NotEqual(((SolidColorBrush)button.Background).Color, ((SolidColorBrush)ring.BorderBrush).Color);
        Assert.True(ring.BorderThickness.Left >= 2);
    });

    [Fact]
    public void Busy_notice_is_announced_to_screen_readers() => Ui.Run(async () =>
    {
        var drives = new FakeDriveService();
        var format = Screen(_dialogs, _catalog, _client);
        var client = new FakeClientBackend();
        var main = new MainViewModel(new DriveViewModel(drives, _dialogs),
            new GamesViewModel(new FakeGamesBackend(), new FakeArtService(), drives, _dialogs), format,
            new ClientViewModel(client, new FakeArtService(), _dialogs), new SettingsViewModel(client, _dialogs), Ui.Apps(), Ui.Themes());
        await format.RefreshAsync();
        format.Selected = format.Disks[0];
        format.Objective = format.Objectives[0];
        format.Typed = "G";

        var window = new MainWindow { DataContext = main }; // never shown: only its content is used
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        content.DataContext = main;
        foreach (var key in window.Resources.Keys) content.Resources[key] = window.Resources[key];
        Ui.Host(content);
        await Ui.Settle();

        List<string> said = [];
        var before = LiveRegion.Raise;
        LiveRegion.Raise = peer =>
        {
            var owner = (TextBlock)((UIElementAutomationPeer)peer).Owner;
            Assert.True(owner.IsVisible); // a hidden text is not in the tree that screen readers see
            Assert.Equal(AutomationLiveSetting.Polite, peer.GetLiveSetting());
            said.Add(owner.Text);
        };
        try
        {
            _client.Gate = new TaskCompletionSource();
            var run = format.FormatCommand.ExecuteAsync(null);
            await Ui.Settle();
            Assert.Equal([Strings.Main_FormattingNotice], said);
            _client.Gate.SetResult();
            await run;
            await Ui.Settle();
            // The notice going away says nothing (other texts of the screen behind, like the drive box's, may speak for themselves).
            Assert.Single(said, s => s == Strings.Main_FormattingNotice);
        }
        finally
        {
            LiveRegion.Raise = before; // and never Close(): the window would answer with a real message box
        }
    });

    [Fact]
    public void The_lock_banner_shows_the_reason_of_the_window() => Ui.Run(async () =>
    {
        var vm = Screen(_dialogs, _catalog, _client);
        vm.IsLocked = true;
        var view = new FormatView { DataContext = vm };
        var window = new Window { DataContext = new { FormatLockNotice = Strings.Games_WaitForLibrary }, Content = view };
        view.Measure(new Size(1084, 900));
        view.Arrange(new Rect(0, 0, 1084, 900));
        await Ui.Settle();

        Assert.Contains(Ui.All<TextBlock>(view), t => t.Text == Strings.Games_WaitForLibrary);
        GC.KeepAlive(window);
    });

    [Fact]
    public void The_lock_banner_alone_keeps_the_plain_notice() => Ui.Run(async () =>
    {
        var vm = Screen(_dialogs, _catalog, _client);
        vm.IsLocked = true;
        var view = new FormatView { DataContext = vm };
        Ui.Host(view);
        await Ui.Settle();

        Assert.Contains(Ui.All<TextBlock>(view), t => t.Text == Strings.Format_LockedNotice);
    });

    // ---- Goal "HD interno do PS2" (stage 11)

    private static bool Shows(FormatView view, string text) =>
        Ui.All<TextBlock>(view).Any(t => t.Text == text && t.IsVisible) || Ui.All<Button>(view).Any(b => Equals(b.Content, text) && b.IsVisible);

    [Fact]
    public void Hdd_warning_link_and_box_show_only_with_the_hdd_goal() => Ui.Run(async () =>
    {
        var vm = Screen(_dialogs, _catalog, _client, pending: new PendingFeatures(MemoryCardWrites: true, InternalHdd: true));
        await vm.RefreshAsync();
        vm.Selected = vm.Disks[0];
        vm.Objective = vm.Objectives.Single(o => o.Profile.Id == ProfileId.Ps2ExFat);
        await (vm.RefreshCommand.ExecutionTask ?? Task.CompletedTask);
        vm.Selected = vm.Disks[0];
        var view = new FormatView { DataContext = vm };
        Ui.Host(view);
        await Ui.Settle();
        Assert.False(Shows(view, Strings.Format_HddWarning));
        Assert.False(Shows(view, Strings.Format_HddHelp));
        Assert.False(Shows(view, Strings.Format_KnowsAll)); // a small removable stick

        vm.Objective = vm.Objectives.Single(o => o.Profile.Id == ProfileId.Ps2HddExFat);
        await (vm.RefreshCommand.ExecutionTask ?? Task.CompletedTask);
        vm.Selected = vm.Disks[0];
        await Ui.Settle();
        Assert.True(Shows(view, Strings.Format_HddWarning));
        Assert.True(Shows(view, Strings.Format_HddHelp));
        Assert.True(Shows(view, Strings.Format_KnowsAll));
        Assert.False(Shows(view, Strings.Format_EraseApa)); // only after a refusal for the classic format
        Assert.Contains(Ui.All<CheckBox>(view), c => c.IsVisible && System.Windows.Automation.AutomationProperties.GetName(c) == Strings.Format_KnowsAll);
    });

    [Fact]
    public void Erase_apa_box_follows_the_offer()
    {
        var xaml = File.ReadAllText(Path.Combine(Source(), "Views", "FormatView.xaml"));
        var box = xaml[..xaml.IndexOf("Strings.Format_EraseApa}", StringComparison.Ordinal)];
        box = box[box.LastIndexOf("<CheckBox", StringComparison.Ordinal)..];
        Assert.Contains("IsChecked=\"{Binding EraseApa}\"", box);
        Assert.Contains("Visibility=\"{Binding OffersEraseApa, Converter={StaticResource BoolToVisible}}\"", box);
    }

    private static string Source()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "PS2Kit.App");
    }
}
