using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ps1;

/// <summary>
/// Lists the PS1 games of a folder (.cue + .bin, .zip with a .cue inside, ready .vcd), grouping the discs of one game
/// and remembering what it already read so a second pass is quick.
/// </summary>
public sealed partial class Ps1Library(string indexFile, Func<string, GameCode?>? readCode = null)
{
    // 2: .cue and .zip with wrong .bin names are corrected (stage 10); a "problem" of a .zip saved by 1 may be gone.
    private const int FormatVersion = 2;
    private const int MaxDiscs = 4;
    private readonly Func<string, GameCode?> _readCode = readCode ?? DefaultReadCode;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string MissingCue => Texts.Ps1Library_MissingCue;
    private static string Packed => Texts.Ps1Library_Packed;
    private static string Chd => Texts.Ps1Library_Chd;
    private static string Iso => Texts.Ps1Library_Iso;
    private static string LoneImg => Texts.Ps1Library_LoneImg;
    private static string BadVcd => Texts.Ps1Library_BadVcd;
    private static string BadZip => Texts.Ps1Library_BadZip;
    private static string Locked => Texts.Ps1Library_Locked;
    private static string Unreadable => Texts.Ps1Library_Unreadable;

    private sealed record BinStamp(string Path, long Size, DateTime ModifiedUtc);

    /// <summary>
    /// What was read from one .cue, .zip or .vcd. <see cref="CodeFile"/> is the file the game code is read from
    /// (the first data BIN or the VCD; null for a zip). <see cref="Bins"/> are the files a CUE uses.
    /// <see cref="Note"/>: the names in the .cue were wrong and its files were found by <see cref="CueFiles"/>; it says
    /// which files were used.
    /// </summary>
    private sealed record Entry(string Path, Ps1SourceKind Kind, long Size, DateTime ModifiedUtc, long VcdBytes,
        string? CodeFile, bool CodeRead, string? Code, string? Problem, List<BinStamp>? Bins, string? Note = null);
    /// <param name="Language">The language of the problems and notes kept; an index saved before it was noted is in Portuguese.</param>
    private sealed record Saved(int Version, string Folder, List<Entry> Files, string? Language = null);

