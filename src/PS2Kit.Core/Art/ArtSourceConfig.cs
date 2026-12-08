using System.Text.Json;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Art;

/// <summary>Who owns one art source. <c>Use</c> names the pattern property (or TitleList) it describes.</summary>
public sealed record ArtCreditEntry(string Use, string What, string Owner, string License);

/// <summary>Where art is downloaded from (loaded from the embedded art-sources.json).</summary>
public sealed record ArtSourceConfig(string FullSetPattern, string FrontFallbackPattern, int MaxVariations,
    string? Ps1FullSetPattern = null, IReadOnlyList<ArtCreditEntry>? Credits = null)
{
    /// <summary>The PS1 flavour: PS1 folder of the same art base and no fallback cover (PS1 has none).</summary>
    public ArtSourceConfig ForPs1() => this with
    {
        FullSetPattern = Ps1FullSetPattern
            ?? throw new InvalidOperationException("art-sources.json sem o padrão de PS1: reinstale o PS2 Kit."),
        FrontFallbackPattern = "",
    };

    public static ArtSourceConfig LoadDefault()
    {
        using var stream = typeof(ArtSourceConfig).Assembly.GetManifestResourceStream("art-sources.json")
            ?? throw new InvalidOperationException("Recurso art-sources.json ausente: reinstale o PS2 Kit.");
        return JsonSerializer.Deserialize<ArtSourceConfig>(stream)
            ?? throw new InvalidOperationException("art-sources.json inválido: reinstale o PS2 Kit.");
    }

    /// <summary>Full-set URL for a type token such as COV or SCR_00.</summary>
    public Uri FullSetUri(GameCode code, string typeToken) =>
        new(FullSetPattern.Replace("{code}", code.Value).Replace("{type}", typeToken));

    public Uri FrontFallbackUri(GameCode code) =>
        new(FrontFallbackPattern.Replace("{dashed}", code.Dashed));
}
