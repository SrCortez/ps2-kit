using System.Runtime.Versioning;
using PS2Kit.Core.Library;

namespace PS2Kit.Core.Sharing;

/// <summary>
/// The one door for every change the program makes in a target (pendrive or network library): create, rename, move,
/// replace and remove. On a pendrive each act is the plain one, as it always was; in the network library every path is
/// proved again right before the act and nothing goes for good (see <see cref="RecycledFiles"/>).
/// </summary>
public interface ITargetFiles
{
    /// <summary>The full path of a new file the caller is about to create (its own <c>.part</c>, a new card), proved fit.</summary>
    string NewFile(string path);

    /// <summary>Creates a folder (and the ones above it, inside the target).</summary>
    void CreateFolder(string path);

    /// <summary>Renames or moves a file; never overwrites.</summary>
    void Move(string from, string to);

    /// <summary>Renames or moves a folder; never overwrites.</summary>
    void MoveFolder(string from, string to);

    /// <summary>Removes a <c>.part</c> file the program itself wrote and left behind. Does nothing when it is not there.</summary>
    void DeletePart(string path);

    /// <summary>Removes a file. Does nothing when it is not there.</summary>
    void Delete(string path);

    /// <summary>Removes a folder and what it holds. Does nothing when it is not there.</summary>
    void DeleteFolder(string path);

    /// <summary>Puts the program's own new file <paramref name="from"/> in the place of <paramref name="to"/>.</summary>
    void Replace(string from, string to);
}

/// <summary>The pendrive: removed for good, as before stage 12.</summary>
public sealed class PermanentFiles : ITargetFiles
{
    public static readonly PermanentFiles Instance = new();

    private PermanentFiles() { }

    public void Delete(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    public void DeleteFolder(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }

    public void Replace(string from, string to) => File.Move(from, to, overwrite: true);

    public string NewFile(string path) => path;

    public void CreateFolder(string path) => Directory.CreateDirectory(path);

    public void Move(string from, string to) => File.Move(from, to, overwrite: false);

    public void MoveFolder(string from, string to) => Directory.Move(from, to);

    public void DeletePart(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}

/// <summary>
/// The network library, a folder of the PC: before each act the folder is proved again (<see cref="NetworkLibrary.Require"/>)
/// and the path proved to be inside it. A removed file goes to the Recycle Bin; the one exception is the library name of a
/// game whose original stays in a games folder (<see cref="GameLink.RemoveSecondName"/>). Folders are never removed.
/// </summary>
/// <param name="gamesFolders">The PS2 and PS1 games folders, read at each act.</param>
[SupportedOSPlatform("windows")]
public sealed class RecycledFiles(
    NetworkLibrary rule, NetworkFolder library, Func<NetworkLibraryLimits> limits, IRecycleBin bin, Func<IEnumerable<string?>> gamesFolders)
    : ITargetFiles
{
    public static string NotPartText => Texts.TargetFiles_NotPartText;
    public static string NoFolderText => Texts.TargetFiles_NoFolderText;

    public void Delete(string path)
    {
        var full = Check(path);
        if (!File.Exists(full)) return;
        if (GameLink.RemoveSecondName(full, gamesFolders())) return;
        bin.Send(full);
    }

    public void DeleteFolder(string path) => throw new NetworkLibraryException(NoFolderText);

    public void Replace(string from, string to)
    {
        var source = Check(from);
        var target = Check(to);
        if (File.Exists(target)) bin.Send(target);
        File.Move(Check(source), Check(target));   // proved again: the bin may have taken a while
    }

    public string NewFile(string path) => Check(path);

    /// <summary>Each missing folder is created one by one, each proved inside first.</summary>
    public void CreateFolder(string path)
    {
        var full = Check(path);
        var missing = new Stack<string>();
        for (var p = full; !Directory.Exists(p); p = Path.GetDirectoryName(p)!) missing.Push(p);
        while (missing.Count > 0) Directory.CreateDirectory(Check(missing.Pop()));
    }

    public void Move(string from, string to)
    {
        var source = Check(from);
        var target = Check(to);
        File.Move(source, target, overwrite: false);
    }

    public void MoveFolder(string from, string to)
    {
        var source = Check(from);
        var target = Check(to);
        Directory.Move(source, target);
    }

    public void DeletePart(string path)
    {
        var full = Check(path);
        if (!full.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) throw new NetworkLibraryException(NotPartText);
        if (File.Exists(full)) File.Delete(full);
    }

    /// <summary>Right before each act: the library is where it was, and no folder on the way to this path is a link.</summary>
    private string Check(string path)
    {
        rule.RequirePlace(library, limits());
        return rule.RequireInside(library, path);
    }
}
