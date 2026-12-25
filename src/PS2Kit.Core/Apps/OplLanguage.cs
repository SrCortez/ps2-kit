namespace PS2Kit.Core.Apps;

/// <summary>
/// The language file of the OPL that goes with the language of the program: Spanish for a program in Spanish, Brazilian
/// Portuguese for the others (as it always was). Both come from the same package of the OPL project; only the files
/// taken from it change. <c>RecipeId</c> is the entry of <c>apps-sources.json</c>.
/// </summary>
public sealed record OplLanguage(string RecipeId, string LngFile, string FontFile)
{
    public static readonly OplLanguage Portuguese = new("opl-lang", "lang_Portuguese_BR.lng", "font_Portuguese_BR.ttf");
    public static readonly OplLanguage Spanish = new("opl-lang-es", "lang_Spanish.lng", "font_Spanish.ttf");

    /// <summary>The one of the language the program is running in.</summary>
    public static OplLanguage Current => For(Texts.Language_Code);

    /// <param name="code">"pt", "en" or "es", as in <c>Texts.Language_Code</c>.</param>
    public static OplLanguage For(string? code) => string.Equals(code, "es", StringComparison.OrdinalIgnoreCase) ? Spanish : Portuguese;

    /// <summary>Whether the screen offers a language file with the OPL in the language the program is running in.</summary>
    public static bool IsOffered => Offered(Texts.Language_Code);

    /// <summary>False in English: the OPL already starts in English, so there is no file to offer.</summary>
    public static bool Offered(string? code) => !string.Equals(code, "en", StringComparison.OrdinalIgnoreCase);
}
