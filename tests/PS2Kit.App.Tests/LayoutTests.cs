using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>Layout for small screens: the bar of "Jogos" stays in sight, windows stay in the work area, no nested scrolling.</summary>
public sealed class LayoutTests
{
    internal static string AppSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("PS2Kit.sln não encontrado."), "src", "PS2Kit.App");
    }

    private static IEnumerable<string> Xamls()
    {
        var root = AppSource();
        yield return Path.Combine(root, "MainWindow.xaml");
        foreach (var file in Directory.GetFiles(Path.Combine(root, "Views"), "*.xaml")) yield return file;
    }

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-layout-" + Guid.NewGuid().ToString("N"));

    private static async Task<GamesViewModel> BusyVm(int games, int pending)
    {
        var backend = new FakeGamesBackend();
        for (var i = 0; i < games; i++)
            backend.OnDrive.Add(new InstalledGame(new GameCode($"SLUS_{200 + i}.{10 + i % 90:00}"), $"Jogo {i}", GameStorage.IsoDvd, Path.Combine(Root, "DVD", $"{i}.iso"), 1_000, []));
        for (var i = 0; i < pending; i++) backend.ToPrepare.Add(Sample.Pending($"Novo {i}", $"SLES_{500 + i}.{10 + i % 90:00}"));
        var drives = new FakeDriveService();
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, 50L * 1024 * 1024 * 1024);
        drives.Targets[Root] = target;
        var vm = new GamesViewModel(backend, new FakeArtService(), drives, new FakeDialogs());
        await vm.SetDriveAsync(target);
        if (pending > 0) await vm.AddPathsAsync([@"C:\isos"]);
        return vm;
    }

    // The sizes of the Jogos tab (1366 x 768 at 100 % and 125 %, the minimum window, the default one) are measured in
    // GamesLayoutTests, with the drive box present.

    [Fact]
    public void The_view_has_header_buttons_in_a_wrap_panel_and_the_bar_docked_at_the_bottom() => Ui.Run(async () =>
    {
        var view = new GamesView { DataContext = await BusyVm(0, 0) };
        Ui.Host(view, 900, 600);
        await Ui.Settle();

        Assert.Contains(Ui.All<WrapPanel>(view), w => w.Children.OfType<Button>().Any(b => Equals(b.Content, Strings.Games_FixNamesButton)));
        var add = (Button)view.FindName("AddToDriveButton")!;
        var bar = (Grid)((StackPanel)add.Parent).Parent;
        Assert.Equal(Dock.Bottom, DockPanel.GetDock(bar));
    });

    [Fact]
    public void Columns_of_the_games_list_fit_their_headers()
    {
        var doc = XDocument.Load(Path.Combine(AppSource(), "Views", "GamesView.xaml"));
        var ns = doc.Root!.Name.Namespace;
        var columns = doc.Descendants(ns + "DataGridTextColumn").ToList();
        foreach (var header in new[] { "Strings.Leftovers_ColSize", "Strings.Config_ColConfig", "Strings.Config_ColCheats" })
        {
            var column = columns.Single(c => ((string?)c.Attribute("Header") ?? "").Contains(header));
            Assert.Equal("Auto", (string?)column.Attribute("Width"));
            Assert.True(double.Parse((string?)column.Attribute("MinWidth") ?? "0", System.Globalization.CultureInfo.InvariantCulture) >= 84 || header == "Strings.Leftovers_ColSize");
        }
    }

    /// <summary>A list whose template has no scroll, or one that hands the mouse wheel to the page, leaves the wheel to the page.</summary>
    private static bool HasNoScrollOfItsOwn(XElement element) =>
        element.Name.LocalName != "ScrollViewer"
        && (element.Elements().Any(c => c.Name.LocalName == element.Name.LocalName + ".Template")
            || element.Attributes().Any(a => a.Name.LocalName == "PassWheelToParent.Enabled" && (string)a == "True"));

    /// <summary>
    /// A folder of Super Nintendo ROMs can hold thousands of files. A list with no scroll of its own grows with its rows and draws
    /// every one of them at once: with 2,105 ROMs the Apps tab froze for seconds at every turn of the wheel (test of 19/12/2026).
    /// The list keeps a height limit and its own scroll, so only the rows in sight are drawn.
    /// </summary>
    [Fact]
    public void The_list_of_rom_files_scrolls_by_itself_so_a_big_folder_does_not_freeze_the_screen()
    {
        var doc = XDocument.Load(Path.Combine(AppSource(), "Views", "AppsView.xaml"));
        var grid = doc.Descendants().Single(e => e.Name.LocalName == "DataGrid"
            && e.Attributes().Any(a => a.Name.LocalName == "Name" && (string)a == "SnesGrid"));
        string? Attr(string name) => (string?)grid.Attributes().FirstOrDefault(a => a.Name.LocalName == name);
        Assert.NotEqual("Disabled", Attr("ScrollViewer.VerticalScrollBarVisibility"));
        Assert.True(double.TryParse(Attr("MaxHeight"), System.Globalization.CultureInfo.InvariantCulture, out var max) && max is > 0 and <= 600);
        Assert.NotEqual("False", Attr("VirtualizingPanel.IsVirtualizing"));
    }

    /// <summary>
    /// The library list of "Atualizar pendrive" shows long lines under each game ("Cópia diferente da do disco original: …").
    /// With the sideways scroll of a ListBox the lines never wrap and are cut at the edge (test of 19/12/2026); without it they
    /// wrap to the width of the list.
    /// </summary>
    [Fact]
    public void The_library_list_wraps_long_lines_instead_of_scrolling_sideways()
    {
        var doc = XDocument.Load(Path.Combine(AppSource(), "Views", "ClientView.xaml"));
        var list = doc.Descendants().Single(e => e.Name.LocalName == "ListBox"
            && e.Attributes().Any(a => a.Name.LocalName == "AutomationProperties.Name" && ((string)a).Contains("Client_ChooseLibrary")));
        Assert.Equal("Disabled", (string?)list.Attributes().FirstOrDefault(a => a.Name.LocalName == "ScrollViewer.HorizontalScrollBarVisibility"));
    }

    [Fact]
    public void No_screen_has_a_scroll_viewer_inside_another()
    {
        var found = new List<string>();
        foreach (var file in Xamls())
        {
            var root = XDocument.Load(file, LoadOptions.SetLineInfo).Root!;
            // Lists scroll by themselves: one inside a ScrollViewer would trap the mouse wheel just the same.
            foreach (var scroll in root.Descendants().Where(e => e.Name.LocalName is "ScrollViewer" or "ListBox" or "ListView" or "DataGrid" or "TreeView"))
                if (!HasNoScrollOfItsOwn(scroll) && scroll.Ancestors().Any(a => a.Name.LocalName == "ScrollViewer"))
                    found.Add($"{Path.GetFileName(file)}:{((System.Xml.IXmlLineInfo)scroll).LineNumber}");
        }
        Assert.Empty(found);
    }

    [Fact]
    public void The_manifest_asks_for_per_monitor_dpi_and_the_project_uses_it()
    {
        var manifest = File.ReadAllText(Path.Combine(AppSource(), "app.manifest"));
        Assert.Contains("PerMonitorV2", manifest);
        Assert.Contains("<requestedExecutionLevel level=\"asInvoker\"", manifest);
        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", File.ReadAllText(Path.Combine(AppSource(), "PS2Kit.App.csproj")));
    }

    [Fact]
    public void Every_dialog_and_the_main_window_are_kept_in_the_work_area()
    {
        var plain = new List<string>();
        foreach (var file in Xamls())
        {
            var text = File.ReadAllText(file);
            var isWindow = XDocument.Load(file).Root!.Name.LocalName == "Window";
            if (isWindow && !text.Contains("WorkAreaFit.Mode=")) plain.Add(Path.GetFileName(file));
        }
        Assert.Empty(plain);
    }

    [Fact]
    public void A_second_monitor_at_the_left_keeps_its_own_work_area()
    {
        // 1920 x 1080 at 125% to the left of the primary screen, with a 40 px taskbar: its work area is not the primary's.
        var area = WorkAreaFit.ToDips(-1920, 0, 0, 1040, 1.25);
        Assert.Equal(new Rect(-1536, 0, 1536, 832), area);
        Assert.Equal(new Point(-1536, 0), WorkAreaFit.MoveInside(area, new Point(-1700, -30), new Size(600, 400)));
        Assert.Equal(new Point(-600, 432), WorkAreaFit.MoveInside(area, new Point(-100, 900), new Size(600, 400)));
        Assert.Equal(new Point(-1268, 216), WorkAreaFit.CenterIn(area, new Size(1000, 400)));
        Assert.Equal(832, WorkAreaFit.LimitsFor(area, 1000, 900).MaxHeight);
        Assert.Equal(new Rect(0, 0, 1920, 1040), WorkAreaFit.ToDips(0, 0, 1920, 1040, 0));   // no scale known: 100%
    }

    [Fact]
    public void Access_keys_work_only_with_Alt_and_the_red_button_has_none()
    {
        Assert.True(AccessKeyGuard.ShouldIgnore(System.Windows.Input.ModifierKeys.None));
        Assert.True(AccessKeyGuard.ShouldIgnore(System.Windows.Input.ModifierKeys.Shift));
        Assert.True(AccessKeyGuard.ShouldIgnore(System.Windows.Input.ModifierKeys.Control));
        Assert.False(AccessKeyGuard.ShouldIgnore(System.Windows.Input.ModifierKeys.Alt));
        Assert.False(AccessKeyGuard.ShouldIgnore(System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift));
        Assert.DoesNotContain('_', Strings.Client_Start);
        // The buttons that delete (docs/interface.md, section 5): none may be reached by Alt + letter.
        Assert.All(new[]
        {
            Strings.Apps_RemoveButton2, Strings.Apps_RemoveButton, Strings.Games_Apagar, Strings.Delete_Confirm, Strings.Leftovers_Delete,
            Strings.Client_CleanupDelete, Strings.Games_ApagarSobras, Strings.Settings_DeleteZsoLeftoversButton, Strings.Format_Button,
            Strings.Client_FormatAgain, Strings.Cheats_Delete, Strings.Config_Remove, Strings.Snes_Remove, Strings.Snes_RemoveButton,
            Strings.Snes_RestoreButton,
        }, text => Assert.DoesNotContain('_', text));

        var app = File.ReadAllText(Path.Combine(AppSource(), "App.xaml.cs"));
        Assert.Contains("AccessKeyGuard.Register()", app);
    }

    [Fact]
    public void The_guard_lets_Enter_and_Esc_through_but_not_a_bare_letter() => Ui.Run(async () =>
    {
        AccessKeyGuard.Register();
        int ok = 0, cancel = 0, paste = 0;
        var okButton = new Button { Content = "OK", IsDefault = true };
        okButton.Click += (_, _) => ok++;
        var cancelButton = new Button { Content = "Cancelar", IsCancel = true };
        cancelButton.Click += (_, _) => cancel++;
        var pasteButton = new Button { Content = "_Pegar" };
        pasteButton.Click += (_, _) => paste++;
        var panel = new StackPanel();
        panel.Children.Add(okButton);
        panel.Children.Add(cancelButton);
        panel.Children.Add(pasteButton);
        using var source = Ui.Host(panel, 300, 200);
        await Ui.Settle();

        System.Windows.Input.AccessKeyManager.ProcessKey(source, "\r", false);
        System.Windows.Input.AccessKeyManager.ProcessKey(source, "\x001B", false);
        System.Windows.Input.AccessKeyManager.ProcessKey(source, "p", false);

        Assert.Equal(1, ok);
        Assert.Equal(1, cancel);
        Assert.Equal(0, paste);
    });

    [Fact]
    public void A_list_with_PassWheelToParent_scrolls_the_page_not_itself() => Ui.Run(async () =>
    {
        var grid = new DataGrid { Height = 60, VerticalAlignment = VerticalAlignment.Top };
        PassWheelToParent.SetEnabled(grid, true);
        var panel = new StackPanel();
        panel.Children.Add(grid);
        panel.Children.Add(new Border { Height = 2000 });
        var page = new ScrollViewer { Content = panel };
        using var source = Ui.Host(page, 400, 300);
        await Ui.Settle();
        page.UpdateLayout();
        Assert.True(page.ScrollableHeight > 0);

        var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent,
            Source = grid,
        };
        grid.RaiseEvent(wheel);
        Assert.True(wheel.Handled, "the list handed the wheel on");
        page.UpdateLayout();
        Assert.True(page.VerticalOffset > 0);
    });

    // A list in a page that scrolls keeps the wheel while it has something to scroll, and hands it on at its end.
    [Fact]
    public void A_list_that_can_still_scroll_keeps_the_wheel_until_its_end() => Ui.Run(async () =>
    {
        var grid = new DataGrid { Height = 120, VerticalAlignment = VerticalAlignment.Top, ItemsSource = Enumerable.Range(0, 60).Select(i => new { Nome = $"Linha {i}" }).ToList() };
        PassWheelToParent.SetEnabled(grid, true);
        var panel = new StackPanel();
        panel.Children.Add(grid);
        panel.Children.Add(new Border { Height = 2000 });
        var page = new ScrollViewer { Content = panel };
        using var source = Ui.Host(page, 400, 300);
        await Ui.Settle();
        page.UpdateLayout();
        var inner = Ui.All<ScrollViewer>(grid).First();
        Assert.True(inner.ScrollableHeight > 0);

        System.Windows.Input.MouseWheelEventArgs Wheel(int delta) => new(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent,
            Source = grid,
        };

        Assert.True(PassWheelToParent.CanScroll(grid, -120));
        Assert.False(PassWheelToParent.CanScroll(grid, 120));   // already at the top
        var down = Wheel(-120);
        grid.RaiseEvent(down);
        Assert.False(down.Handled);   // left for the list itself
        Assert.Equal(0, page.VerticalOffset);

        var up = Wheel(120);
        grid.RaiseEvent(up);
        Assert.True(up.Handled);      // nothing above in the list: the page gets it

        inner.ScrollToEnd();
        page.UpdateLayout();
        var atEnd = Wheel(-120);
        grid.RaiseEvent(atEnd);
        Assert.True(atEnd.Handled);
        page.UpdateLayout();
        Assert.True(page.VerticalOffset > 0);
    });

    // E-12 (b): the plain check box column needs one click to select the cell and another to tick.
    [Fact]
    public void No_list_uses_the_check_box_column_that_needs_two_clicks()
    {
        var found = Xamls().Where(f => XDocument.Load(f).Descendants().Any(e => e.Name.LocalName == "DataGridCheckBoxColumn")).Select(Path.GetFileName);
        Assert.Empty(found);
    }

    // E-09: a button that shows only a symbol says nothing useful to a screen reader without a name.
    [Fact]
    public void Every_button_that_is_only_a_symbol_has_a_name_for_screen_readers()
    {
        var found = new List<string>();
        foreach (var file in Xamls())
            foreach (var button in XDocument.Load(file, LoadOptions.SetLineInfo).Descendants().Where(e => e.Name.LocalName == "Button"))
            {
                var content = (string?)button.Attribute("Content") ?? "";
                if (content.Length == 0 || content.StartsWith('{') || content.Any(char.IsLetter)) continue;
                if (button.Attributes().All(a => a.Name.LocalName != "AutomationProperties.Name"))
                    found.Add($"{Path.GetFileName(file)}:{((System.Xml.IXmlLineInfo)button).LineNumber} \"{content}\"");
            }
        Assert.Empty(found);
    }

    // E-10: the texts that say how an action ended are live regions that raise the event (LiveSetting alone does nothing in WPF).
    [Theory]
    [InlineData("GamesView.xaml", "StatusMessage")]
    [InlineData("AppsView.xaml", "Status")]
    [InlineData("ThemesView.xaml", "Status")]
    [InlineData("ThemesView.xaml", "CatalogText")]
    [InlineData("SettingsView.xaml", "OrganizeMessage")]
    [InlineData("ArtPickerView.xaml", "Message")]
    [InlineData("HashDialog.xaml", "ResultText")]
    [InlineData("HashDialog.xaml", "RedumpText")]
    [InlineData("DriveBarView.xaml", "Message")]
    [InlineData("DriveBarView.xaml", "LockedText")]
    public void Result_texts_are_spoken(string file, string property)
    {
        var root = XDocument.Load(Path.Combine(AppSource(), "Views", file)).Root!;
        var texts = root.Descendants().Where(e => e.Name.LocalName == "TextBlock"
            && System.Text.RegularExpressions.Regex.IsMatch((string?)e.Attribute("Text") ?? "", @"^\{Binding " + property + @"\b")).ToList();
        var text = Assert.Single(texts);
        Assert.Contains("NotifyOnTargetUpdated=True", (string)text.Attribute("Text")!);
        Assert.Equal("OnSpoken", (string?)text.Attributes().SingleOrDefault(a => a.Name.LocalName == "Binding.TargetUpdated"));
        Assert.NotNull(text.Attributes().SingleOrDefault(a => a.Name.LocalName == "AutomationProperties.LiveSetting"));
    }

    [Fact]
    public async Task UiProgress_keeps_delivering_after_a_callback_throws()
    {
        // A context that runs its posts one after the other; the first callback throws, the report behind it must still arrive.
        var seen = new List<int>();
        var context = new QueueContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var progress = new PS2Kit.App.Progress.UiProgress<int>(v => { if (v == 1) throw new InvalidOperationException("x"); seen.Add(v); });
            progress.Report(1);
            progress.Report(2);
            Assert.Throws<InvalidOperationException>(context.RunAll);
            context.RunAll();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        await Task.CompletedTask;
        Assert.Equal([2], seen);
    }

    private sealed class QueueContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback, object?)> _posts = new();
        public override void Post(SendOrPostCallback d, object? state) => _posts.Enqueue((d, state));
        public void RunAll()
        {
            while (_posts.Count > 0)
            {
                var (d, s) = _posts.Dequeue();
                d(s);
            }
        }
    }

    [Fact]
    public void The_work_area_limits_never_exceed_the_screen() => Ui.Run(async () =>
    {
        var area = new Rect(0, 0, 1366, 728);
        var limits = WorkAreaFit.LimitsFor(area, 1000, 800);
        Assert.Equal(728, limits.MaxHeight);
        Assert.Equal(1366, limits.MaxWidth);
        Assert.Equal(728, limits.MinHeight);   // a minimum bigger than the screen is lowered
        Assert.Equal(1000, limits.MinWidth);

        Assert.Equal(new Point(83, 0), WorkAreaFit.CenterIn(area, new Size(1200, 728)));
        Assert.Equal(new Point(0, 0), WorkAreaFit.CenterIn(area, new Size(2000, 1000)));
        Assert.Equal(new Point(166, 128), WorkAreaFit.MoveInside(area, new Point(166, 128), new Size(1000, 600)));
        Assert.Equal(new Point(366, 128), WorkAreaFit.MoveInside(area, new Point(900, 128), new Size(1000, 600)));
        Assert.Equal(new Point(0, 0), WorkAreaFit.MoveInside(area, new Point(-50, -20), new Size(1000, 600)));

        // On a window: the limits come from the real work area of this PC (a window that is never shown).
        var window = new Window { MinHeight = 100_000, MaxHeight = 200_000, Height = 150_000 };
        WorkAreaFit.SetMode(window, WorkAreaMode.Contain);
        Assert.True(window.MaxHeight <= SystemParameters.WorkArea.Height);
        Assert.True(window.MaxWidth <= SystemParameters.WorkArea.Width);
        Assert.True(window.MinHeight <= window.MaxHeight);
        await Task.CompletedTask;
    });

    // E-05: the main window is resizable and may be dragged to a bigger monitor (or maximised): its size is brought down to the
    // screen it opens on, but no maximum is left behind.
    [Fact]
    public void The_main_window_fits_the_screen_without_a_maximum_size() => Ui.Run(async () =>
    {
        var window = new Window { MinWidth = 100_000, MinHeight = 100_000, Width = 150_000, Height = 150_000 };
        WorkAreaFit.SetMode(window, WorkAreaMode.Center);
        Assert.True(double.IsPositiveInfinity(window.MaxWidth));
        Assert.True(double.IsPositiveInfinity(window.MaxHeight));
        Assert.Equal(SystemParameters.WorkArea.Width, window.Width);
        Assert.Equal(SystemParameters.WorkArea.Height, window.Height);
        Assert.Equal(SystemParameters.WorkArea.Width, window.MinWidth);
        Assert.Equal(SystemParameters.WorkArea.Height, window.MinHeight);

        // A window smaller than the screen keeps its size.
        var small = new Window { MinWidth = 100, MinHeight = 100, Width = 200, Height = 150 };
        WorkAreaFit.SetMode(small, WorkAreaMode.Center);
        Assert.Equal(200, small.Width);
        Assert.Equal(150, small.Height);
        Assert.Equal(100, small.MinWidth);

        var xaml = File.ReadAllText(Path.Combine(AppSource(), "MainWindow.xaml"));
        Assert.Contains("WorkAreaFit.Mode=\"Center\"", xaml);
        await Task.CompletedTask;
    });
}
