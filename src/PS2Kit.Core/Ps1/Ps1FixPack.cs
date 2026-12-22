using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PS2Kit.Core.Client;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ps1;

public enum Ps1FixKind { Patch, Trojan }

/// <summary>A <c>PATCH_n.BIN</c> or <c>TROJAN_n.BIN</c> of the pack that passed the checks.</summary>
/// <param name="Name">The name written on the stick, in capitals (<c>PATCH_1.BIN</c>).</param>
/// <param name="Path">Where it is in the pack.</param>
/// <param name="Sha256">Of the bytes read now (lowercase hex); the copy must be these bytes.</param>
public sealed record Ps1FixFile(string Name, string Path, Ps1FixKind Kind, int Number, long Length, string Sha256);

/// <summary>A cheats file of the pack: <c>CHEATS.TXT</c> (for every region) or a <c>.TXT</c> with "CHEATS" and a region in its name.</summary>
/// <param name="Region">Unknown for <c>CHEATS.TXT</c>; the region of the name otherwise.</param>
/// <param name="Text">The text, or null when it could not be used (then <paramref name="Problem"/> says why).</param>
public sealed record Ps1FixCheats(string Name, string Path, Ps1Region Region, string? Text, string Sha256, string? Problem);

/// <summary>
/// A folder of the pack that can be copied (or is shown off, with <paramref name="Refused"/>).
/// </summary>
/// <param name="Name">What the window shows: the path inside the chosen folder, or the chosen folder's name.</param>
/// <param name="CheatsLevels">The cheats files of the folder, then of each folder above it inside the same game, nearest first.</param>
/// <param name="Codes">Codes written in the names of the folder (and the folders above it) or of its files.</param>
/// <param name="Region">The region its name (or the nearest name above that says one) gives.</param>
/// <param name="TitleKey">The title of the nearest name that has one (<see cref="Ps1FixNames.CoreKey"/>).</param>
/// <param name="Refused">Why it cannot be applied; null when it can.</param>
/// <param name="Left">Files that are never used (.xdelta, .ppf).</param>
public sealed record Ps1FixFolder(
    string Path, string Name, IReadOnlyList<Ps1FixFile> Files, IReadOnlyList<IReadOnlyList<Ps1FixCheats>> CheatsLevels,
    IReadOnlyList<GameCode> Codes, Ps1Region Region, string TitleKey, string? Refused, IReadOnlyList<string> Left);

/// <summary>What was read of the pack the person chose.</summary>
public sealed record Ps1FixPack(string Folder, IReadOnlyList<Ps1FixFolder> Folders);

/// <summary>
/// Reads a fix pack the person downloaded (stage 16). Never writes in it. The chosen folder may be the pack, a folder
/// above it or the folder of one game. Up to <paramref name="maxDepth"/> levels and <paramref name="maxItems"/> items;
/// links and system folders are skipped. Only <c>PATCH_[0-9].BIN</c> and <c>TROJAN_[0-9].BIN</c> count (any case), each
/// starting with its own name and number and from 16 bytes to 4 MB; a folder with one of them refused cannot be applied.
/// </summary>
public sealed partial class Ps1FixPackReader(int maxDepth = 6, int maxItems = 10_000)
{
    public const long MinFileBytes = 16;
    public const long MaxFileBytes = 4 * 1024 * 1024;

    private static string MissingText => Texts.Ps1FixPack_MissingText;
    private static string ReadFailedText => Texts.Ps1FixPack_ReadFailedText;
    private static string TooManyText => Texts.Ps1FixPack_TooManyText;
    private static string TooDeepText => Texts.Ps1FixPack_TooDeepText;
    private static string SameNameText => Texts.Ps1FixPack_SameNameText;
    private static string BadSizeText => Texts.Ps1FixPack_BadSizeText;
    private static string BadStartText => Texts.Ps1FixPack_BadStartText;
    private static string UnreadableText => Texts.Ps1FixPack_UnreadableText;
    private static string OnlyImageText => Texts.Ps1FixPack_OnlyImageText;
    private static string CheatsTooBigText => Texts.Ps1FixPack_CheatsTooBigText;
    private static string CheatsNotTextText => Texts.Ps1FixPack_CheatsNotTextText;

