using System.Runtime.Versioning;
using PS2Kit.Core.Check;
using PS2Kit.Core.Library;
using PS2Kit.Core.Sharing;

namespace PS2Kit.App.Services;

/// <summary>What the Games screen may do in the network library; everything else works there as on a pendrive.</summary>
public enum TargetAction
{
    /// <summary>"Em partes (OPL antigo)", ul.cfg repairs and leftover parts.</summary>
    SplitForOldOpl,

    /// <summary>ISO to ZSO and back, in place.</summary>
    Convert,

    /// <summary>Anything of PS1 games (POPS).</summary>
    Ps1,

    /// <summary>The memory cards window: it writes cards of the pendrive.</summary>
    MemoryCards,

    /// <summary>The Super Nintendo section (stage 14): games, covers, saves and emulator settings.</summary>
    SuperNintendo,

    /// <summary>A source that is not a .iso or .zso file of this PC (package, .cue/.bin, .cso, disc in the reader).</summary>
    OtherSource,
}

/// <summary>
/// The one place the App asks "is this target the network library, and may this be done there?". The library counts only
/// while the switch is on (<see cref="PendingFeatures.NetworkLibrary"/>): <paramref name="library"/> gives null otherwise.
/// Before each write in the library the folder is proved again (<see cref="Require"/>); removals and replacements go
/// through <see cref="FilesFor"/>.
/// </summary>
/// <param name="library">The library of the settings, or null when there is none or the switch is off. Read at each use.</param>
/// <param name="gamesFolders">The PS2 and PS1 games folders of the settings, read at each use.</param>
[SupportedOSPlatform("windows")]
public sealed class WriteRules(
    Func<NetworkFolder?> library, NetworkLibrary rule, Func<NetworkLibraryLimits> limits, IRecycleBin bin,
    Func<IEnumerable<string?>> gamesFolders)
{
    public NetworkFolder? Library => library();

    public NetworkLibrary Rule => rule;

    public NetworkLibraryLimits Limits() => limits();

    public IEnumerable<string?> GamesFolders() => gamesFolders();

    /// <summary>
    /// True when <paramref name="root"/> is the network library: by its text, as the drive box gives it, or by its real place
    /// (a test folder chosen with another spelling, a short name or a SUBST letter of the same folder).
    /// </summary>
    public bool IsLibrary(string? root) =>
        root is not null && Library is { } lib
        && (string.Equals(root.TrimEnd('\\'), lib.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || rule.SamePlace(root, lib.Path));

    /// <summary>
    /// The library as an item of the drive box, with the free space of its disk (0 when it cannot be read); null when no
    /// folder is kept or the function is hidden. Only reads.
    /// </summary>
    public DriveChoice? DriveItem()
    {
        if (Library is not { } lib) return null;
        long free = 0;
        try { free = new DriveInfo(Path.GetPathRoot(lib.Path)!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return new DriveChoice(lib.Path, "", FileSystemOf(lib.Path), free, 0, IsFolder: false) { IsNetworkLibrary = true };
    }

    /// <summary>The file system of the library's disk as Windows names it (e.g. NTFS); empty when it cannot be read.</summary>
    private static string FileSystemOf(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(path)!).DriveFormat; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    }

    /// <summary>For good on a pendrive; Recycle Bin (and second names) in the network library.</summary>
    public ITargetFiles FilesFor(string root) =>
        IsLibrary(root) && Library is { } lib ? new RecycledFiles(rule, lib, limits, bin, gamesFolders) : PermanentFiles.Instance;

    /// <summary>
    /// Proves the library again before a write; does nothing for a pendrive. Throws <see cref="NetworkLibraryException"/>, an
    /// <see cref="IOException"/> with our own pt-BR text, so every screen that already shows a disk failure shows it.
    /// </summary>
    public void Require(string root)
    {
        if (Library is not { } lib) return;
        if (IsLibrary(root))
        {
            // Another spelling of the same folder: every path inside would be judged outside the library, so nothing starts.
            if (!string.Equals(root!.TrimEnd('\\'), lib.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new NetworkLibraryException(string.Format(Format.Culture, Strings.Net_OtherSpelling, lib.Path));
            rule.Require(lib, limits());
        }
        // A folder inside the library (or holding it) would write there without its rules.
        else if (root is not null && rule.Nests(root, lib.Path)) throw new NetworkLibraryException(Strings.Net_TargetNests);
    }

    /// <summary>Why <paramref name="action"/> is closed on this target (pt-BR, says what to do); null when it is open.</summary>
    public string? WhyNot(string? root, TargetAction action) => IsLibrary(root) ? ClosedText(action) : null;

    public static string ClosedText(TargetAction action) => action switch
    {
        TargetAction.SplitForOldOpl => Strings.Net_NoSplit,
        TargetAction.Convert => Strings.Net_NoConvert,
        TargetAction.Ps1 => Strings.Net_NoPs1,
        TargetAction.MemoryCards => Strings.Net_NoMemoryCards,
        TargetAction.SuperNintendo => Strings.Net_NoSnes,
        _ => Strings.Net_NoOtherSource,
    };

    /// <summary>
    /// In the network library only the fixes that create a folder or move a file or folder inside it are done, after the
    /// library is proved again; the others throw <see cref="CheckFixException"/>. Nothing for a pendrive.
    /// </summary>
    public void RequireCheckFix(string root, CheckFix fix)
    {
        if (!IsLibrary(root)) return;
        if (fix.Kind is not (FixKind.CreateFolder or FixKind.MoveFile or FixKind.MoveFolder)) throw new CheckFixException(Strings.Net_NoThisFix);
        Require(root);   // NetworkLibraryException: the check window shows a disk failure with our own text
    }

    /// <summary>The game file can get a second name in the library (same NTFS disk); otherwise it must be copied.</summary>
    public static bool CanLink(string source, string root)
    {
        try { return !File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint) && GameLink.CanLink(source, root); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }
}
