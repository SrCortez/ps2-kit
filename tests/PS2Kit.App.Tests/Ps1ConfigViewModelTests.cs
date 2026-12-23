using System.Windows;
using System.Windows.Controls;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.Tests;

/// <summary>The "Configurar jogo de PS1" window, through its ViewModel.</summary>
public sealed class Ps1ConfigViewModelTests
{
    private static Ps1ConfigViewModel Window(Ps1Settings? settings = null, bool differ = false, bool global = false,
        bool linesDiffer = false) =>
        new("Crash Bandicoot", new Ps1Config(settings ?? Ps1Settings.Empty, differ, linesDiffer, global));

    [Fact]
    public void Opens_what_the_file_has()
    {
        var w = Window(new Ps1Settings(Ps1SoundMode.Mode3, true, false, true, false, "// nota\n$800AC402 0800"));

        Assert.Equal("Configurar jogo de PS1: Crash Bandicoot", w.WindowTitle);
        Assert.Equal(Ps1SoundMode.Mode3, w.Sound!.Value);
        Assert.Equal((true, false, true, false), (w.FixImage, w.FixStart, w.HdTvFix, w.Smooth));
        Assert.Equal("// nota\r\n$800AC402 0800", w.Other);   // the text box shows Windows line ends
        Assert.True(w.CanSave);
        Assert.Null(w.Problem);
    }

    [Fact]
    public void Sound_choices_are_the_five_of_the_screen()
    {
        var w = Window();
        Assert.Equal([Ps1SoundMode.None, Ps1SoundMode.Mode1, Ps1SoundMode.Mode2, Ps1SoundMode.Mode3, Ps1SoundMode.Mode5],
            w.SoundChoices.Select(c => c.Value));
        Assert.Equal(Strings.Ps1Cfg_SoundNone, w.Sound!.Text);
        Assert.All(w.SoundChoices, c => Assert.False(string.IsNullOrWhiteSpace(c.Text)));
        Assert.All(w.SoundChoices, c => Assert.Equal(c.Text, c.ToString()));   // what a screen reader says
    }

    [Fact]
    public void Result_follows_the_screen()
    {
        var w = Window();
        w.Sound = w.SoundChoices.Single(c => c.Value == Ps1SoundMode.Mode5);
        w.FixStart = true;
        w.Smooth = true;
        w.Other = "// a\r\n$USBDELAY_4\r\n";

        Assert.Equal(new Ps1Settings(Ps1SoundMode.Mode5, false, true, false, true, "// a\n$USBDELAY_4\n"), w.Result);
    }

    [Fact]
    public void Nothing_touched_gives_back_what_was_read()
    {
        var read = new Ps1Settings(Ps1SoundMode.Mode1, false, false, false, true, "// a\n// b");
        Assert.Equal(read, Window(read).Result);
    }

    [Fact]
    public void Conflict_opens_without_a_choice_and_blocks_save()
    {
        var w = Window(Ps1Settings.Empty with { Sound = null, Smooth = true });
        var changes = new List<string?>();
        w.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        Assert.Null(w.Sound);
        Assert.False(w.CanSave);
        Assert.Contains("mais de um modo", w.Problem);

        w.Sound = w.SoundChoices[2];

        Assert.True(w.CanSave);
        Assert.Null(w.Problem);
        Assert.Contains(nameof(w.CanSave), changes);
        Assert.Contains(nameof(w.Problem), changes);
    }

    [Fact]
    public void Typing_a_known_mode_blocks_save()
    {
        var w = Window();
        w.Other = "$COMPATIBILITY_0x02";
        Assert.False(w.CanSave);
        Assert.Equal("O comando $COMPATIBILITY_0x02 já tem uma opção acima. Use a opção e apague a linha.", w.Problem);

        w.Other = "";
        Assert.True(w.CanSave);
    }

    [Fact]
    public void Idle_lines_are_counted()
    {
        var w = Window();
        Assert.Null(w.IdleNote);

        w.Other = "800AC402 0800";
        Assert.Equal("1 linha não começa com $ e não faz nada no PS2.", w.IdleNote);

        w.Other = "800AC402 0800\r\n// nota\r\nSAFEMODE\r\n$USBDELAY_4\r\nqualquer";
        Assert.Equal("3 linhas não começam com $ e não fazem nada no PS2.", w.IdleNote);
        Assert.True(w.CanSave);   // only a warning
    }

    [Fact]
    public void Notes_show_only_when_needed()
    {
        var plain = Window();
        Assert.Null(plain.GlobalNote);
        Assert.Null(plain.OptionsNote);
        Assert.Null(plain.LinesNote);

        var both = Window(differ: true, global: true);
        Assert.Equal("Este pendrive tem também um CHEATS.TXT que vale para todos os jogos de PS1. O programa não mexe nele.", both.GlobalNote);
        Assert.Equal("As opções dos discos deste jogo estão diferentes. A tela mostra as do disco 1; ao salvar uma mudança, as opções ficam iguais em todos os discos.", both.OptionsNote);
        Assert.Null(both.LinesNote);

        var lines = Window(linesDiffer: true);
        Assert.Null(lines.OptionsNote);
        Assert.Equal("Os outros comandos dos discos deste jogo são diferentes: este campo mostra e muda só os do disco 1.", lines.LinesNote);
    }

    [Fact]
    public void The_window_shows_every_choice_and_blocks_salvar_on_a_conflict() => Ui.Run(async () =>
    {
        var vm = Window(Ps1Settings.Empty with { Sound = null }, differ: true, global: true, linesDiffer: true);
        var dialog = new PS2Kit.App.Views.Ps1ConfigDialog { DataContext = vm };   // never shown: only its content is used
        var content = (FrameworkElement)dialog.Content;
        dialog.Content = null;
        content.DataContext = vm;
        Ui.Host(content, 560 - 16, 420 - 40);   // the smallest size the window allows
        await Ui.Settle();

        Assert.Equal(5, Ui.All<ComboBox>(content).Single().Items.Count);
        Assert.Equal(4, Ui.All<CheckBox>(content).Count());
        Assert.Equal(Strings.Ps1Cfg_SecOther, System.Windows.Automation.AutomationProperties.GetName(Ui.All<TextBox>(content).Single()));
        var save = Ui.All<Button>(content).Single(b => Equals(b.Content, Strings.Config_Save));
        Assert.False(save.IsEnabled);
        Assert.Contains(Ui.All<TextBlock>(content), t => t.IsVisible && t.Text == vm.Problem);
        Assert.Contains(Ui.All<TextBlock>(content), t => t.IsVisible && t.Text == vm.GlobalNote);
        Assert.Contains(Ui.All<TextBlock>(content), t => t.IsVisible && t.Text == vm.OptionsNote);
        Assert.Contains(Ui.All<TextBlock>(content), t => t.IsVisible && t.Text == vm.LinesNote);

        vm.Sound = vm.SoundChoices[0];
        await Ui.Settle();
        Assert.True(save.IsEnabled);
        Assert.DoesNotContain(Ui.All<TextBlock>(content), t => t.IsVisible && t.Text.Contains("mais de um modo"));
    });
}
