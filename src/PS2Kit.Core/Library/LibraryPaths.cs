namespace PS2Kit.Core.Library;

/// <summary>
/// The path arithmetic of the library folder, in one place: the renamer and the ZSO converter must agree on what
/// "inside the library" means. Only text is compared; the disk is never touched.
/// </summary>
internal static class LibraryPaths
{
    /// <summary>
    /// The folder as a full path that ends with exactly one separator: <c>D:\Jogos</c> and <c>D:\Jogos\</c> give
    /// <c>D:\Jogos\</c>, and the root of a drive stays <c>E:\</c> (never <c>E:\\</c>).
    /// </summary>
    public static string Root(string folder) =>
        Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

    /// <summary>True when the two texts name the same folder (final separator and letter case do not count).</summary>
    public static bool SameFolder(string a, string b)
    {
        try { return string.Equals(Root(a), Root(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>True when <paramref name="path"/> (a file or a folder) is the library folder or sits anywhere below it.</summary>
    public static bool IsInside(string libraryFolder, string path)
    {
        try
        {
            return Root(path).StartsWith(Root(libraryFolder), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
