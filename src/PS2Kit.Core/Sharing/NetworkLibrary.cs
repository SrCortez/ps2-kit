using System.Globalization;
using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Sharing;

/// <summary>Where the disk of a folder is plugged, as far as Windows can tell.</summary>
public enum DiskPlace { Internal, External, Unknown }

/// <summary>What Windows says of a folder. Read by <see cref="WindowsFolderFacts"/>; faked in tests.</summary>
public interface IFolderFacts
{
    DriveType TypeOf(string root);

    /// <summary><c>\\?\Volume{…}\</c> that really holds the folder; null when it cannot be told.</summary>
    string? PhysicalVolumeOf(string folder);

    /// <summary>The real path of an existing folder (letters, long names, links followed); null when it cannot be told.</summary>
    string? RealPathOf(string folder);

    /// <summary>True when the path itself is a junction, a mount point, a symbolic link or a cloud placeholder.</summary>
    bool IsLink(string path);

    DiskPlace PlaceOf(string folder);

    bool Exists(string folder);

    /// <summary>Names (not paths) of what the folder holds.</summary>
    IReadOnlyList<string> Entries(string folder);

    bool IsReadOnly(string folder);

    /// <summary>
    /// The first link (junction, mount point, symbolic link, cloud placeholder) found anywhere below the folder, or the first
    /// folder below it that cannot be read; null when there is none. Never enters a link.
    /// </summary>
    InsideProblem? ProblemInside(string folder);
}

/// <summary>Something below the library that stops every write: a link (<paramref name="Unreadable"/> false) or a folder that cannot be read.</summary>
public sealed record InsideProblem(string Path, bool Unreadable);

/// <param name="Forbidden">Nothing at, inside or above these (Windows, Program Files, the program and its data).</param>
/// <param name="Personal">Not these themselves, nor above; a new folder inside is fine (profile, Documentos, Downloads…).</param>
/// <param name="UserGames">PS2 and PS1 folders and backups: not at, inside or above.</param>
public sealed record NetworkLibraryLimits(IReadOnlyList<string> Forbidden, IReadOnlyList<string> Personal, IReadOnlyList<string> UserGames)
{
    /// <summary>Folders synced to the internet (OneDrive): not at nor inside (above is the profile, already refused).</summary>
    public IReadOnlyList<string> Cloud { get; init; } = [];

    /// <summary>The limits of this PC: its Windows, program and personal folders, plus <paramref name="userGames"/> (games and backups).</summary>
    public static NetworkLibraryLimits ForThisPc(IEnumerable<string?> userGames)
    {
        static string Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var profile = Special(Environment.SpecialFolder.UserProfile);
        var forbidden = new[]
        {
            Special(Environment.SpecialFolder.Windows), Special(Environment.SpecialFolder.ProgramFiles),
            Special(Environment.SpecialFolder.ProgramFilesX86), Special(Environment.SpecialFolder.CommonApplicationData),
            AppContext.BaseDirectory, Cache.AppPaths.DataDir, Cache.AppPaths.CacheDir,
        };
        var personal = new[]
        {
            profile, Special(Environment.SpecialFolder.MyDocuments), Special(Environment.SpecialFolder.Desktop),
            Special(Environment.SpecialFolder.MyPictures), Special(Environment.SpecialFolder.MyMusic),
            Special(Environment.SpecialFolder.MyVideos), string.IsNullOrEmpty(profile) ? "" : Path.Combine(profile, "Downloads"),
            Special(Environment.SpecialFolder.CommonDocuments), Special(Environment.SpecialFolder.CommonDesktopDirectory),
        };
        var cloud = new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }.Select(Environment.GetEnvironmentVariable);
        static List<string> Clean(IEnumerable<string?> list) => list.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!).ToList();
        return new NetworkLibraryLimits(Clean(forbidden), Clean(personal), Clean(userGames)) { Cloud = Clean(cloud) };
    }
}

/// <summary>The chosen folder (its real path) and the volume it was on when chosen.</summary>
public sealed record NetworkFolder(string Path, string Volume);

/// <summary>A refusal of the network library rule; the message is pt-BR and says what to do.</summary>
public sealed class NetworkLibraryException(string message) : IOException(message);

