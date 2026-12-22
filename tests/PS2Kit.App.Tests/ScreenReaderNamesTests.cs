using PS2Kit.App.ViewModels;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Themes;

namespace PS2Kit.App.Tests;

/// <summary>
/// Items shown in lists without their own name are read by the screen reader through ToString: without it the reader
/// says the type name ("PS2Kit.App.ViewModels.ThemeCard"), as found on the test stick of 15/12/2026.
/// </summary>
public sealed class ScreenReaderNamesTests
{
    [Fact]
    public void A_step_is_read_by_its_number_and_title_and_says_when_it_is_the_current_one()
    {
        Assert.Equal("2 Arrumar", new StepItem(2, "Arrumar", false).ToString());
        Assert.Equal("1 Ler o pendrive, " + Strings.Client_StepCurrent, new StepItem(1, "Ler o pendrive", true).ToString());
    }

    [Fact]
    public void A_format_choice_is_read_by_its_phrase()
    {
        var choice = new ObjectiveChoice(FormatProfile.All[0], _ => { });
        Assert.Equal(choice.Phrase, choice.ToString());
        Assert.DoesNotContain("PS2Kit.", choice.ToString());
    }

    [Fact]
    public void A_theme_card_is_read_by_the_theme_name()
    {
        var theme = new CatalogTheme("Noite Neon", "SrCortez", "CC BY 4.0", "Cidade", "Um beco.", false, true, "thm_Neon",
            "thm_Neon.zip", 1, new string('a', 64), new Uri("https://themelabps.pages.dev/a.zip"), null, null);
        Assert.Equal("Noite Neon", new ThemeCard(theme).ToString());
    }

    [Fact]
    public void A_theme_on_the_stick_is_read_by_its_name_and_state()
    {
        var row = new StickThemeRow(new StickTheme("Neon", @"G:\THM\thm_Neon", 1, ThemeState.Ready));
        Assert.Equal("Neon, " + row.StateText, row.ToString());
    }
}