    [GeneratedRegex(@"^(?<kind>PATCH|TROJAN)_(?<n>[0-9])\.BIN$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex FixName();

    private sealed class Node(DirectoryInfo dir, Node? parent)
    {
        public DirectoryInfo Dir { get; } = dir;
        public Node? Parent { get; } = parent;
        public List<Node> Children { get; } = [];
        public List<FileInfo> Files { get; } = [];
        public bool HasFixFiles => Files.Any(f => FixName().IsMatch(f.Name) || IsImagePatch(f.Name));
        public bool HasCheats => Files.Any(f => CheatsRegion(f.Name) is not null);
        public bool SubtreeHasFixFiles => HasFixFiles || Children.Any(c => c.SubtreeHasFixFiles);
        public bool SubtreeHasFolders => IsFixFolder || Children.Any(c => c.SubtreeHasFolders);
        public bool IsFixFolder => HasFixFiles || (HasCheats && !Children.Any(c => c.SubtreeHasFixFiles));
    }

    /// <summary>Throws <see cref="StickEditException"/> with a message ready to show.</summary>
    public Ps1FixPack Read(string folder, CancellationToken ct = default)
    {
        DirectoryInfo top;
        try
        {
            top = new DirectoryInfo(Path.GetFullPath(folder));
            if (!top.Exists) throw new StickEditException(MissingText);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(MissingText, e);
        }

        var root = Walk(top, ct);
        var folders = new List<Ps1FixFolder>();
        var queue = new Queue<Node>([root]);
        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var node = queue.Dequeue();
            if (node.IsFixFolder) folders.Add(FolderOf(node, root, ct));
            foreach (var c in node.Children.OrderBy(c => c.Dir.Name, StringComparer.OrdinalIgnoreCase)) queue.Enqueue(c);
        }
        folders.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return new Ps1FixPack(top.FullName, folders);
    }

    /// <summary>The whole tree, without links nor system folders; too many items or levels stop it.</summary>
    private Node Walk(DirectoryInfo top, CancellationToken ct)
    {
        var root = new Node(top, null);
        var queue = new Queue<(Node Node, int Depth)>([(root, 0)]);
        var items = 0;
        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (node, depth) = queue.Dequeue();
            IEnumerable<FileSystemInfo> entries;
            try { entries = node.Dir.EnumerateFileSystemInfos().ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                if (node == root) throw new StickEditException(ReadFailedText, e);
                continue;   // a folder that cannot be read inside the pack is left out
            }
            foreach (var entry in entries)
            {
                if (++items > maxItems)
                    throw new StickEditException(string.Format(CultureInfo.InvariantCulture, TooManyText, maxItems));
                FileAttributes attributes;
                try { attributes = entry.Attributes; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (entry is DirectoryInfo d)
                {
                    if (IsSystem(d, attributes)) continue;
                    if (depth + 1 > maxDepth)
                        throw new StickEditException(string.Format(CultureInfo.InvariantCulture, TooDeepText, maxDepth));
                    var child = new Node(d, node);
                    node.Children.Add(child);
                    queue.Enqueue((child, depth + 1));
                }
                else if (entry is FileInfo f) node.Files.Add(f);
            }
        }
        return root;
    }

    private static bool IsSystem(DirectoryInfo d, FileAttributes a) =>
        (a & FileAttributes.System) != 0
        || d.Name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)
        || d.Name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase);

    private static bool IsImagePatch(string name) =>
        name.EndsWith(".xdelta", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".ppf", StringComparison.OrdinalIgnoreCase);

    /// <summary>Unknown for <c>CHEATS.TXT</c>; the region of a <c>.TXT</c> with "CHEATS" and a region in its name; null otherwise.</summary>
    private static Ps1Region? CheatsRegion(string name)
    {
        if (name.Equals(Ps1CheatsStore.FileName, StringComparison.OrdinalIgnoreCase)) return Ps1Region.Unknown;
        if (!name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || !name.Contains("CHEATS", StringComparison.OrdinalIgnoreCase)) return null;
        var region = Ps1FixNames.RegionOfWords(Path.GetFileNameWithoutExtension(name), tag: false);
        return region == Ps1Region.Unknown ? null : region;
    }

    private Ps1FixFolder FolderOf(Node node, Node root, CancellationToken ct)
    {
        var names = new List<string>();   // the folder, then each one above it, up to the chosen one
        for (var n = node; n is not null; n = n.Parent) names.Add(n.Dir.Name);
        var relative = Path.GetRelativePath(root.Dir.FullName, node.Dir.FullName);
        var display = relative == "." ? root.Dir.Name : relative;

        var codes = new List<GameCode>();
        foreach (var text in names.Concat(node.Files.Select(f => f.Name)))
            foreach (var c in Ps1FixNames.CodesIn(text))
                if (!codes.Contains(c)) codes.Add(c);
        var region = names.Select(Ps1FixNames.RegionOfName).FirstOrDefault(r => r != Ps1Region.Unknown);
        var title = names.Select(Ps1FixNames.CoreKey).FirstOrDefault(k => k.Length > 0) ?? "";

        string? refused = null;
        var files = new List<Ps1FixFile>();
        foreach (var group in node.Files.Where(f => FixName().IsMatch(f.Name))
                     .GroupBy(f => f.Name.ToUpperInvariant()).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (group.Count() > 1)
            {
                refused ??= string.Format(CultureInfo.InvariantCulture, SameNameText, group.Key);
                continue;
            }
            var (file, why) = Check(group.Single());
            if (file is not null) files.Add(file);
            else refused ??= why;
        }
        var left = node.Files.Where(f => IsImagePatch(f.Name)).Select(f => f.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (refused is null && files.Count == 0 && left.Count > 0) refused = OnlyImageText;

        return new Ps1FixFolder(node.Dir.FullName, display, refused is null ? files : [], CheatsLevels(node, root), codes,
            region, title, refused, left);
    }

    /// <summary>
    /// The cheats files of the folder and of each folder above it that still belongs to the same game: a folder above
    /// counts while the folders with fixes inside it are its only one, or variants of it (same title, or only a region,
    /// a version or a kind of fix in the name). The chosen folder is the highest one looked at.
    /// </summary>
    private static List<IReadOnlyList<Ps1FixCheats>> CheatsLevels(Node node, Node root)
    {
        var levels = new List<IReadOnlyList<Ps1FixCheats>>();
        for (var n = node; n is not null; n = n.Parent)
        {
            if (n != node && !SameGame(n)) break;
            var here = n.Files.Where(f => CheatsRegion(f.Name) is not null).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Select(f => ReadCheats(f, CheatsRegion(f.Name)!.Value)).ToList();
            if (here.Count > 0) levels.Add(here);
            if (n == root) break;
        }
        return levels;
    }

    private static bool SameGame(Node parent)
    {
        var withFixes = parent.Children.Where(c => c.SubtreeHasFolders).ToList();
        if (withFixes.Count <= 1) return true;
        var core = Ps1FixNames.CoreKey(parent.Dir.Name);
        return withFixes.All(c => Ps1FixNames.CoreKey(c.Dir.Name) is var k && (k.Length == 0 || k == core));
    }

    private static Ps1FixCheats ReadCheats(FileInfo f, Ps1Region region)
    {
        var bytes = ReadBytes(f.FullName, Ps1CheatsFile.MaxBytes);
        if (bytes is null)
            return new Ps1FixCheats(f.Name, f.FullName, region, null, "", string.Format(CultureInfo.InvariantCulture, CheatsTooBigText, f.Name));
        var sha = Sha(bytes);
        var read = Ps1CheatsStore.Decode(bytes);
        return read is null
            ? new Ps1FixCheats(f.Name, f.FullName, region, null, sha, string.Format(CultureInfo.InvariantCulture, CheatsNotTextText, f.Name))
            : new Ps1FixCheats(f.Name, f.FullName, region, read.Text, sha, null);
    }

    /// <summary>The file checked: name, size and first bytes; or why it is refused.</summary>
    private static (Ps1FixFile? File, string? Why) Check(FileInfo f)
    {
        var m = FixName().Match(f.Name);
        var kind = m.Groups["kind"].Value.Equals("PATCH", StringComparison.OrdinalIgnoreCase) ? Ps1FixKind.Patch : Ps1FixKind.Trojan;
        var number = m.Groups["n"].Value[0] - '0';
        var name = f.Name.ToUpperInvariant();
        byte[]? bytes;
        try { bytes = ReadBytes(f.FullName, MaxFileBytes); }
        catch (StickEditException) { return (null, string.Format(CultureInfo.InvariantCulture, UnreadableText, f.Name)); }
        if (bytes is null || bytes.Length < MinFileBytes) return (null, string.Format(CultureInfo.InvariantCulture, BadSizeText, f.Name));
        if (!StartsWithOwnName(bytes, kind, number)) return (null, string.Format(CultureInfo.InvariantCulture, BadStartText, f.Name));
        return (new Ps1FixFile(name, f.FullName, kind, number, bytes.Length, Sha(bytes)), null);
    }

    /// <summary>A <c>PATCH_n.BIN</c> starts with the text <c>PATCH_n</c>, a <c>TROJAN_n.BIN</c> with <c>TROJAN_n</c>.</summary>
    internal static bool StartsWithOwnName(ReadOnlySpan<byte> bytes, Ps1FixKind kind, int number)
    {
        var head = (kind == Ps1FixKind.Patch ? "PATCH_" : "TROJAN_") + (char)('0' + number);
        if (bytes.Length < head.Length) return false;
        for (var i = 0; i < head.Length; i++)
            if (bytes[i] != head[i]) return false;
        return true;
    }

    /// <summary>
    /// The bytes of a file of the pack, at most <paramref name="max"/>; null when it is bigger. Throws
    /// <see cref="StickEditException"/> when it cannot be read.
    /// </summary>
    internal static byte[]? ReadBytes(string path, long max)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int n;
            while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > max) return null;
            }
            return buffer.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new StickEditException(string.Format(CultureInfo.InvariantCulture, UnreadableText, Path.GetFileName(path)), e);
        }
    }

    internal static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
