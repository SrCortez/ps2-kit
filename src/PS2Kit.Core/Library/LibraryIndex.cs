using System.Text.Json;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Library;

/// <summary>Lists the ISOs of the library folder, remembering what it already read so a second pass is quick.</summary>
public sealed class LibraryIndex(string indexFile, Func<string, DiscInfo>? inspect = null)
{
    /// <summary>The folders of a games folder that are left alone (the network library left inside it by an old settings file).</summary>
    public Func<string, IReadOnlyList<string>> Skip { get; init; } = _ => [];

    /// <summary>The language of the texts of the screen now; a saved problem in another language is read again.</summary>
    public Func<string> Language { get; init; } = () => Texts.Language_Code;

    /// <summary>True: only the ISOs right in the folder ("Olhar também as subpastas" unticked). Asked at each reading.</summary>
    public Func<bool> TopFolderOnly { get; init; } = () => false;

    private const int FormatVersion = 1;
    private readonly Func<string, DiscInfo> _inspect = inspect ?? DiscInspector.Inspect;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _writeLock = new();

    /// <summary>What to tell the user when the library folder is not there.</summary>
    internal static string MissingFolderMessage(string libraryFolder) =>
        TextFormat.With(Texts.LibraryIndex_MissingFolderMessage, libraryFolder);

    private sealed record Entry(string Path, string Name, long SizeBytes, DateTime ModifiedUtc,
        string? Code, DiscMedia? Media, string? Problem);
    /// <param name="Language">The language of the problems kept; an index saved before it was noted is in Portuguese.</param>
    private sealed record Saved(int Version, string LibraryFolder, List<Entry> Games, string? Language = null);

    public Task<IReadOnlyList<LibraryGame>> LoadAsync(string libraryFolder, IProgress<(int Done, int Total)>? progress,
        CancellationToken ct) => Task.Run(() => Load(libraryFolder, progress, ct), ct);

    private IReadOnlyList<LibraryGame> Load(string libraryFolder, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (!Directory.Exists(libraryFolder))
            throw new DirectoryNotFoundException(MissingFolderMessage(libraryFolder));

        var known = ReadSaved(libraryFolder);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = !TopFolderOnly(), IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive,
        };
        var skipped = Skip(libraryFolder);
        var isos = new DirectoryInfo(libraryFolder).EnumerateFiles("*.iso", options)
            .Where(f => !Sharing.SkippedFolders.Covers(skipped, f.FullName)).ToList();

        var result = new List<LibraryGame>(isos.Count);
        var transient = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int done = 0;
        progress?.Report((0, isos.Count));
        foreach (var f in isos)
        {
            ct.ThrowIfCancellationRequested();
            var modified = f.LastWriteTimeUtc;
            if (known.TryGetValue(f.FullName, out var e) && e.SizeBytes == f.Length && e.ModifiedUtc == modified)
                result.Add(ToGame(e));
            else
                result.Add(Read(f, modified, transient));
            progress?.Report((++done, isos.Count));
        }

        Save(libraryFolder, result.Where(g => !transient.Contains(g.Path)).ToList());
        return result;
    }

    private LibraryGame Read(FileInfo f, DateTime modified, HashSet<string> transient)
    {
        var name = Path.GetFileNameWithoutExtension(f.Name);
        try
        {
            var info = _inspect(f.FullName);
            return new LibraryGame(f.FullName, name, f.Length, modified, info.Code, info.Media, null);
        }
        catch (Exception e) when (e is NotPs2GameException or PS2Kit.Core.Iso.InvalidIsoException)
        {
            return new LibraryGame(f.FullName, name, f.Length, modified, null, null, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Possibly a locked file: show the problem now but read it again next time.
            transient.Add(f.FullName);
            return new LibraryGame(f.FullName, name, f.Length, modified, null, null,
                Texts.LibraryIndex_Read);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new LibraryGame(f.FullName, name, f.Length, modified, null, null,
                Texts.LibraryIndex_Read2);
        }
    }

    private static LibraryGame ToGame(Entry e) =>
        new(e.Path, e.Name, e.SizeBytes, e.ModifiedUtc,
            GameCode.TryParse(e.Code, out var c) ? c : null, e.Media, e.Problem);

    private Dictionary<string, Entry> ReadSaved(string libraryFolder)
    {
        var map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(indexFile)) return map;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(indexFile));
            if (saved is null || saved.Version != FormatVersion || saved.Games is null ||
                !string.Equals(saved.LibraryFolder, libraryFolder, StringComparison.OrdinalIgnoreCase))
                return map;
            // An empty entry (a file edited by hand) is skipped: its game is simply read from the disk again. So is a
            // problem written in another language: only those games are read again, never the whole library.
            var sameLanguage = string.Equals(saved.Language ?? "pt", Language(), StringComparison.OrdinalIgnoreCase);
            foreach (var g in saved.Games)
                if (g is not null && !string.IsNullOrEmpty(g.Path) && (sameLanguage || g.Problem is null)) map[g.Path] = g;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            map.Clear();
        }
        return map;
    }

    /// <summary>After files were renamed, points the saved entries at the new names without reading any ISO again.</summary>
    public void MovePaths(string libraryFolder, IReadOnlyList<LibraryMove> moves)
    {
        lock (_writeLock) MovePathsLocked(libraryFolder, moves);
    }

    private void MovePathsLocked(string libraryFolder, IReadOnlyList<LibraryMove> moves)
    {
        try
        {
            if (moves.Count == 0 || !File.Exists(indexFile)) return;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(indexFile));
            if (saved is null || saved.Version != FormatVersion || saved.Games is null ||
                !string.Equals(saved.LibraryFolder, libraryFolder, StringComparison.OrdinalIgnoreCase))
                return;
            var byFrom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in moves) byFrom[m.From] = m.To;
            var games = saved.Games
                .Where(g => g is not null && !string.IsNullOrEmpty(g.Path))
                .Select(g => byFrom.TryGetValue(g.Path, out var to)
                    ? g with { Path = to, Name = Path.GetFileNameWithoutExtension(to) }
                    : g)
                .ToList();
            var tmp = indexFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(saved with { Games = games }, Options));
            File.Move(tmp, indexFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // The index is only a speed-up; the next load reads the new names from disk.
        }
    }

    private void Save(string libraryFolder, List<LibraryGame> games)
    {
        lock (_writeLock) SaveLocked(libraryFolder, games);
    }

    private void SaveLocked(string libraryFolder, List<LibraryGame> games)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(indexFile));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var data = new Saved(FormatVersion, libraryFolder,
                games.Select(g => new Entry(g.Path, g.Name, g.SizeBytes, g.ModifiedUtc, g.Code?.Value, g.Media, g.Problem)).ToList(), Language());
            var tmp = indexFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
            File.Move(tmp, indexFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The index is only a speed-up; failing to save it must not block the screen.
        }
    }
}
