using System.Text.Json;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Art;

/// <summary>Who owns one art source. <c>Use</c> names the pattern property (or TitleList) it describes.</summary>
public sealed record ArtCreditEntry(string Use, string What, string Owner, string License);

/// <summary>Where art is downloaded from (loaded from the embedded art-sources.json).</summary>
/// <param name="OtherConsoleCoverPattern">The front cover of a game of another console (<see cref="OtherConsoleCovers"/>), with
/// <c>{repo}</c> and <c>{file}</c>; null: none.</param>
/// <param name="OtherConsoleIndexPattern">The list of the names of the covers of one console, with <c>{repo}</c>; null: none.</param>
public sealed record ArtSourceConfig(string FullSetPattern, string FrontFallbackPattern, int MaxVariations,
    string? Ps1FullSetPattern = null, IReadOnlyList<ArtCreditEntry>? Credits = null,
    string? OtherConsoleCoverPattern = null, string? OtherConsoleIndexPattern = null)
{
    /// <summary>The PS1 flavour: PS1 folder of the same art base and no fallback cover (PS1 has none).</summary>
    public ArtSourceConfig ForPs1() => this with
    {
        FullSetPattern = Ps1FullSetPattern
            ?? throw new InvalidOperationException(Texts.ArtSourceConfig_ForPs1),
        FrontFallbackPattern = "",
    };

    public static ArtSourceConfig LoadDefault()
    {
        using var stream = typeof(ArtSourceConfig).Assembly.GetManifestResourceStream("art-sources.json")
            ?? throw new InvalidOperationException(Texts.ArtSourceConfig_LoadDefault);
        return JsonSerializer.Deserialize<ArtSourceConfig>(stream)
            ?? throw new InvalidOperationException(Texts.ArtSourceConfig_LoadDefault2);
    }

    /// <summary>Full-set URL for a type token such as COV or SCR_00.</summary>
    public Uri FullSetUri(GameCode code, string typeToken) =>
        new(FullSetPattern.Replace("{code}", code.Value).Replace("{type}", typeToken));

    public Uri FrontFallbackUri(GameCode code) =>
        new(FrontFallbackPattern.Replace("{dashed}", code.Dashed));
}