/// <summary>
/// The one owner of the rule "may PS2 Kit write in this folder of the PC?" (the network library, stage 12). Any doubt is a
/// refusal. <see cref="WhyNot"/> judges a folder before it is chosen; <see cref="Require"/> and <see cref="RequireInside"/>
/// prove it again right before each write.
/// </summary>
public sealed class NetworkLibrary(IFolderFacts facts)
{
    public static string RootText => Texts.NetworkLibrary_RootText;
    public static string NetworkText => Texts.NetworkLibrary_NetworkText;
    public static string ExternalText => Texts.NetworkLibrary_ExternalText;
    public static string SystemText => Texts.NetworkLibrary_SystemText;
    public static string PersonalText => Texts.NetworkLibrary_PersonalText;
    public static string GamesText => Texts.NetworkLibrary_GamesText;
    public static string CloudText => Texts.NetworkLibrary_CloudText;
    public static string OtherThingsText => Texts.NetworkLibrary_OtherThingsText;
    public static string LinkText => Texts.NetworkLibrary_LinkText;
    public static string UnknownText => Texts.NetworkLibrary_UnknownText;
    public static string ReadOnlyText => Texts.NetworkLibrary_ReadOnlyText;
    public static string MissingText => Texts.NetworkLibrary_MissingText;
    public static string MovedText => Texts.NetworkLibrary_MovedText;
    public static string LinkInsideText => Texts.NetworkLibrary_LinkInsideText;
    public static string UnreadableInsideText => Texts.NetworkLibrary_UnreadableInsideText;
    public static string OutsideText => Texts.NetworkLibrary_OutsideText;

