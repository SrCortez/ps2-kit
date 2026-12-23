using System.Globalization;
using System.Runtime.CompilerServices;

namespace PS2Kit.App.Tests;

internal static class TestLanguage
{
    /// <summary>The tests read the Portuguese texts whatever the language of the machine that runs them (GitHub runs an English Windows).</summary>
    [ModuleInitializer]
    internal static void Portuguese() => Language.Apply(Language.Portuguese);
}

public sealed class LanguageTests
{
    private static CultureInfo C(string name) => CultureInfo.GetCultureInfo(name);

    [Fact]
    public void Portuguese_Windows_gets_Portuguese_a_Spanish_one_Spanish_any_other_English_and_the_saved_choice_wins()
    {
        Assert.Equal(Language.Portuguese, Language.Resolve(null, C("pt-BR")));
        Assert.Equal(Language.Portuguese, Language.Resolve(null, C("pt-PT")));
        Assert.Equal(Language.English, Language.Resolve(null, C("de-DE")));
        Assert.Equal(Language.English, Language.Resolve(null, C("en-US")));
        Assert.Equal(Language.English, Language.Resolve("en", C("pt-BR")));
        Assert.Equal(Language.Portuguese, Language.Resolve("pt", C("en-US")));
        Assert.Equal(Language.Portuguese, Language.Resolve("xx", C("pt-BR")));
        Assert.Equal(Language.English, Language.Resolve("xx", C("de-DE")));
        Assert.Equal(Language.Spanish, Language.Resolve(null, C("es-MX")));
        Assert.Equal(Language.Spanish, Language.Resolve(null, C("es-ES")));
        Assert.Equal(Language.Spanish, Language.Resolve("es", C("pt-BR")));
        Assert.Equal(Language.English, Language.Resolve("en", C("es-AR")));
    }

    [Fact]
    public void Lang_switch_is_read_whatever_the_case()
    {
        Assert.Equal("en", Language.FromArgs(["--pasta-teste", "--LANG=EN"]));
        Assert.Equal("pt", Language.FromArgs(["--lang=Pt"]));
        Assert.Equal("es", Language.FromArgs(["--Lang=ES"]));
        Assert.Null(Language.FromArgs(["--lang=fr"]));
        Assert.Null(Language.FromArgs(["--lang="]));
        Assert.Null(Language.FromArgs([]));
    }

    [Fact]
    public void Hidden_english_opens_in_portuguese_ignores_the_saved_choice_and_obeys_only_the_switch()
    {
        var hidden = new PendingFeatures(MemoryCardWrites: false, English: false);
        Assert.Equal(Language.Portuguese, Language.ForStart([], "en", C("en-US"), hidden));
        Assert.Equal(Language.English, Language.ForStart(["--lang=en"], null, C("pt-BR"), hidden));
    }

    [Fact]
    public void Shown_english_follows_the_switch_then_the_saved_choice_then_windows()
    {
        var shown = new PendingFeatures(MemoryCardWrites: false, English: true);
        Assert.Equal(Language.Portuguese, Language.ForStart(["--lang=pt"], "en", C("en-US"), shown));
        Assert.Equal(Language.English, Language.ForStart([], "en", C("pt-BR"), shown));
        Assert.Equal(Language.English, Language.ForStart([], null, C("de-DE"), shown));
        Assert.Equal(Language.Portuguese, Language.ForStart([], null, C("pt-BR"), shown));
        Assert.Equal(Language.Spanish, Language.ForStart([], null, C("es-CL"), shown));
        Assert.Equal(Language.Spanish, Language.ForStart(["--lang=es"], "en", C("pt-BR"), shown));
    }

    [Fact]
    public void English_is_on_in_both_builds()
    {
        Assert.True(PendingFeatures.Current.English);
    }

    [Fact]
    public void The_program_chooses_its_language_before_any_text_and_shows_the_switch_only_with_english_shown()
    {
        var app = File.ReadAllText(Path.Combine(LayoutTests.AppSource(), "App.xaml.cs"));

        var choose = app.IndexOf("Language.Apply(Language.ForStart(e.Args, new SettingsStore(ClientDataPaths.Default.Settings).Load().Language,", StringComparison.Ordinal);
        Assert.True(choose > 0);
        Assert.True(choose < app.IndexOf("FormatWorker.ExitCodeFor(", StringComparison.Ordinal));
        Assert.Contains("canSwitchLanguage: pending.English", app);
    }

    [Fact]
    public void Numbers_follow_the_language_of_the_texts()
    {
        Assert.Equal(Language.Portuguese, Language.Current);
        Assert.Equal("pt-BR", Language.Culture.Name);
        Assert.Equal("pt-BR", Format.Culture.Name);
        Assert.Equal("pt-BR", PS2Kit.Core.Texts.Culture?.Name);
    }

    [Fact]
    public void Spanish_keeps_the_numbers_of_a_Spanish_Windows_and_uses_Latin_America_on_any_other()
    {
        Assert.Equal("es-AR", Language.CultureFor(Language.Spanish, C("es-AR")).Name);
        Assert.Equal("es-MX", Language.CultureFor(Language.Spanish, C("es-MX")).Name);
        Assert.Equal("es-419", Language.CultureFor(Language.Spanish, C("pt-BR")).Name);
        Assert.Equal("es-419", Language.CultureFor(Language.Spanish, C("es")).Name);
        Assert.Equal("en-US", Language.CultureFor(Language.English, C("es-AR")).Name);
        Assert.Equal("pt-BR", Language.CultureFor(Language.Portuguese, C("es-AR")).Name);
    }

    [Fact]
    public void A_spanish_culture_of_any_country_reads_the_spanish_texts_of_the_screen_and_of_the_core()
    {
        Assert.Equal("Configuración", Strings.ResourceManager.GetString(nameof(Strings.Nav_Settings), C("es-MX")));
        Assert.Equal("Configuración", Strings.ResourceManager.GetString(nameof(Strings.Nav_Settings), C("es-419")));
        Assert.Equal("es", PS2Kit.Core.Texts.ResourceManager.GetString(nameof(PS2Kit.Core.Texts.Language_Code), C("es-AR")));
    }

    [Fact]
    public void Every_language_has_its_own_name_and_the_three_are_offered()
    {
        Assert.Equal(["pt", "en", "es"], Language.All);
        Assert.Equal(["Português", "English", "Español"], Language.All.Select(Language.NameOf));
    }
}
