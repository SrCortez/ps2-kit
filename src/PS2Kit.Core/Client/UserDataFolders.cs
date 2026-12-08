using PS2Kit.Core.Settings;

namespace PS2Kit.Core.Client;

/// <summary>
/// Folders whose disk the Formatar screen must not offer: the PS2 and PS1 games folders of the settings and the stick
/// backups still needed. Only reads the files in <c>dados</c>. See docs/formatacao.md, "Pastas do usuário".
/// </summary>
public static class UserDataFolders
{
    public static IReadOnlyList<string> Read(ClientDataPaths paths)
    {
        var settings = new SettingsStore(paths.Settings).Load();
        return new[] { settings.LibraryFolder, settings.Ps1Folder }
            .Concat(new BackupRegistry(paths.Backups).FoldersStillNeeded())
            .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!).ToList();
    }
}
