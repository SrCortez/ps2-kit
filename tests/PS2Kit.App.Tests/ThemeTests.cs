using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.Themes;

namespace PS2Kit.App.Tests;

/// <summary>The one theme: tokens instead of literals, dynamic colours, High Contrast, and a visible focus.</summary>
public sealed class ThemeTests
{
    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("PS2Kit.sln não encontrado."), "src", "PS2Kit.App");
    }

    /// <summary>Every XAML of the program that draws screens: App.xaml, MainWindow and Views (not Themes, not the icon art).</summary>
    private static IEnumerable<string> ScreenFiles()
    {
        var root = SourceRoot();
        yield return Path.Combine(root, "App.xaml");
        yield return Path.Combine(root, "MainWindow.xaml");
        foreach (var file in Directory.GetFiles(Path.Combine(root, "Views"), "*.xaml")) yield return file;
    }

    [Fact]
    public void Views_have_no_literal_font_size_or_hex_color()
    {
        var literal = new Regex("FontSize=\"[0-9.]+\"|Property=\"FontSize\"\\s+Value=\"[0-9.]+\"|\"#[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?\"|>#[0-9A-Fa-f]{6}<");
        var found = ScreenFiles()
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, line, n: i + 1)))
            .Where(x => literal.IsMatch(x.line))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.n}")
            .ToList();
        Assert.Empty(found);
    }

    [Fact]
    public void Colors_are_dynamic_in_views()
    {
        var staticColor = new Regex("(Foreground|Background|BorderBrush|Fill|Stroke)=\"\\{StaticResource ");
        var found = ScreenFiles()
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, line, n: i + 1)))
            .Where(x => staticColor.IsMatch(x.line) || Regex.IsMatch(x.line, "Property=\"(Foreground|Background|BorderBrush)\"\\s+Value=\"\\{StaticResource "))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.n}")
            .ToList();
        Assert.Empty(found);
    }

    [Fact]
    public void Buttons_show_the_access_key_instead_of_the_underscore() => Ui.Run(async () =>
    {
        // Achado no teste real de 06/12/2026: "_Voltar" e "C_onverter" apareciam com o traço na tela.
        foreach (var key in new object?[] { null, "PrimaryButton", "DangerButton" })
        {
            var button = new Button { Content = "_Voltar" };
            if (key is not null) button.Style = (Style)Application.Current.Resources[key];
            button.Measure(new Size(300, 60));   // builds the template and its content without showing a window
            button.Arrange(new Rect(0, 0, 300, 60));
            await Ui.Settle();
            Assert.Single(Ui.All<AccessText>(button));
            Assert.DoesNotContain(Ui.All<TextBlock>(button), t => t.Text.Contains('_'));
        }
    });

    [Fact]
    public void HighContrast_swaps_color_dictionary() => Ui.Run(async () =>
    {
        var resources = Application.Current.Resources;
        try
        {
            ThemeManager.Apply(resources, true);
            await Ui.Settle();
            Assert.Equal(SystemColors.WindowTextBrush.Color, ((SolidColorBrush)resources["BrushText"]).Color);
            Assert.Equal(SystemColors.WindowBrush.Color, ((SolidColorBrush)resources["BrushSurface"]).Color);

            // A control already on screen follows the swap (DynamicResource), no restart.
            var box = new TextBox();
            var window = new Window { Content = box }; // never shown: Windows of the application are the ones told about the swap
            await Ui.Settle();
            Assert.NotNull(box.Style);
            Assert.Equal(SystemColors.WindowTextBrush.Color, ((SolidColorBrush)box.Foreground).Color);

            ThemeManager.Apply(resources, false);
            await Ui.Settle();
            Assert.Equal(Color.FromRgb(0x1F, 0x24, 0x30), ((SolidColorBrush)resources["BrushText"]).Color);
            Assert.Equal(Color.FromRgb(0x1F, 0x24, 0x30), ((SolidColorBrush)box.Foreground).Color);
            Assert.Single(resources.MergedDictionaries, d => d.Contains("BrushText"));
            window.Close();
        }
        finally { ThemeManager.Apply(resources, false); }
    });

    [Fact]
    public void Both_color_dictionaries_have_the_same_keys() => Ui.Run(() =>
    {
        ResourceDictionary Load(string name) => new() { Source = new Uri($"pack://application:,,,/PS2Kit.App;component/Themes/{name}.xaml") };
        var light = Load("Colors.Light").Keys.Cast<object>().Select(k => k.ToString()!).Order().ToList();
        var contrast = Load("Colors.HighContrast").Keys.Cast<object>().Select(k => k.ToString()!).Order().ToList();
        Assert.Equal(light, contrast);
        foreach (var key in new[] { "BrushText", "BrushTextMuted", "BrushBackground", "BrushSurface", "BrushBorder", "BrushAccent", "BrushAccentText",
                     "BrushFocus", "BrushDisabled", "BrushError", "BrushWarning", "BrushSuccess", "BrushInfo", "BrushErrorBackground",
                     "BrushWarningBackground", "BrushSuccessBackground", "BrushInfoBackground" })
            Assert.Contains(key, light);
        return Task.CompletedTask;
    });

    [Fact]
    public void Tokens_have_the_four_sizes_and_three_spaces() => Ui.Run(() =>
    {
        var r = Application.Current.Resources;
        Assert.Equal([12.0, 14.0, 18.0, 24.0], new[] { "FontSizeSmall", "FontSizeBody", "FontSizeTitle", "FontSizeHero" }.Select(k => (double)r[k]).ToArray());
        Assert.Equal([4.0, 8.0, 16.0], new[] { "SpaceS", "SpaceM", "SpaceL" }.Select(k => ((Thickness)r[k]).Left).ToArray());
        Assert.Equal([4.0, 8.0, 16.0], new[] { "SpaceSSize", "SpaceMSize", "SpaceLSize" }.Select(k => (double)r[k]).ToArray());
        return Task.CompletedTask;
    });

    [Fact]
    public void Banner_styles_exist() => Ui.Run(() =>
    {
        foreach (var key in new[] { "ErrorBanner", "WarningBanner", "InfoBanner", "SuccessBanner" })
            Assert.IsType<Style>(Application.Current.Resources[key]);
        return Task.CompletedTask;
    });

    [Fact]
    public void Every_control_style_exists() => Ui.Run(() =>
    {
        foreach (var type in new[] { typeof(TextBox), typeof(ComboBox), typeof(CheckBox), typeof(RadioButton), typeof(Expander),
                     typeof(ListBox), typeof(System.Windows.Controls.Primitives.ScrollBar), typeof(DataGrid), typeof(System.Windows.Controls.Primitives.DataGridColumnHeader),
                     typeof(ToolTip), typeof(Button) })
            Assert.IsType<Style>(Application.Current.Resources[type]);
        return Task.CompletedTask;
    });

    [Fact]
    public void Primary_and_nav_buttons_show_focus() => Ui.Run(() =>
    {
        var r = Application.Current.Resources;
        var focus = (Style)r["FocusVisual"];
        foreach (var (key, control) in new (string, Control)[] { ("PrimaryButton", new Button()), ("NavButton", new RadioButton()), ("LinkButton", new Button()), ("CardListItem", new ListBoxItem()) })
        {
            control.Style = (Style)r[key];
            Assert.Same(focus, control.FocusVisualStyle);
            Assert.True(control.Focusable);
        }
        foreach (var type in new[] { typeof(TextBox), typeof(ComboBox), typeof(CheckBox), typeof(RadioButton), typeof(Expander), typeof(Button) })
        {
            var style = (Style)r[type];
            Assert.Contains(style.Setters.OfType<Setter>(), s => s.Property == FrameworkElement.FocusVisualStyleProperty);
        }
        return Task.CompletedTask;
    });

    [Fact]
    public void High_contrast_selection_pairs_are_system_pairs_that_go_together() => Ui.Run(() =>
    {
        var resources = Application.Current.Resources;
        try
        {
            ThemeManager.Apply(resources, true);
            Color C(string key) => ((SolidColorBrush)resources[key]).Color;
            var allowed = new[]
            {
                (SystemColors.WindowColor, SystemColors.WindowTextColor),
                (SystemColors.HighlightColor, SystemColors.HighlightTextColor),
                (SystemColors.HotTrackColor, SystemColors.WindowColor),
            };
            // fill, text drawn on it: selected rows and cards, cards, primary buttons and the nav's selected item.
            foreach (var (fill, text) in new[] { ("BrushAccentSoft", "BrushOnAccentSoft"), ("BrushSurface", "BrushText"), ("BrushSurface", "BrushTextMuted"),
                         ("BrushBackground", "BrushText"), ("BrushAccent", "BrushAccentText"), ("BrushNav", "BrushNavText") })
            {
                Assert.NotEqual(C(fill), C(text));
                Assert.Contains((C(fill), C(text)), allowed);
            }
            Assert.NotEqual(C("BrushSurface"), C("BrushSelectionOutline")); // a selected card or row still shows a mark
        }
        finally { ThemeManager.Apply(resources, false); }
        return Task.CompletedTask;
    });

    [Fact]
    public void Attach_reacts_only_to_the_high_contrast_setting() => Ui.Run(async () =>
    {
        var resources = Application.Current.Resources;
        try
        {
            ThemeManager.OnSystemParameterChanged(Application.Current, nameof(SystemParameters.FocusBorderWidth), () => true);
            await Ui.Settle();
            Assert.Equal(Color.FromRgb(0x1F, 0x24, 0x30), ((SolidColorBrush)resources["BrushText"]).Color);
            ThemeManager.OnSystemParameterChanged(Application.Current, nameof(SystemParameters.HighContrast), () => true);
            await Ui.Settle();
            Assert.Equal(SystemColors.WindowTextBrush.Color, ((SolidColorBrush)resources["BrushText"]).Color);
            ThemeManager.OnSystemParameterChanged(Application.Current, nameof(SystemParameters.HighContrast), () => false);
            await Ui.Settle();
            Assert.Equal(Color.FromRgb(0x1F, 0x24, 0x30), ((SolidColorBrush)resources["BrushText"]).Color);
        }
        finally { ThemeManager.Apply(resources, false); }
    });

    // E-15: the window built in code has the font and the colours of the theme, by reference (High Contrast swaps them).
    [Fact]
    public void The_optical_drive_window_uses_the_theme() => Ui.Run(() =>
    {
        var (window, list) = PS2Kit.App.Services.DialogService.OpticalWindow(
            [new PS2Kit.Core.Games.OpticalDrive("E:", "DISCO", true)], owner: null);

        Assert.Equal((double)Application.Current.FindResource("FontSizeBody"), window.FontSize);
        Assert.Same(Application.Current.FindResource("BrushText"), window.Foreground);
        Assert.Same(Application.Current.FindResource("BrushBackground"), window.Background);
        Assert.Equal("Segoe UI", window.FontFamily.Source);
        Assert.Equal(0, list.SelectedIndex);
        return Task.CompletedTask;
    });

    // E-20: the button that confirms deleting is the red one, like in the other windows that delete.
    [Fact]
    public void The_confirm_button_of_a_dangerous_question_is_red() => Ui.Run(() =>
    {
        var dialog = new PS2Kit.App.Views.ConfirmDangerDialog("Apagar?", "Apagar");
        Assert.Same(Application.Current.FindResource("DangerButton"), dialog.ConfirmButton.Style);
        Assert.True(dialog.CancelButton.IsDefault);
        return Task.CompletedTask;
    });

    // E-20: with the program in the background no window is active; a new dialog still belongs to the main window when it is alone.
    [Fact]
    public void A_dialog_with_no_active_window_belongs_to_the_main_window() => Ui.Run(() =>
    {
        var main = new Window();
        var other = new Window();   // never shown: not visible, so not a dialog in front
        Assert.Same(main, PS2Kit.App.Services.DialogService.OwnerAmong([main, other], main));
        Assert.Null(PS2Kit.App.Services.DialogService.OwnerAmong([], null));
        return Task.CompletedTask;
    });
}
