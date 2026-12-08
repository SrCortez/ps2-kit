using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.Capacity;

/// <summary>Where the capacity test writes. The real one is <see cref="FolderTestStore"/>.</summary>
public interface ITestStore
{
    /// <summary>Free space in bytes. Throws when the drive is no longer there.</summary>
    long FreeBytes { get; }

    /// <summary>Size of the whole volume in bytes; zero or less when unknown.</summary>
    long TotalBytes { get; }

    /// <summary>Serial number of the volume that is there now; null when it cannot be read.</summary>
    uint? VolumeSerial { get; }

    Stream Create(string name);

    /// <summary>Opens for reading without the Windows cache. Reads are done in whole 1 MiB blocks.</summary>
    Stream OpenUncached(string name);

    /// <summary>
    /// Deletes the test files, including those left by an earlier run that crashed. Throws when the drive is gone:
    /// returning normally means nothing of the test is left there.
    /// </summary>
    void DeleteAll();

    bool HasUserFiles { get; }
}

/// <summary>Names of the test files; the cleanup deletes nothing that does not match exactly.</summary>
internal static partial class TestFileName
{
    public static string For(int index) => string.Create(CultureInfo.InvariantCulture, $"ps2kit-{index:D5}.tst");

    public static bool IsOurs(string name) => Pattern().IsMatch(name);

