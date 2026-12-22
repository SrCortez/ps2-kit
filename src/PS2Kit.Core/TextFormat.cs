using System.Globalization;

namespace PS2Kit.Core;

/// <summary>
/// Fills the holes ({0}, {1:0.0}) of a text of <c>Texts.resx</c> in the culture of the language in use, so "2,5 GB" in
/// Portuguese and "2.5 GB" in English. Texts saved in files (CFG, CSV separators, JSON) never come through here.
/// </summary>
public static class TextFormat
{
    /// <summary>The culture of the texts: the one the program chose at the start (<see cref="Texts.Culture"/>), or Windows' own.</summary>
    public static CultureInfo Culture => Texts.Culture ?? CultureInfo.CurrentUICulture;

    public static string With(string text, params object?[] args) => string.Format(Culture, text, args);
}
