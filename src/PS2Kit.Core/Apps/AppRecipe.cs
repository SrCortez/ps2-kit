using System.Text.Json;
using System.Text.Json.Serialization;

namespace PS2Kit.Core.Apps;

/// <summary>
/// <c>App</c>: a line of the catalog. <c>Language</c>: the OPL language pack. <c>Part</c>: a package that only goes along with an app
/// (<see cref="AppRecipe.With"/>, in the app's folder); never a line of the catalog and never installed alone.
/// </summary>
public enum AppKind { App, Language, Part }

/// <summary>
/// The folder an app creates in the root of the stick when it runs on the PS2 (NHDDL: <c>nhddl</c>, with its settings). One plain
/// name, never a path: <see cref="AppInstaller.FindLeftover"/> checks it before anything is looked at.
/// </summary>
public sealed record AppLeftover(string Folder);

/// <summary>An INI line to set after installing (e.g. where Cheat Device boots next).</summary>
public sealed record IniSet(string File, string Key, string Value);

/// <summary>
/// The build of an app that was tried with this PS2 Kit: where it is, how big and its checksum, all fixed here. It is what
/// "Instalar" brings unless the user asks for the newest. <c>Version</c> and <c>Date</c> are the ones the newest-version lookup
/// gave for this same build, so both ways share one folder of the cache.
/// </summary>
public sealed record TestedRelease(string Version, DateTimeOffset? Date, string Url, long Size, string Sha256);

/// <summary>
/// How to get and install one app. Only addresses, names, sizes and checksums: nothing from third parties is embedded.
/// <c>Files</c> are exact names, at most one folder deep (<c>config/system.toml</c>, see <see cref="AppNames.CheckRecipePath"/>).
/// <c>With</c>: the id of a <see cref="AppKind.Part"/> that is downloaded and checked together with this app and written before it.
/// <c>Leftover</c>: the folder the app itself creates in the root of the stick, which removing the app may offer to delete.
/// <c>Logo</c>: the app's own picture, for the cover OPL shows beside it (<see cref="AppCovers"/>); without one the cover has only the name.
/// </summary>
public sealed record AppRecipe(
    string Id, AppKind Kind, string Title, string Summary, string Source, string Folder,
    string? Boot, string? ReleaseApi, string Asset, string? Url, long? Size, string? Sha256,
    string? Version, string? Inner, IReadOnlyList<string> Files, IniSet? Ini, TestedRelease? Tested = null,
    string? With = null, AppLeftover? Leftover = null, AppLogo? Logo = null)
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
            ?? throw new InvalidOperationException(Texts.AppRecipe_LoadDefault);
        return JsonSerializer.Deserialize<AppRecipeSet>(stream, Options)
            ?? throw new InvalidOperationException(Texts.AppRecipe_LoadDefault2);
    }

    public AppRecipe Get(string id) =>
        Apps.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(TextFormat.With(Texts.AppRecipe_Get, id));
}