    /// <summary>What may already be in a folder chosen as library: the OPL folders and files, and the program's own folders.</summary>
    private static readonly HashSet<string> OplNames = new(
        [.. OplLayout.Folders, "ul.cfg", "games.bin", "desktop.ini", "ARTES-ORIGINAIS", "PS2KIT"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Why the folder cannot be the network library (pt-BR); null when it can. Reads only.</summary>
    public string? WhyNot(string folder, NetworkLibraryLimits limits) => Judge(folder, limits, out _, out _);

    /// <summary>Call only after the user said yes to a folder that passed <see cref="WhyNot"/>; judges it again.</summary>
    public NetworkFolder Accept(string folder, NetworkLibraryLimits limits)
    {
        if (Judge(folder, limits, out var real, out var volume) is { } why) throw new NetworkLibraryException(why);
        return new NetworkFolder(real!, volume!);
    }

    /// <summary>
    /// Same place, same volume and no link, now, still clear of the limits, and no link (nor unreadable folder) anywhere
    /// below it. Throws <see cref="NetworkLibraryException"/>. Called once at the start of each action of the screens.
    /// </summary>
    public void Require(NetworkFolder library, NetworkLibraryLimits limits)
    {
        RequirePlace(library, limits);
        if (Inside(library.Path) is { } problem) throw new NetworkLibraryException(problem);
    }

    /// <summary>
    /// <see cref="Require"/> without the walk below the library: what each single act checks, together with
    /// <see cref="RequireInside"/> on its own paths (a walk per file would make an action of many files slow).
    /// </summary>
    public void RequirePlace(NetworkFolder library, NetworkLibraryLimits limits)
    {
        if (!facts.Exists(library.Path))
            throw new NetworkLibraryException(TextFormat.With(MissingText, library.Path));
        if (LinkOnTheWay(library.Path)
            || !string.Equals(facts.PhysicalVolumeOf(library.Path), library.Volume, StringComparison.OrdinalIgnoreCase)
            || facts.RealPathOf(library.Path) is not { } real || !Same(Norm(real), Norm(library.Path)))
            throw new NetworkLibraryException(MovedText);
        if ((Place(library.Path) ?? Limits(Norm(library.Path), limits)) is { } why) throw new NetworkLibraryException(why);
    }

    /// <summary>The text of a link or an unreadable folder below the library; null when there is none (any doubt is a refusal).</summary>
    private string? Inside(string library)
    {
        InsideProblem? problem;
        try { problem = facts.ProblemInside(library); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { problem = new InsideProblem(library, true); }
        return problem is null ? null
            : TextFormat.With(problem.Unreadable ? UnreadableInsideText : LinkInsideText, problem.Path);
    }

    /// <summary>True when both paths are the same folder, by text or by real place (another spelling, a SUBST letter, a short name).</summary>
    public bool SamePlace(string a, string b) => Places(a).Any(x => Places(b).Any(y => Same(x, y)));

    /// <summary>True when one folder is, holds or sits inside the other, by text or by real place.</summary>
    public bool Nests(string a, string b) => Places(a).Any(x => Places(b).Any(y => Within(x, y) || Within(y, x)));

    /// <summary>The path as written and its real place; empty when it cannot be read as a path.</summary>
    private List<string> Places(string path)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(path)) return list;
        try { list.Add(Norm(path)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return list; }
        try { if (facts.Exists(list[0]) && facts.RealPathOf(list[0]) is { } real) list.Add(Norm(real)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return list;
    }

    /// <summary>The full path, proved to be strictly below the library with no link on the way; throws otherwise.</summary>
    public string RequireInside(NetworkFolder library, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            throw new NetworkLibraryException(OutsideText);
        string full;
        try { full = Norm(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new NetworkLibraryException(OutsideText);
        }
        var lib = Norm(library.Path);
        // A colon after the drive letter is an alternate data stream: never a file of the library.
        if (full.IndexOf(':', 2) >= 0 || !Within(full, lib) || Same(full, lib)) throw new NetworkLibraryException(OutsideText);
        for (var p = full; !Same(p, lib); p = System.IO.Path.GetDirectoryName(p)!)
            if (facts.IsLink(p)) throw new NetworkLibraryException(TextFormat.With(LinkInsideText, p));
        return full;
    }

    private string? Judge(string folder, NetworkLibraryLimits limits, out string? real, out string? volume)
    {
        real = null;
        volume = null;
        if (string.IsNullOrWhiteSpace(folder)) return UnknownText;
        var p = folder.Trim().Replace('/', '\\');
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal) && p.Length >= 6 && p[5] == ':') p = p[4..];
        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return NetworkText;
        if (p.StartsWith(@"\\", StringComparison.Ordinal)) return p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal) ? UnknownText : NetworkText;
        if (p.Length == 2 && char.IsAsciiLetter(p[0]) && p[1] == ':') p += '\\';
        if (p.Length < 3 || !char.IsAsciiLetter(p[0]) || p[1] != ':' || p[2] != '\\') return UnknownText;

        string full;
        try { full = Norm(p); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return UnknownText; }
        var root = System.IO.Path.GetPathRoot(full)!;
        if (Same(full, Norm(root))) return RootText;

        switch (SafeType(root))
        {
            case DriveType.Network: return NetworkText;
            case DriveType.Removable: return ExternalText;
            case DriveType.Fixed: break;
            default: return UnknownText;
        }
        if (!facts.Exists(full)) return UnknownText;
        if (LinkOnTheWay(full)) return LinkText;
        if (facts.PhysicalVolumeOf(full) is not { } vol || facts.RealPathOf(full) is not { } r) return UnknownText;
        var resolved = Norm(r);
        if (!resolved.StartsWith(@"\", StringComparison.Ordinal) && Same(resolved, Norm(System.IO.Path.GetPathRoot(resolved)!))) return RootText;
        if (!Same(resolved, full))
        {
            // SUBST letter or short name: what counts is the real place, judged again.
            if (resolved.Length < 3 || resolved[1] != ':' || SafeType(System.IO.Path.GetPathRoot(resolved)!) != DriveType.Fixed) return UnknownText;
            if (LinkOnTheWay(resolved)) return LinkText;
        }
        if (Place(resolved) is { } where) return where;
        if (Limits(resolved, limits) is { } why) return why;
        if (facts.IsReadOnly(resolved)) return ReadOnlyText;
        foreach (var name in facts.Entries(resolved))
        {
            if (!OplNames.Contains(name)) return OtherThingsText;
            if (facts.IsLink(System.IO.Path.Combine(resolved, name))) return LinkText;
        }
        if (Inside(resolved) is { } inside) return inside;
        real = resolved;
        volume = vol;
        return null;
    }

    private string? Place(string folder) => facts.PlaceOf(folder) switch
    {
        DiskPlace.Internal => null,
        DiskPlace.External => ExternalText,
        _ => UnknownText,
    };

    private DriveType SafeType(string root)
    {
        try { return facts.TypeOf(root); }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return DriveType.Unknown; }
    }

    /// <summary>The folder or one above it, up to the root, is a link of some kind.</summary>
    private bool LinkOnTheWay(string full)
    {
        for (var p = Norm(full); p is not null; p = System.IO.Path.GetDirectoryName(p))
            if (facts.IsLink(p)) return true;
        return false;
    }

    /// <summary>The limit the folder breaks, compared by text and by real place on both sides; null when it breaks none.</summary>
    private string? Limits(string folder, NetworkLibraryLimits limits)
    {
        foreach (var c in Forms(limits.Cloud)) if (Within(folder, c)) return CloudText;
        foreach (var f in Forms(limits.Forbidden)) if (Within(folder, f) || Within(f, folder)) return SystemText;
        foreach (var g in Forms(limits.UserGames)) if (Within(folder, g) || Within(g, folder)) return GamesText;
        foreach (var p in Forms(limits.Personal)) if (Within(p, folder)) return PersonalText;
        return null;
    }

    /// <summary>Each limit as written and, when it exists, its real place (a SUBST letter or a link leads elsewhere).</summary>
    private IEnumerable<string> Forms(IReadOnlyList<string> folders)
    {
        foreach (var f in folders)
        {
            if (string.IsNullOrWhiteSpace(f)) continue;
            string written;
            try { written = Norm(f); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            yield return written;
            string? real = null;
            try { real = facts.Exists(written) ? facts.RealPathOf(written) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            if (real is not null) yield return Norm(real);
        }
    }

    /// <summary>Full path without the last backslash (a root keeps it: <c>D:\</c>).</summary>
    internal static string Norm(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        var trimmed = full.TrimEnd('\\');
        return trimmed.Length == 2 && trimmed[1] == ':' ? trimmed + '\\' : trimmed;
    }

    private static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="child"/> is <paramref name="parent"/> or below it (<c>D:\PS2Rede2</c> is not below <c>D:\PS2Rede</c>).</summary>
    internal static bool Within(string child, string parent) =>
        Same(child, parent) || child.StartsWith(parent.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase);
}
