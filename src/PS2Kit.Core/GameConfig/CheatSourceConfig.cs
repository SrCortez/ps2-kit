using System.Text.Json;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.GameConfig;

/// <summary>
/// Where the widescreen cheats are downloaded from (loaded from the embedded cheat-sources.json). No cheat ships with the
/// program. With <paramref name="Enabled"/> false there is no button, no request and no credit line.
/// </summary>
public sealed record CheatSourceConfig(bool Enabled, string WidePattern, int MaxBytes, string What, string Owner, string License)
{
    public static CheatSourceConfig LoadDefault()
    {
        using var stream = typeof(CheatSourceConfig).Assembly.GetManifestResourceStream("cheat-sources.json")
            ?? throw new InvalidOperationException("Recurso cheat-sources.json ausente: reinstale o PS2 Kit.");
        return JsonSerializer.Deserialize<CheatSourceConfig>(stream)
            ?? throw new InvalidOperationException("cheat-sources.json inválido: reinstale o PS2 Kit.");
    }

    /// <summary>The file of one game. The code is all that goes in the request.</summary>
    public Uri UriFor(GameCode code) => new(WidePattern.Replace("{code}", code.Value));
}
