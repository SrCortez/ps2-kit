using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;

namespace PS2Kit.App.Tests;

/// <summary>The English and Spanish texts of the screen (Strings.en.resx, Strings.es.resx) and of the Core (Texts.*.resx) match the Portuguese ones.</summary>
public sealed class EnglishTextsTests
{
    public static TheoryData<string> Sets => new() { "App", "Core" };

    public static TheoryData<string, string> Translations => new() { { "App", "en" }, { "Core", "en" }, { "App", "es" }, { "Core", "es" } };

    private static ResourceManager Manager(string set) => set == "App" ? Strings.ResourceManager : PS2Kit.Core.Texts.ResourceManager;

    private static Dictionary<string, string> Read(string set, string culture)
    {
        var texts = Manager(set).GetResourceSet(CultureInfo.GetCultureInfo(culture), createIfNotExists: true, tryParents: false)
            ?? throw new InvalidOperationException("no texts for " + culture);
        return texts.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    private static string[] Holes(string text) => Regex.Matches(text, @"\{\d+(:[^}]*)?\}").Select(m => m.Value).Distinct().Order().ToArray();

    [Theory, MemberData(nameof(Translations))]
    public void A_translation_has_every_text_with_the_same_holes(string set, string language)
    {
        var pt = Read(set, "");
        var en = Read(set, language);

        Assert.Empty(pt.Keys.Except(en.Keys));
        Assert.Empty(en.Keys.Except(pt.Keys));
        var wrong = pt.Keys.Where(k => !Holes(pt[k]).SequenceEqual(Holes(en[k])) || string.IsNullOrWhiteSpace(en[k])).ToList();
        Assert.Empty(wrong);
    }

    [Theory, MemberData(nameof(Translations))]
    public void A_translation_keeps_the_access_keys_and_the_spaces_at_the_ends(string set, string language)
    {
        var pt = Read(set, "");
        var en = Read(set, language);

        // "_Formatar" gives Alt+F; a text whose Portuguese has a "_" keeps one in English too (codes like SLUS_203.12 are kept as they are).
        Assert.Empty(pt.Keys.Where(k => pt[k].Contains('_') && !en[k].Contains('_')).ToList());
        // Pieces that are joined to others keep their space at the start or at the end.
        Assert.Empty(pt.Keys.Where(k => pt[k].StartsWith(' ') != en[k].StartsWith(' ') || pt[k].EndsWith(' ') != en[k].EndsWith(' ')).ToList());
    }

    [Theory, MemberData(nameof(Sets))]
    public void Nothing_was_left_in_portuguese(string set)
    {
        var pt = Read(set, "");
        var en = Read(set, "en");

        // Accents and common Portuguese words; names written to disk (like LEIA-ME-ATUALIZAR.txt) have neither.
        var portuguese = new Regex(@"[ãõçáéíóúâêôàÃÕÇÁÉÍÓÚÂÊÔ]|\b(não|pendrive|jogos?|arquivos?|pasta|você|tente|confira)\b", RegexOptions.IgnoreCase);
        // The note of the language choice speaks the language chosen, whatever the language on screen.
        string[] other = [nameof(Strings.About_LanguageSavedPt)];
        Assert.Empty(en.Where(e => portuguese.IsMatch(e.Value) && !other.Contains(e.Key)).Select(e => e.Key + ": " + e.Value).ToList());
        // Where both languages may say the same: short names, codes, file names and the filters of the file windows.
        Assert.Empty(pt.Keys.Where(k => pt[k] == en[k] && pt[k].Any(char.IsLetter) && pt[k].Length > 40 && !pt[k].Contains('|') && !k.StartsWith("About_LanguageSaved")).ToList());
    }

    [Theory, MemberData(nameof(Sets))]
    public void Nothing_was_left_in_portuguese_in_spanish(string set)
    {
        var pt = Read(set, "");
        var es = Read(set, "es");

        // Letters and words Spanish does not have; names written to disk (like LEIA-ME-ATUALIZAR.txt) have neither.
        var portuguese = new Regex(@"[ãõçêôàÃÕÇÊÔÀ]|\b(não|pendrive|jogos?|arquivos?|você|tente|confira|uma|são)\b", RegexOptions.IgnoreCase);
        string[] other = [nameof(Strings.About_LanguageSavedPt)];
        Assert.Empty(es.Where(e => portuguese.IsMatch(e.Value) && pt[e.Key] != e.Value && !other.Contains(e.Key)).Select(e => e.Key + ": " + e.Value).ToList());
        Assert.Empty(es.Where(e => Regex.IsMatch(e.Value, @"\b(vosotros|habéis|tenéis|podéis|podés|hacé|elegí)\b")).Select(e => e.Key).ToList());
        // Where both languages may say the same: short names, codes, file names and the filters of the file windows.
        Assert.Empty(pt.Keys.Where(k => pt[k] == es[k] && pt[k].Any(char.IsLetter) && pt[k].Length > 40 && !pt[k].Contains('|') && !other.Contains(k)
            && k != nameof(Strings.About_LanguageSavedEn) && k != nameof(Strings.About_LanguageSavedEs)).ToList());
    }

    [Fact]
    public void The_confirmation_word_is_the_same_in_spanish_and_spanish_says_to_type_it()
    {
        var es = Read("App", "es");
        var pt = Read("App", "");

        Assert.Equal(pt[nameof(Strings.Format_EraseWord)], es[nameof(Strings.Format_EraseWord)]);
        Assert.Contains("escribe {0}", es[nameof(Strings.Format_Instruction)]);
    }

    [Fact]
    public void The_note_of_each_language_is_the_same_in_the_three_files()
    {
        foreach (var key in new[] { nameof(Strings.About_LanguageSavedPt), nameof(Strings.About_LanguageSavedEn), nameof(Strings.About_LanguageSavedEs), nameof(Strings.About_LanguageLabel) })
        {
            Assert.Equal(Read("App", "")[key], Read("App", "en")[key]);
            Assert.Equal(Read("App", "")[key], Read("App", "es")[key]);
        }
    }

    [Fact]
    public void English_says_one_thing_and_many_things()
    {
        var one = Strings.ResourceManager.GetString(nameof(Strings.Client_FixFoundOne), CultureInfo.GetCultureInfo("en"))!;
        var many = Strings.ResourceManager.GetString(nameof(Strings.Client_FixFound), CultureInfo.GetCultureInfo("en"))!;

        Assert.Contains("1 thing ", one);
        Assert.Equal("I found 3 things to tidy up:", string.Format(CultureInfo.InvariantCulture, many, 3));
    }

    [Fact]
    public void The_ps1_help_names_the_tab_as_opl_shows_it_in_english()
    {
        var help = Read("App", "en")[nameof(Strings.Client_Ps1HelpOpl)];
        Assert.Contains("Apps tab", help);
        Assert.DoesNotContain("Applications tab", help);
    }

    [Fact]
    public void The_confirmation_word_is_the_same_in_both_languages_and_english_says_to_type_it()
    {
        var en = Read("App", "en");
        var pt = Read("App", "");

        Assert.Equal(pt[nameof(Strings.Format_EraseWord)], en[nameof(Strings.Format_EraseWord)]);
        Assert.Contains("type {0} exactly", en[nameof(Strings.Format_Instruction)]);
    }
}
