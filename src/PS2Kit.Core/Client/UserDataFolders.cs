using PS2Kit.Core.Settings;

namespace PS2Kit.Core.Client;

/// <summary>
/// Folders whose disk the Formatar screen must not offer: the PS2 and PS1 games folders of the settings, the folder of Super Nintendo ROMs, the folder of PS1 fixes, the network
/// library (also while that function is hidden) and the stick backups still needed. Only reads the files in <c>dados</c>. See docs/formatacao.md, "Pastas do usuário".
/// </summary>
public static class UserDataFolders
{
    public static IReadOnlyList<string> Read(ClientDataPaths paths)
    {
        // The ROMs of Super Nintendo and the PS1 fixes are the person's too: a disk that holds them is not offered either.
        var settings = new SettingsStore(paths.Settings).Load();
        var others = new[] { settings.SnesFolder, settings.Ps1FixesFolder, settings.NetworkFolder?.Path }
            .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!);
        return [.. Games(paths), .. others];
    }

    /// <summary>The same without the network library: the folders it must never be, contain or be inside of.</summary>
    public static IReadOnlyList<string> Games(ClientDataPaths paths)
    {
        var settings = new SettingsStore(paths.Settings).Load();
        return new[] { settings.LibraryFolder, settings.Ps1Folder }
            .Concat(new BackupRegistry(paths.Backups).FoldersStillNeeded())
            .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!).ToList();
    }
}
