using System.Globalization;

namespace PS2Kit.App;

/// <summary>
/// The language of the program: Portuguese (the texts in <c>Strings.resx</c> and the Core's <c>Texts.resx</c>) or English (the
/// <c>.en.resx</c> beside each). Decided once, at the start, before the first text is read; a change takes effect the next
/// time the program opens. Mold: the same class of the PS3 Kit, extended to the Core's texts.
/// </summary>
public static class Language
{
    public const string Portuguese = "pt";
    public const string English = "en";

    /// <summary>The option that opens the program in one language whatever is saved or hidden, for the review of the English texts.</summary>
    public const string Switch = "--lang=";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

    /// <summary>What is in use now.</summary>
    public static string Current => Strings.Culture?.TwoLetterISOLanguageName == English ? English : Portuguese;

    /// <summary>The other one, for the "switch" button.</summary>
    public static string Other => Current == English ? Portuguese : English;

    /// <summary>Numbers and dates follow the language of the texts ("2,5 GB" or "2.5 GB").</summary>
    public static CultureInfo Culture => Current == English ? EnUs : PtBr;

    /// <summary>The saved choice wins; with none (or an unknown one), Portuguese on a Portuguese Windows and English on any other.</summary>
    public static string Resolve(string? saved, CultureInfo windows) =>
        saved is Portuguese or English ? saved : windows.TwoLetterISOLanguageName == Portuguese ? Portuguese : English;

    /// <summary>
    /// The language of this start: <see cref="Switch"/> wins over everything; while English is hidden (<see cref="PendingFeatures.English"/>)
    /// the program is always in Portuguese and the saved choice is ignored, not lost.
    /// </summary>
    public static string ForStart(IReadOnlyList<string> args, string? saved, CultureInfo windows, PendingFeatures pending) =>
        FromArgs(args) ?? (pending.English ? Resolve(saved, windows) : Portuguese);

    /// <summary>Sets the texts of the App and of the Core, and so the numbers, to <paramref name="language"/> ("pt" or "en").</summary>
    public static void Apply(string language)
    {
        var culture = language == English ? EnUs : PtBr;
        Strings.Culture = culture;
        PS2Kit.Core.Texts.Culture = culture;
    }

    /// <summary>"--lang=en" or "--lang=pt" on the command line, whatever the case; null for anything else.</summary>
    public static string? FromArgs(IReadOnlyList<string> args) =>
        args.Select(a => a.StartsWith(Switch, StringComparison.OrdinalIgnoreCase) ? a[Switch.Length..].ToLowerInvariant() : null)
            .FirstOrDefault(a => a is Portuguese or English);
}
