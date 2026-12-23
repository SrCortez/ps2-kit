using System.Globalization;

namespace PS2Kit.App;

/// <summary>
/// The language of the program: Portuguese (the texts in <c>Strings.resx</c> and the Core's <c>Texts.resx</c>), English (the
/// <c>.en.resx</c> beside each) or Spanish (the <c>.es.resx</c>). Decided once, at the start, before the first text is read; a
/// change takes effect the next time the program opens. Mold: the same class of the PS3 Kit, extended to the Core's texts.
/// </summary>
public static class Language
{
    public const string Portuguese = "pt";
    public const string English = "en";
    public const string Spanish = "es";

    /// <summary>Every language the program speaks, in the order the choice shows them.</summary>
    public static IReadOnlyList<string> All { get; } = [Portuguese, English, Spanish];

    /// <summary>The option that opens the program in one language whatever is saved or hidden, for the review of the texts.</summary>
    public const string Switch = "--lang=";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");
    // Spanish of Latin America: where the Windows of the person is not in Spanish, numbers are written as in most of it ("2.5 GB").
    private static readonly CultureInfo Es419 = CultureInfo.GetCultureInfo("es-419");

    /// <summary>What is in use now.</summary>
    public static string Current => Strings.Culture?.TwoLetterISOLanguageName switch
    {
        English => English,
        Spanish => Spanish,
        _ => Portuguese,
    };

    /// <summary>Numbers and dates follow the language of the texts ("2,5 GB" or "2.5 GB").</summary>
    public static CultureInfo Culture => Strings.Culture ?? PtBr;

    /// <summary>The name of a language written in that language, for the choice in the settings.</summary>
    public static string NameOf(string language) => language switch
    {
        English => "English",
        Spanish => "Español",
        _ => "Português",
    };

    /// <summary>
    /// The saved choice wins; with none (or an unknown one), Portuguese on a Portuguese Windows, Spanish on a Spanish one and
    /// English on any other.
    /// </summary>
    public static string Resolve(string? saved, CultureInfo windows) =>
        saved is not null && All.Contains(saved) ? saved : windows.TwoLetterISOLanguageName switch
        {
            Portuguese => Portuguese,
            Spanish => Spanish,
            _ => English,
        };

    /// <summary>
    /// The language of this start: <see cref="Switch"/> wins over everything; while the other languages are hidden
    /// (<see cref="PendingFeatures.English"/>) the program is always in Portuguese and the saved choice is ignored, not lost.
    /// </summary>
    public static string ForStart(IReadOnlyList<string> args, string? saved, CultureInfo windows, PendingFeatures pending) =>
        FromArgs(args) ?? (pending.English ? Resolve(saved, windows) : Portuguese);

    /// <summary>Sets the texts of the App and of the Core, and so the numbers, to <paramref name="language"/> ("pt", "en" or "es").</summary>
    public static void Apply(string language) => Apply(language, CultureInfo.CurrentCulture);

    /// <summary>The same, with the regional format of Windows given: a Spanish one keeps its own numbers and dates.</summary>
    public static void Apply(string language, CultureInfo regional)
    {
        var culture = CultureFor(language, regional);
        Strings.Culture = culture;
        PS2Kit.Core.Texts.Culture = culture;
    }

    /// <summary>The culture of the texts and numbers of <paramref name="language"/> on a Windows with this regional format.</summary>
    public static CultureInfo CultureFor(string language, CultureInfo regional) => language switch
    {
        English => EnUs,
        Spanish => regional.TwoLetterISOLanguageName == Spanish && !regional.IsNeutralCulture ? regional : Es419,
        _ => PtBr,
    };

    /// <summary>"--lang=en", "--lang=es" or "--lang=pt" on the command line, whatever the case; null for anything else.</summary>
    public static string? FromArgs(IReadOnlyList<string> args) =>
        args.Select(a => a.StartsWith(Switch, StringComparison.OrdinalIgnoreCase) ? a[Switch.Length..].ToLowerInvariant() : null)
            .FirstOrDefault(a => a is not null && All.Contains(a));
}
