using PS2Kit.Core.Themes;

namespace PS2Kit.App.Services;

/// <summary>What the Temas tab needs from the Core, so the ViewModel can be tested with a fake.</summary>
public interface IThemesBackend
{
    /// <summary>The PS2 themes of ThemeLab PS. Throws <see cref="ThemeLabException"/>.</summary>
    Task<IReadOnlyList<CatalogTheme>> ListAsync(CancellationToken ct);

    /// <summary>The picture of a theme; null when it did not come.</summary>
    Task<byte[]?> PreviewAsync(CatalogTheme theme, CancellationToken ct);

    /// <summary>Downloads and checks a theme. The caller closes the package.</summary>
    Task<ThemePackage> DownloadAsync(CatalogTheme theme, IProgress<double>? progress, CancellationToken ct);

    /// <summary>Opens a zip or a folder of the user's computer. The caller closes the package.</summary>
    Task<ThemePackage> OpenAsync(string path);

    Task<IReadOnlyList<StickTheme>> ReadAsync(string root);

    Task InstallAsync(string root, ThemePackage package, ThemeCandidate theme, bool replace, IProgress<double>? progress, CancellationToken ct);

    /// <summary>Where the folder went, from the root of the stick.</summary>
    Task<string> RemoveAsync(string root, StickTheme theme);
}

/// <summary>Real backend: disk work off the screen thread.</summary>
public sealed class ThemesBackend(ThemeLab lab) : IThemesBackend
{
    public Task<IReadOnlyList<CatalogTheme>> ListAsync(CancellationToken ct) => Task.Run(() => lab.ListAsync(ct), ct);
    public Task<byte[]?> PreviewAsync(CatalogTheme theme, CancellationToken ct) => lab.PreviewAsync(theme, ct);
    public Task<ThemePackage> DownloadAsync(CatalogTheme theme, IProgress<double>? progress, CancellationToken ct) => Task.Run(() => lab.DownloadAsync(theme, progress, ct), ct);
    public Task<ThemePackage> OpenAsync(string path) => Task.Run(() => ThemePackage.Open(path));
    public Task<IReadOnlyList<StickTheme>> ReadAsync(string root) => Task.Run(() => StickThemes.Read(root));

    // No token in Task.Run: the Core itself decides until when a cancel is honoured.
    public Task InstallAsync(string root, ThemePackage package, ThemeCandidate theme, bool replace, IProgress<double>? progress, CancellationToken ct) =>
        Task.Run(() => StickThemes.Install(root, package, theme, replace, progress, ct));

    public Task<string> RemoveAsync(string root, StickTheme theme) => Task.Run(() => StickThemes.Remove(root, theme));
}
