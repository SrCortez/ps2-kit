namespace PS2Kit.Core.Drive;

/// <summary>Folder layout OPL expects at the root of the drive.</summary>
public static class OplLayout
{
    public static readonly string[] Folders = ["DVD", "CD", "ART", "CFG", "CHT", "VMC", "THM", "APPS", "LNG", "POPS"];

    /// <summary>Creates the missing folders. Never deletes or changes anything that exists.</summary>
    public static void EnsureFolders(string root)
    {
        foreach (var f in Folders) Directory.CreateDirectory(Path.Combine(root, f));
    }
}
