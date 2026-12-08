namespace PS2Kit.Core.Cache;

/// <summary>
/// Where PS2 Kit keeps downloaded data (title list, art). Portable: everything lives in the <c>dados</c> folder next to
/// the program, so the whole folder can be moved. Only when that place is read-only does it fall back to the user profile.
/// </summary>
public static class AppPaths
{
    public const string CacheDirEnvVar = "PS2KIT_CACHE_DIR";
    public const string DataFolderName = "dados";

    private static readonly Lazy<string> Default = new(() => ResolveDefault(AppContext.BaseDirectory));

    /// <summary>The folder in <c>PS2KIT_CACHE_DIR</c> when set, else <c>dados\cache</c> next to the program.</summary>
    public static string CacheDir => ResolveCacheDir(Environment.GetEnvironmentVariable(CacheDirEnvVar));

    /// <summary>The <c>dados</c> folder (parent of the default cache), whatever <c>PS2KIT_CACHE_DIR</c> says.</summary>
    public static string DataDir => Path.GetDirectoryName(Default.Value)!;

    /// <summary><c>log</c> beside the default cache folder, whatever <c>PS2KIT_CACHE_DIR</c> says.</summary>
    public static string LogDir => Path.Combine(Path.GetDirectoryName(Default.Value)!, "log");

    public static string ResolveCacheDir(string? overrideDir) =>
        string.IsNullOrWhiteSpace(overrideDir) ? Default.Value : overrideDir;

    /// <summary><c>programDir\dados\cache</c> when it can be written, else <c>%LOCALAPPDATA%\PS2Kit\cache</c>.</summary>
    public static string ResolveDefault(string programDir)
    {
        var portable = Path.Combine(programDir, DataFolderName, "cache");
        if (CanWrite(portable)) return portable;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "PS2Kit", "cache");
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".teste-{Guid.NewGuid():N}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
