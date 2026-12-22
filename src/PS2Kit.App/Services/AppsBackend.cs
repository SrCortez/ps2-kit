using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;

namespace PS2Kit.App.Services;

/// <summary>Real backend: passes the calls on to the <see cref="AppCenter"/>, off the screen thread where the Core is synchronous.</summary>
public sealed class AppsBackend(AppCenter center) : IAppsBackend
{
    public IReadOnlyList<AppRecipe> Catalog => center.Catalog;

    // The reading (folder scan, hashes) is synchronous inside the Core, so it runs on the pool.
    public Task<AppsSnapshot> ReadAsync(string root, bool checkOnline, bool force, CancellationToken ct) =>
        Task.Run(() => center.ReadAsync(root, checkOnline, force, ct), ct);

    public Task<string> InstallAsync(string root, string appId, bool withLanguage, IProgress<double>? progress, CancellationToken ct,
        bool newestIfTestedGone = false) =>
        Task.Run(() => center.InstallAsync(root, appId, withLanguage, ct, progress, newestIfTestedGone), ct);

    public Task<string> InstallLocalAsync(string root, string elfPath, string name, CancellationToken ct) =>
        Task.Run(() => center.InstallLocalAsync(root, elfPath, name, ct), ct);

    public void Remove(string root, StickApp app) => center.Remove(root, app);

    public LeftoverFound? FindLeftover(string root, string appId) => center.FindLeftover(root, appId);

    public void RemoveLeftover(string root, string appId) => center.RemoveLeftover(root, appId);

    public Task<string> BuildKitAsync(string root, IProgress<double>? progress, CancellationToken ct, bool newestIfTestedGone = false) =>
        Task.Run(() => center.BuildKitAsync(root, ct, progress, newestIfTestedGone), ct);

    public bool KitExists(string root) => OplKit.Exists(root);
}