    [GeneratedRegex(@"^\s*FILE\s+(?:""(?<n>[^""]*)""|(?<n>\S+))", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex LooseFileLine();

    /// <summary>The folders of a games folder that are left alone (the network library left inside it by an old settings file).</summary>
    public Func<string, IReadOnlyList<string>> Skip { get; init; } = _ => [];

    /// <summary>The language of the texts of the screen now; a saved problem or note in another language is read again.</summary>
    public Func<string> Language { get; init; } = () => Texts.Language_Code;

    public Task<IReadOnlyList<Ps1Game>> LoadAsync(string folder, IProgress<(int Done, int Total)>? progress,
        CancellationToken ct) => Task.Run(() => Load(folder, progress, ct), ct);

    private IReadOnlyList<Ps1Game> Load(string folder, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException(
                TextFormat.With(Texts.Ps1Library_Load, folder));

        var known = ReadSaved(folder);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var skipped = Skip(folder);
        var all = new DirectoryInfo(folder).EnumerateFiles("*", options)
            .Where(f => !Sharing.SkippedFolders.Covers(skipped, f.FullName)).ToList();
        // A .ccd beside a .cue of the same name is the same disc: the .cue is used and the .ccd is not a row of its own.
        var cueNames = new HashSet<string>(all.Where(f => f.Extension.Equals(".cue", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.ChangeExtension(f.FullName, null)), StringComparer.OrdinalIgnoreCase);
        var sources = all.Where(f => KindOf(f.Extension) is not null &&
            !(CueFiles.IsCcd(f.Name) && cueNames.Contains(Path.ChangeExtension(f.FullName, null)))).ToList();

        var entries = new List<Entry>(sources.Count);
        var transient = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int done = 0;
        progress?.Report((0, sources.Count));
        foreach (var f in sources)
        {
            ct.ThrowIfCancellationRequested();
            entries.Add(known.TryGetValue(f.FullName, out var e) && StillValid(e, f) ? e : Read(f, transient));
            progress?.Report((++done, sources.Count));
        }
        Unshare(entries);

        var result = new List<Ps1Game>();
        var groups = entries.GroupBy(
            e => Path.GetDirectoryName(e.Path) + "|" + Ps1Names.BaseName(Path.GetFileNameWithoutExtension(e.Path)),
            StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            var discs = group.OrderBy(e => Ps1Names.DiscNumber(Path.GetFileNameWithoutExtension(e.Path)))
                .ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList();
            discs[0] = WithCode(discs[0]);
            var index = entries.FindIndex(e => e.Path == discs[0].Path);
            entries[index] = discs[0];
            result.Add(ToGame(discs));
        }

        // Files a CUE points to (BINs, or an .img used as BIN) are part of that game, not rows of their own. An .img with
        // a .ccd or .cue of its name belongs to that sheet even when the sheet uses another file (a .cue beside a .ccd).
        var used = new HashSet<string>(entries.SelectMany(e => e.Bins ?? []).Select(b => b.Path), StringComparer.OrdinalIgnoreCase);
        var sheets = new HashSet<string>(all.Where(f => KindOf(f.Extension) == Ps1SourceKind.Cue)
            .Select(f => Path.ChangeExtension(f.FullName, null)), StringComparer.OrdinalIgnoreCase);
        foreach (var f in all)
        {
            if (used.Contains(f.FullName)) continue;
            if (f.Extension.Equals(".img", StringComparison.OrdinalIgnoreCase) && sheets.Contains(Path.ChangeExtension(f.FullName, null))) continue;
            var problem = f.Extension.ToLowerInvariant() switch
            {
                ".bin" => MissingCue,
                ".7z" or ".rar" => Packed,
                ".chd" => Chd,
                ".iso" => Iso,
                ".img" => LoneImg,
                _ => null,
            };
            if (problem is not null) result.Add(Unusable(f.FullName, problem));
        }

        Save(folder, entries.Where(e => !transient.Contains(e.Path)).ToList());
        return result.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// A file never serves two sheets: a corrected sheet that takes a file another sheet also uses gets a problem (the
    /// sheet that names it as written keeps it). Sheets that both name it as written are left as they are.
    /// </summary>
    private static void Unshare(List<Entry> entries)
    {
        var claims = entries.Where(e => e.Problem is null)
            .SelectMany(e => (e.Bins ?? []).Select(b => (b.Path, Entry: e)))
            .GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1);
        foreach (var claim in claims)
        {
            foreach (var (path, e) in claim)
            {
                if (e.Note is null) continue;
                var i = entries.IndexOf(e);
                if (i < 0 || entries[i].Problem is not null) continue;
                entries[i] = e with { Problem = CueFiles.SharedText(Path.GetFileName(path)), Note = null };
            }
        }
    }

    private static Ps1SourceKind? KindOf(string extension) => extension.ToLowerInvariant() switch
    {
        ".cue" or ".ccd" => Ps1SourceKind.Cue,   // the kind is saved as a number in the job: no new value
        ".zip" => Ps1SourceKind.Zip,
        ".vcd" => Ps1SourceKind.Vcd,
        _ => null,
    };

    private static GameCode? DefaultReadCode(string path) =>
        path.EndsWith(".vcd", StringComparison.OrdinalIgnoreCase) ? Ps1Code.FromVcd(path) : Ps1Code.FromBin(path);

    /// <summary>
    /// A saved entry is reused when the file did not change. A CUE also needs its BINs unchanged, and a CUE with a
    /// problem is read again (it is cheap, and the missing BIN may have arrived). So is a corrected CUE: a file of the
    /// folder may have come or gone, and the writing will look again with the same rule.
    /// </summary>
    private static bool StillValid(Entry e, FileInfo f)
    {
        if (e.Size != f.Length || e.ModifiedUtc != f.LastWriteTimeUtc) return false;
        if (e.Kind != Ps1SourceKind.Cue) return true;
        if (e.Problem is not null || e.Note is not null) return false;
        foreach (var b in e.Bins ?? [])
        {
            var bi = new FileInfo(b.Path);
            if (!bi.Exists || bi.Length != b.Size || bi.LastWriteTimeUtc != b.ModifiedUtc) return false;
        }
        return true;
    }

    private static Entry Read(FileInfo f, HashSet<string> transient)
    {
        var kind = KindOf(f.Extension)!.Value;
        var empty = new Entry(f.FullName, kind, f.Length, f.LastWriteTimeUtc, 0, null, false, null, null, null);
        try
        {
            return kind switch
            {
                Ps1SourceKind.Cue => ReadCue(empty),
                Ps1SourceKind.Zip => ReadZip(empty),
                _ => ReadVcd(empty),
            };
        }
        catch (InvalidDataException) when (kind == Ps1SourceKind.Zip)
        {
            return empty with { Problem = BadZip };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Possibly a locked file: show the problem now but read it again next time.
            transient.Add(f.FullName);
            return empty with { Problem = Locked };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return empty with { Problem = Unreadable };
        }
    }

    private static Entry ReadCue(Entry e)
    {
        var folder = Path.GetDirectoryName(e.Path)!;
        CueDisc disc;
        try
        {
            disc = CueFiles.Open(e.Path);
        }
        catch (Ps1FormatException x)
        {
            // Still claim the BINs it names, so they are not listed as "missing .cue".
            var names = CueFiles.IsCcd(e.Path) || new FileInfo(e.Path).Length > CueFiles.MaxSheetBytes
                ? [Path.GetFileNameWithoutExtension(e.Path) + (CueFiles.IsCcd(e.Path) ? ".img" : ".bin")]
                : LooseFileLine().Matches(File.ReadAllText(e.Path)).Select(m => m.Groups["n"].Value).ToList();
            var named = names.Select(n => CueParser.Resolve(folder, n)).OfType<string>().Select(Stamp).ToList();
            return e with { Problem = x.Message, Bins = named };
        }

        var cue = disc.Sheet;
        var bins = disc.Paths.Select(Stamp).ToList();
        try
        {
            VcdHeader.Build(cue, bins.Select(b => b.Size).ToList());
        }
        catch (Ps1FormatException x)
        {
            return e with { Problem = x.Message, Bins = bins };
        }
        return e with
        {
            VcdBytes = VcdHeader.Size + bins.Sum(b => b.Size),
            CodeFile = bins[cue.Tracks[0].FileIndex].Path,
            Bins = bins,
            Note = disc.Corrected ? CueFiles.NoteFor(disc.Paths.Select(Path.GetFileName).ToList()!) : null,
        };
    }

    private static BinStamp Stamp(string path)
    {
        var fi = new FileInfo(path);
        return new BinStamp(fi.FullName, fi.Length, fi.LastWriteTimeUtc);
    }

    private static Entry ReadZip(Entry e)
    {
        using var zip = ZipFile.OpenRead(e.Path);
        (CueSheet Cue, List<ZipArchiveEntry> Bins, string? Note)? game;
        try
        {
            game = Ps1Zip.FindGame(zip);
        }
        catch (Ps1FormatException x)
        {
            return e with { Problem = x.Message };
        }
        if (game is not { } found) return e with { Problem = Ps1Zip.WithoutGame };

        var sizes = found.Bins.Select(b => b.Length).ToList();
        try
        {
            VcdHeader.Build(found.Cue, sizes);
        }
        catch (Ps1FormatException x)
        {
            return e with { Problem = x.Message };
        }
        // The code inside a zip is read only while writing, so the list stays quick.
        return e with { VcdBytes = VcdHeader.Size + sizes.Sum(), Note = found.Note };
    }

    private static Entry ReadVcd(Entry e)
    {
        var head = new byte[0x410];
        using var fs = new FileStream(e.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var n = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return VcdHeader.LooksValid(head.AsSpan(0, n), fs.Length)
            ? e with { VcdBytes = fs.Length, CodeFile = e.Path }
            : e with { Problem = BadVcd };
    }

    /// <summary>Reads the game code of disc 1 once; the result (even "no code") is remembered in the index.</summary>
    private Entry WithCode(Entry e)
    {
        if (e.Problem is not null || e.CodeFile is null || e.CodeRead) return e;
        try
        {
            return e with { CodeRead = true, Code = _readCode(e.CodeFile)?.Value };
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            return e; // try again next time
        }
        catch (Exception x) when (x is not OperationCanceledException)
        {
            return e with { CodeRead = true };
        }
    }

    private static Ps1Game ToGame(List<Entry> discs)
    {
        var first = discs[0];
        var name = Ps1Names.BaseName(Path.GetFileNameWithoutExtension(first.Path));
        var list = discs.Select(d => new Ps1Disc(Ps1Names.DiscNumber(Path.GetFileNameWithoutExtension(d.Path)),
            d.Kind, d.Path, d.VcdBytes, d.ModifiedUtc)).ToList();
        var problem = GroupProblem(list) ?? discs.Select(d => d.Problem).FirstOrDefault(p => p is not null);
        var code = GameCode.TryParse(first.Code, out var c) ? c : (GameCode?)null;
        var note = problem is null ? discs.Select(d => d.Note).FirstOrDefault(n => n is not null) : null;
        return new Ps1Game(first.Path, name, Ps1Names.OplTitle(name), list, code, problem, note);
    }

    private static string? GroupProblem(List<Ps1Disc> discs)
    {
        if (discs.Count > MaxDiscs)
            return TextFormat.With(Texts.Ps1Library_GroupProblem, discs.Count, MaxDiscs);
        var dup = discs.GroupBy(d => d.Number).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
            return TextFormat.With(Texts.Ps1Library_GroupProblem2, dup.Key);
        for (var n = 1; n <= discs[^1].Number; n++)
        {
            if (discs.All(d => d.Number != n))
                return TextFormat.With(Texts.Ps1Library_GroupProblem3, n);
        }
        return null;
    }

    private static Ps1Game Unusable(string path, string problem)
    {
        var name = Ps1Names.BaseName(Path.GetFileNameWithoutExtension(path));
        return new Ps1Game(path, name, Ps1Names.OplTitle(name), [], null, problem);
    }

    private Dictionary<string, Entry> ReadSaved(string folder)
    {
        var map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(indexFile)) return map;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(indexFile));
            if (saved is null || saved.Version != FormatVersion || saved.Files is null ||
                !string.Equals(saved.Folder, folder, StringComparison.OrdinalIgnoreCase))
                return map;
            // An empty entry (a file edited by hand) is skipped: its file is simply read from the disk again. So is a
            // problem or note written in another language: only those files are read again, never the whole folder.
            var sameLanguage = string.Equals(saved.Language ?? "pt", Language(), StringComparison.OrdinalIgnoreCase);
            foreach (var e in saved.Files)
                if (e is not null && !string.IsNullOrEmpty(e.Path) && (sameLanguage || e.Problem is null && e.Note is null)) map[e.Path] = e;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            map.Clear();
        }
        return map;
    }

    private void Save(string folder, List<Entry> entries)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(indexFile));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = indexFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Saved(FormatVersion, folder, entries, Language()), Options));
            File.Move(tmp, indexFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The index is only a speed-up; failing to save it must not block the screen.
        }
    }
}
