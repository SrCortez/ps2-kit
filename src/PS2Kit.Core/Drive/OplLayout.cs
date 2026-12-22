namespace PS2Kit.Core.Drive;

/// <summary>Folder layout OPL expects at the root of the drive.</summary>
public static class OplLayout
{
    public static readonly string[] Folders = ["DVD", "CD", "ART", "CFG", "CHT", "VMC", "THM", "APPS", "LNG", "POPS"];

    /// <summary>Creates the missing folders. Never deletes or changes anything that exists.</summary>
    /// <param name="files">The door of the target; a plain creation when null (a pendrive).</param>
    public static void EnsureFolders(string root, Sharing.ITargetFiles? files = null)
    {
        foreach (var f in Folders) (files ?? Sharing.PermanentFiles.Instance).CreateFolder(Path.Combine(root, f));
    }
}
