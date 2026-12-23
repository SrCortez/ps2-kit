using System.Text.RegularExpressions;

namespace PS2Kit.App.Services;

/// <summary>
/// The texts of the Core speak of "o pendrive". On the network library the same failures and space checks are shown
/// with "a biblioteca de rede" instead, so nothing there claims a pendrive is involved. "um pendrive" and "em pendrive"
/// stay: they tell the person to use one. The English texts get the same with "the USB drive", and the Spanish ones with
/// "la memoria USB" (a feminine word, as the library is, so nothing else has to agree again).
/// </summary>
public static partial class LibraryWords
{
    private static readonly Dictionary<string, string> Articles = new(StringComparer.Ordinal)
    {
        ["do"] = "da", ["Do"] = "Da", ["no"] = "na", ["No"] = "Na", ["ao"] = "à", ["Ao"] = "À", ["pelo"] = "pela", ["Pelo"] = "Pela",
        ["o"] = "a", ["O"] = "A", ["este"] = "esta", ["Este"] = "Esta", ["esse"] = "essa", ["Esse"] = "Essa",
        ["seu"] = "sua", ["Seu"] = "Sua", ["outro"] = "outra", ["Outro"] = "Outra", ["num"] = "numa", ["Num"] = "Numa",
    };

    [GeneratedRegex(@"\b(do|Do|no|No|ao|Ao|pelo|Pelo|o|O|este|Este|esse|Esse|seu|Seu|outro|Outro|num|Num)\s+pendrive\b(\s+(conectado|escolhido|verificado|cheio|inteiro|certo|novo))?")]
    private static partial Regex Pendrive();

    // "A biblioteca de rede não está mais conectado" -> "conectada": a word that agreed with "pendrive" a little further on.
    [GeneratedRegex(@"(biblioteca de rede[^.]{0,30}?\b)(conectado|encontrado|escolhido|verificado)\b")]
    private static partial Regex Agreement();

    // English: "the USB drive" and its kind become "the network library"; "a USB drive" stays, as "um pendrive" does.
    [GeneratedRegex(@"\b(the|The|this|This|your|Your|another|Another)((?: (?:chosen|checked|same|right|new|whole))?) USB drive\b")]
    private static partial Regex UsbDrive();

    // Spanish: "la memoria USB" and its kind become "la biblioteca de red"; "una memoria USB" stays.
    [GeneratedRegex(@"\b(la|La|esta|Esta|esa|Esa|tu|Tu|otra|Otra|misma) memoria USB\b")]
    private static partial Regex MemoriaUsb();

    /// <summary>The text with "o pendrive" (and its forms) turned into "a biblioteca de rede"; null stays null.</summary>
    public static string? Fix(string? text) => Fix(text, Language.Current);

    /// <summary>The same, for the texts of <paramref name="language"/>.</summary>
    public static string? Fix(string? text, string language)
    {
        if (text is null) return null;
        if (language == Language.English) return UsbDrive().Replace(text, "$1$2 network library");
        if (language == Language.Spanish) return MemoriaUsb().Replace(text, "$1 biblioteca de red");
        var swapped = Pendrive().Replace(text, m =>
        {
            var head = Articles[m.Groups[1].Value] + " biblioteca de rede";
            return m.Groups[3].Success ? head + " " + Feminine(m.Groups[3].Value) : head;
        });
        return Agreement().Replace(swapped, m => m.Groups[1].Value + Feminine(m.Groups[2].Value));
    }

    private static string Feminine(string adjective) => adjective switch
    {
        "novo" => "nova",
        "certo" => "certa",
        "cheio" => "cheia",
        "inteiro" => "inteira",
        _ => adjective[..^1] + "a",
    };
}
