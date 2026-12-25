using System.Globalization;
using PS2Kit.Core.Apps;

namespace PS2Kit.App.Tests;

/// <summary>
/// The description and the source of each app of the list are shown in the language of the program: every app (and every
/// part that goes along) has both texts, and the Portuguese ones are the ones of <c>apps-sources.json</c>.
/// </summary>
public sealed class AppDescriptionTextsTests
{
    private static IEnumerable<AppRecipe> Shown => AppRecipeSet.LoadDefault().Apps.Where(r => r.Kind is AppKind.App or AppKind.Part);

    private static string? Text(string prefix, AppRecipe recipe, string culture) =>
        Strings.ResourceManager.GetString(prefix + recipe.Id.ToLowerInvariant().Replace('-', '_'), CultureInfo.GetCultureInfo(culture));

    [Fact]
    public void The_portuguese_texts_are_the_ones_of_the_list_of_apps()
    {
        Assert.NotEmpty(Shown);
        foreach (var recipe in Shown)
        {
            Assert.Equal(recipe.Summary, Text("AppSummary_", recipe, ""));
            Assert.Equal(recipe.Source, Text("AppSource_", recipe, ""));
        }
    }

    [Theory, InlineData("en"), InlineData("es")]
    public void Every_app_has_its_own_texts_in_the_other_languages(string culture)
    {
        foreach (var recipe in Shown)
        {
            Assert.NotEqual(recipe.Summary, Text("AppSummary_", recipe, culture));
            Assert.NotEqual(recipe.Source, Text("AppSource_", recipe, culture));
            // The address of the source is the same in every language; only the words about the licence change.
            Assert.StartsWith(recipe.Source[..recipe.Source.IndexOf(' ')], Text("AppSource_", recipe, culture));
        }
    }
}
