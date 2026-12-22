using PS2Kit.Core.Apps;

namespace PS2Kit.App.Services;

/// <summary>What the Apps tab needs from the Core; the same calls as <see cref="AppCenter"/>, so the ViewModel can be tested with a fake.</summary>
public interface IAppsBackend
{
    /// <summary>Apps of the catalog (not the language pack).</summary>
    IReadOnlyList<AppRecipe> Catalog { get; }

    Task<AppsSnapshot> ReadAsync(string root, bool checkOnline, bool force, CancellationToken ct);

    /// <summary>
    /// Downloads (checked) and installs a catalog app; the text to show the user. <paramref name="progress"/> gets 0..1 of the whole job.
    /// Throws <see cref="TestedGoneException"/> (nothing written) when the tested version is gone from its source;
    /// <paramref name="newestIfTestedGone"/> is the user's "yes" to installing the newest instead, for this one time.
    /// </summary>
    Task<string> InstallAsync(string root, string appId, bool withLanguage, IProgress<double>? progress, CancellationToken ct,
        bool newestIfTestedGone = false);

    /// <summary>Installs an ELF of the user's computer under <paramref name="name"/>; the text to show the user.</summary>
    Task<string> InstallLocalAsync(string root, string elfPath, string name, CancellationToken ct);

    void Remove(string root, StickApp app);

    /// <summary>The folder the catalog app <paramref name="appId"/> left in the root of the stick (NHDDL's <c>nhddl</c>); null when there is none.</summary>
    LeftoverFound? FindLeftover(string root, string appId);

    /// <summary>Deletes that folder; throws <see cref="PS2Kit.Core.Client.StickEditException"/> when it may not or could not be deleted.</summary>
    void RemoveLeftover(string root, string appId);

    /// <summary>
    /// Writes the <c>KIT-OPL</c> folder; the text to show the user. <paramref name="progress"/> gets 0..1 of the whole job.
    /// <see cref="TestedGoneException"/> and <paramref name="newestIfTestedGone"/> as in <see cref="InstallAsync"/>.
    /// </summary>
    Task<string> BuildKitAsync(string root, IProgress<double>? progress, CancellationToken ct, bool newestIfTestedGone = false);

    bool KitExists(string root);
}
