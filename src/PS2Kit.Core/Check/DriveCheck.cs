namespace PS2Kit.Core.Check;

/// <summary>How bad a finding is: <see cref="Problem"/> keeps a game from working, <see cref="Warning"/> may, <see cref="Tip"/> is advice.</summary>
public enum CheckSeverity { Problem, Warning, Tip }

/// <summary>What part of the drive a finding is about (the window groups by it).</summary>
public enum CheckArea { FileSystem, Folders, Games, Art, Ul }

/// <summary>The kinds of change "Corrigir" may make. None of them deletes or replaces a file without a copy of it kept on the drive.</summary>
public enum FixKind
{
    /// <summary>Creates the folder <see cref="CheckFix.Target"/>.</summary>
    CreateFolder,
    /// <summary>Renames or moves the file <see cref="CheckFix.Source"/> to <see cref="CheckFix.Target"/>.</summary>
    MoveFile,
    /// <summary>Renames or moves the folder <see cref="CheckFix.Source"/> to <see cref="CheckFix.Target"/>.</summary>
    MoveFolder,
    /// <summary>Converts each art of <see cref="CheckFix.Files"/> to PNG, with the originals copied to <see cref="CheckFix.Target"/> first (see <c>ArtRepair</c>).</summary>
    ConvertArt,
    /// <summary>Opens the repair of the list of games in parts (<c>UlRepair</c>); <see cref="CheckFix.Target"/> is the ul.cfg path.</summary>
    RepairUl,
    /// <summary>Joins the game in parts <see cref="CheckFix.Code"/> into one ISO (<c>UlToIso</c>), asked on the Games screen.</summary>
    UlToIso,
}

/// <summary>A safe change for one finding. Paths are full paths inside the checked root.</summary>
/// <param name="Description">What will happen, in pt-BR, shown in the confirmation ("Renomear X para Y").</param>
/// <param name="Files">The files of <see cref="FixKind.ConvertArt"/> (full paths); null for the other kinds.</param>
/// <param name="Code">Only for <see cref="FixKind.UlToIso"/>: the game to turn into an ISO.</param>
public sealed record CheckFix(FixKind Kind, string? Source, string Target, string Description, IReadOnlyList<string>? Files = null,
    Games.GameCode? Code = null);

/// <summary>One finding of the check, in pt-BR.</summary>
/// <param name="Title">Short line: what is wrong.</param>
/// <param name="Explanation">Why it matters and what to do.</param>
/// <param name="Path">The file or folder it is about (full path), when there is one.</param>
public sealed record CheckIssue(CheckSeverity Severity, CheckArea Area, string Title, string Explanation, string? Path = null, CheckFix? Fix = null);

/// <summary>What Windows says about the volume: file system name ("FAT32", "exFAT", "NTFS") and cluster size in bytes.</summary>
public sealed record VolumeFacts(string FileSystem, int ClusterBytes);

/// <summary>Knobs of the check. The sizes exist so tests can use tiny files instead of real game images.</summary>
/// <param name="Volume">Null when the target is a plain folder (no file system to judge).</param>
/// <param name="Today">Names the folder of the original art; null means the date of the computer.</param>
public sealed record CheckOptions(
    VolumeFacts? Volume = null,
    long CdMaxBytes = 734_003_200,
    long Fat32LimitBytes = 4L * 1024 * 1024 * 1024,
    long UlPartBytes = Ul.UlSplitter.DefaultPartSize,
    DateOnly? Today = null);

/// <summary>Everything the check found, worst first.</summary>
public sealed record CheckReport(string Root, IReadOnlyList<CheckIssue> Issues, int GamesSeen)
{
    public int Count(CheckSeverity s) => Issues.Count(i => i.Severity == s);
}
