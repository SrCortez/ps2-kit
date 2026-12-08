using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using PS2Kit.Core.Cache;

namespace PS2Kit.Core.Disks;

/// <summary>
/// Volumes that must never be formatted, by letter and by <c>\\?\Volume{...}\</c> (the second one also covers SUBST
/// letters, links and volumes mounted in folders).
/// </summary>
public sealed record ProtectedPaths(IReadOnlyList<string> Roots)
{
    /// <summary>
    /// What could not be traced to a disk of this PC (for instance PS2 Kit opened from the network, which may even be
    /// a share of the stick itself). While it is not null, <see cref="DiskPolicy"/> refuses every disk.
    /// </summary>
    public string? Unresolved { get; init; }

    /// <summary>
    /// Volumes that hold what the user keeps on purpose (the games folders of the settings, a stick backup not given
    /// back yet). Refused with their own words. They only ever add refusals: see <see cref="WithUserFolders(IEnumerable{string?})"/>.
    /// </summary>
    public IReadOnlyList<string> UserRoots { get; init; } = [];

    /// <summary>Everything protected, for the request to the elevated process (which adds it to its own list).</summary>
    public IReadOnlyList<string> AllRoots => [.. Roots.Union(UserRoots, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Adds the volumes of the user's folders. Unlike the Windows and PS2 Kit folders, one that cannot be traced to a
    /// volume now (network, bad path, drive unplugged) is left out instead of refusing every disk: it is not there to be erased.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public ProtectedPaths WithUserFolders(IEnumerable<string?> folders) => WithUserFolders(folders, VolumePath.PhysicalVolumeOf);

    internal ProtectedPaths WithUserFolders(IEnumerable<string?> folders, Func<string, string?> volumeOf)
    {
        var roots = new List<string>(UserRoots);

        void Add(string? root)
        {
            if (root is not null && !roots.Contains(root, StringComparer.OrdinalIgnoreCase)) roots.Add(root);
        }

        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            string? volume;
            try
            {
                volume = volumeOf(folder);
            }
            catch (Exception)
            {
                volume = null; // a path Windows does not even accept
            }
            // Without the volume the letter says nothing: it may belong to another drive by now.
            if (volume is null) continue;
            Add(VolumePath.LocalRootOf(folder));
            Add(volume);
        }
        return this with { UserRoots = roots };
    }

    /// <summary>
    /// Windows, page files, PS2 Kit itself, its log folder (which may be a link) and the user profile. Hibernation and crash dump files have no entry of
    /// their own: they live in the system drive, which is already here through the Windows folder.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static ProtectedPaths Current() =>
        Build(FoldersInUse(AppPaths.LogDir, Path.Exists), ReadPageFiles(), VolumePath.PhysicalVolumeOf);

    /// <summary>
    /// The log folder comes last. Before the first log it does not exist, so its nearest existing parent stands for it.
    /// A broken link exists but leads nowhere: <see cref="Build"/> reports it and every disk is refused.
    /// </summary>
    internal static IReadOnlyList<string?> FoldersInUse(string logDir, Func<string, bool> exists)
    {
        string? log = logDir;
        while (log is not null && !exists(log)) log = Path.GetDirectoryName(log);
        return
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.SystemDirectory,
            AppContext.BaseDirectory,
            // Differs from BaseDirectory when a single-file program extracts itself to a temporary folder.
            Path.GetDirectoryName(Environment.ProcessPath),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            log,
        ];
    }

    /// <param name="folders">Folders that must exist now and be traced to a volume.</param>
    /// <param name="pageFiles">Page files as Windows writes them; null when the list could not be read.</param>
    /// <param name="volumeOf">Real volume of a folder, or null when unknown.</param>
    internal static ProtectedPaths Build(
        IEnumerable<string?> folders, IReadOnlyList<string>? pageFiles, Func<string, string?> volumeOf)
    {
        var roots = new List<string>();
        string? unresolved = null;

        void Add(string? root)
        {
            if (root is not null && !roots.Contains(root, StringComparer.OrdinalIgnoreCase)) roots.Add(root);
        }

        foreach (var folder in folders)
        {
            var volume = string.IsNullOrWhiteSpace(folder) ? null : volumeOf(folder);
            Add(VolumePath.RootOf(folder));
            Add(volume);
            if (volume is null) unresolved ??= string.IsNullOrWhiteSpace(folder) ? "pasta do Windows ou do PS2 Kit" : folder;
        }

        if (pageFiles is null) unresolved ??= "arquivo de paginação do Windows";
        foreach (var entry in pageFiles ?? [])
        {
            // "?:\pagefile.sys" = Windows picks the drive; the file it picked comes in its own entry.
            if (string.IsNullOrWhiteSpace(entry) || entry.TrimStart().StartsWith("?:", StringComparison.Ordinal)) continue;
            if (VolumePath.LocalRootOf(entry) is not { } root)
            {
                unresolved ??= entry;
                continue;
            }
            // The drive may be unplugged now, so an unknown volume is fine here: the letter still counts.
            Add(root);
            Add(volumeOf(root));
        }
        return new ProtectedPaths(roots) { Unresolved = unresolved };
    }

    /// <summary>Reads what <see cref="PageFilesFrom"/> needs; null when the registry cannot be read.</summary>
    [SupportedOSPlatform("windows")]
    private static List<string>? ReadPageFiles()
    {
        object? configured, existing;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
            if (key is null) return null;
            configured = key.GetValue("PagingFiles");
            existing = key.GetValue("ExistingPageFiles");
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }

        List<string?>? inUse;
        try
        {
            inUse = WmiReader.Query(@"root\cimv2", "SELECT * FROM Win32_PageFileUsage")
                .Select(row => row.GetValueOrDefault("Name") as string)
                .ToList();
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            inUse = null;
        }
        return PageFilesFrom(configured, existing, inUse);
    }

    /// <summary>
    /// Configured page files (even unused ones) plus those in use. An empty list means "read, and there is none", which
    /// is a legitimate setup; null means it could not be known.
    /// </summary>
    /// <param name="configured">Registry value <c>PagingFiles</c>: always a list, empty when page files are off.</param>
    /// <param name="existing">Registry value <c>ExistingPageFiles</c>; may be absent if <paramref name="inUse"/> was read.</param>
    /// <param name="inUse">Names from <c>Win32_PageFileUsage</c>; null when the query failed.</param>
    internal static List<string>? PageFilesFrom(object? configured, object? existing, IReadOnlyList<string?>? inUse)
    {
        if (configured is not string[] files) return null;
        if (existing is not (null or string[])) return null;
        if (existing is null && inUse is null) return null;
        if (inUse is not null && inUse.Contains(null)) return null;
        return [.. files, .. existing as string[] ?? [], .. (inUse ?? []).OfType<string>()];
    }
}