    [GeneratedRegex(@"\Aps2kit-[0-9]{5}\.tst\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}

/// <summary>
/// Real drive. Works only inside <c>&lt;root&gt;\_teste_ps2kit\</c>.
/// <para>The public constructor takes only a drive root (<c>X:\</c>): a common folder would make the test fill the
/// disk that holds it. It does not check that the drive is removable; that is up to the caller (DiskPolicy).</para>
/// </summary>
public sealed class FolderTestStore : ITestStore
{
    private const string FolderName = "_teste_ps2kit";
    private const string SystemFolderName = "System Volume Information";
    private const string RecycleBinName = "$RECYCLE.BIN";

    /// <summary>Every entry, hidden and system ones included, one level at a time, failing when access is denied.</summary>
    private static readonly EnumerationOptions Everything = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        MatchType = MatchType.Win32,
    };

    private readonly string _root;
    private readonly string _folder;

    public FolderTestStore(string root) : this(root, anyFolder: false) { }

    /// <summary>For the automatic tests only, which use a temp folder and cap the space.</summary>
    internal static FolderTestStore ForFolder(string root) => new(root, anyFolder: true);

    private FolderTestStore(string root, bool anyFolder)
    {
        if (!anyFolder) RequireDriveRoot(root);
        _root = root;
        _folder = Path.Combine(root, FolderName);
    }

    private static void RequireDriveRoot(string root)
    {
        if (root is not [_, ':', '\\'] || !char.IsAsciiLetter(root[0]))
            throw new ArgumentException(@"O teste de capacidade só funciona na raiz de uma unidade, como G:\.", nameof(root));
    }

    public long FreeBytes => new DriveInfo(Path.GetPathRoot(_root)!).AvailableFreeSpace;

    /// <summary>Size of the volume, not of the disk: a partition smaller than the disk hides the rest from the test.</summary>
    public long TotalBytes => new DriveInfo(Path.GetPathRoot(_root)!).TotalSize;

    public uint? VolumeSerial =>
        GetVolumeInformationW(Path.GetPathRoot(_root)!, 0, 0, out uint serial, 0, 0, 0, 0) ? serial : null;

    /// <summary>
    /// Any file counts, hidden and system ones included, except inside <c>System Volume Information</c> and the test
    /// files (by exact name) directly in our own folder, both only at the root, and the <c>desktop.ini</c> of the recycle
    /// bin. Empty folders do not count. What cannot be read, or is a link, counts as a file.
    /// </summary>
    public bool HasUserFiles
    {
        get
        {
            try
            {
                var pending = new Stack<DirectoryInfo>([new DirectoryInfo(_root)]);
                var own = Path.GetFullPath(_folder);
                bool atRoot = true;
                while (pending.TryPop(out var folder))
                {
                    foreach (var entry in folder.EnumerateFileSystemInfos("*", Everything))
                    {
                        if (IsLink(entry)) return true;
                        if (entry is DirectoryInfo sub)
                        {
                            if (!atRoot || !sub.Name.Equals(SystemFolderName, StringComparison.OrdinalIgnoreCase))
                                pending.Push(sub);
                        }
                        else if (!(TestFileName.IsOurs(entry.Name) && folder.FullName.Equals(own, StringComparison.OrdinalIgnoreCase)) &&
                                 !IsRecycleBinMark(entry.Name, folder.FullName)) return true;
                    }
                    atRoot = false;
                }
                return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// The <c>desktop.ini</c> that Explorer itself puts in the recycle bin of the drive, or in the part of one user (named by
    /// the account id). What was deleted is always under another name (<c>$R...</c>, <c>$I...</c>), so it still counts.
    /// </summary>
    private bool IsRecycleBinMark(string name, string folder)
    {
        if (!name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = Path.GetRelativePath(_root, folder).Split(Path.DirectorySeparatorChar);
        return parts[0].Equals(RecycleBinName, StringComparison.OrdinalIgnoreCase)
            && (parts.Length == 1 || (parts.Length == 2 && parts[1].StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsLink(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    public Stream Create(string name)
    {
        var path = PathOf(name);
        RefuseLink(Directory.CreateDirectory(_folder));
        // CreateNew: never overwrites. No .NET buffer: the tester already writes whole blocks.
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0);
    }

    public Stream OpenUncached(string name) => new UncachedReadStream(PathOf(name));

    public void DeleteAll() => CleanLeftoversIn(_root);

    /// <summary>
    /// Deletes the files of an interrupted test, and the test folder if it ends up empty. Only files with our exact
    /// name pattern, only directly in that folder; refuses when the folder is a link. One file that cannot be deleted
    /// does not stop the others; the first error is thrown at the end. True when a file was deleted.
    /// </summary>
    /// <param name="root">Drive root (<c>X:\</c>), as in the constructor.</param>
    public static bool CleanLeftovers(string root)
    {
        RequireDriveRoot(root);
        return CleanLeftoversIn(root);
    }

    /// <summary>Without the drive-root check, for <see cref="DeleteAll"/> and the automatic tests.</summary>
    internal static bool CleanLeftoversIn(string root)
    {
        var folder = new DirectoryInfo(Path.Combine(root, FolderName));
        if (!FolderExists(folder.FullName, root)) return false;
        RefuseLink(folder);

        bool deleted = false;
        Exception? firstError = null;
        foreach (var file in folder.GetFiles("*", Everything))
        {
            if (!TestFileName.IsOurs(file.Name) || IsLink(file)) continue;
            try
            {
                file.Delete();
                deleted = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                firstError ??= e;
            }
        }
        if (firstError is not null) ExceptionDispatchInfo.Throw(firstError);
        if (!folder.EnumerateFileSystemInfos("*", Everything).Any()) folder.Delete();
        return deleted;
    }

    /// <summary>
    /// Directory.Exists answers false to any error, even a drive pulled out. Here "no" means the folder is really not
    /// there, on a drive whose root can still be read; everything else throws.
    /// </summary>
    private static bool FolderExists(string folder, string root)
    {
        try
        {
            return File.GetAttributes(folder).HasFlag(FileAttributes.Directory);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            _ = new DirectoryInfo(root).EnumerateFileSystemInfos("*", Everything).Any();
            return false;
        }
    }

    private string PathOf(string name) => TestFileName.IsOurs(name)
        ? Path.Combine(_folder, name)
        : throw new ArgumentException($"Not a test file name: {name}", nameof(name));

    private static void RefuseLink(DirectoryInfo folder)
    {
        if (IsLink(folder))
            throw new IOException($"A pasta \"{folder.FullName}\" é um atalho para outro lugar, então o PS2 Kit não mexeu nela. " +
                                  "O que fazer: apague esse atalho pelo Explorador de Arquivos e tente de novo.");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool GetVolumeInformationW(string root, nint name, int nameLength, out uint serial,
        nint maxComponent, nint flags, nint fileSystem, int fileSystemLength);
}
