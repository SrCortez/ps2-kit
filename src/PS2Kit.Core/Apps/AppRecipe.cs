using System.Text.Json;
using System.Text.Json.Serialization;

namespace PS2Kit.Core.Apps;

public enum AppKind { App, Language }

/// <summary>An INI line to set after installing (e.g. where Cheat Device boots next).</summary>
public sealed record IniSet(string File, string Key, string Value);

/// <summary>
/// The build of an app that was tried with this PS2 Kit: where it is, how big and its checksum, all fixed here. It is what
/// "Instalar" brings unless the user asks for the newest. <c>Version</c> and <c>Date</c> are the ones the newest-version lookup
/// gave for this same build, so both ways share one folder of the cache.
/// </summary>
public sealed record TestedRelease(string Version, DateTimeOffset? Date, string Url, long Size, string Sha256);

/// <summary>How to get and install one app. Only addresses, names, sizes and checksums: nothing from third parties is embedded.</summary>
public sealed record AppRecipe(
    string Id, AppKind Kind, string Title, string Summary, string Source, string Folder,
    string? Boot, string? ReleaseApi, string Asset, string? Url, long? Size, string? Sha256,
    string? Version, string? Inner, IReadOnlyList<string> Files, IniSet? Ini, TestedRelease? Tested = null)
{
    /// <summary>True when "Instalar" brings the tested build: its address and checksum are fixed here and GitHub is not asked.</summary>
    public bool IsTestedPin => ReleaseApi is null && Tested is not null;

    /// <summary>
    /// The same recipe pointing at its tested build (no lookup: address, size and checksum fixed, like Cheat Device);
    /// the recipe itself when it has no tested build or is fixed already.
    /// </summary>
    public AppRecipe Pinned() => ReleaseApi is not null && Tested is { } t
        ? this with { ReleaseApi = null, Url = t.Url, Size = t.Size, Sha256 = t.Sha256, Version = t.Version }
        : this;
}

public sealed record AppRecipeSet(IReadOnlyList<AppRecipe> Apps)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppRecipeSet LoadDefault()
    {
        using var stream = typeof(AppRecipeSet).Assembly.GetManifestResourceStream("apps-sources.json")
            ?? throw new InvalidOperationException("Recurso apps-sources.json ausente: reinstale o PS2 Kit.");
        return JsonSerializer.Deserialize<AppRecipeSet>(stream, Options)
            ?? throw new InvalidOperationException("apps-sources.json inválido: reinstale o PS2 Kit.");
    }

    public AppRecipe Get(string id) =>
        Apps.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"apps-sources.json não traz {id}: reinstale o PS2 Kit.");
}
