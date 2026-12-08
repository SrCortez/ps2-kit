using System.Text.Json;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Library;

/// <summary>Lists the ISOs of the library folder, remembering what it already read so a second pass is quick.</summary>
public sealed class LibraryIndex(string indexFile, Func<string, DiscInfo>? inspect = null)
{
    private const int FormatVersion = 1;
    private readonly Func<string, DiscInfo> _inspect = inspect ?? DiscInspector.Inspect;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _writeLock = new();

    /// <summary>What to tell the user when the library folder is not there.</summary>
    internal static string MissingFolderMessage(string libraryFolder) =>
        $"Não achei a pasta do acervo ({libraryFolder}). Conecte a unidade do acervo ou escolha a pasta de novo em Configurações.";

    private sealed record Entry(string Path, string Name, long SizeBytes, DateTime ModifiedUtc,
        string? Code, DiscMedia? Media, string? Problem);
    private sealed record Saved(int Version, string LibraryFolder, List<Entry> Games);

    public Task<IReadOnlyList<LibraryGame>> LoadAsync(string libraryFolder, IProgress<(int Done, int Total)>? progress,
        CancellationToken ct) => Task.Run(() => Load(libraryFolder, progress, ct), ct);

    private IReadOnlyList<LibraryGame> Load(string libraryFolder, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (!Directory.Exists(libraryFolder))
            throw new DirectoryNotFoundException(MissingFolderMessage(libraryFolder));

        var known = ReadSaved(libraryFolder);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive,
        };
        var isos = new DirectoryInfo(libraryFolder).EnumerateFiles("*.iso", options).ToList();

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
                "Não consegui abrir esta ISO. Feche outros programas que possam estar usando o arquivo e atualize a lista.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new LibraryGame(f.FullName, name, f.Length, modified, null, null,
                "Não consegui ler esta ISO. Confira se o arquivo está inteiro ou copie de novo.");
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
            // An empty entry (a file edited by hand) is skipped: its game is simply read from the disk again.
            foreach (var g in saved.Games)
                if (g is not null && !string.IsNullOrEmpty(g.Path)) map[g.Path] = g;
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
                games.Select(g => new Entry(g.Path, g.Name, g.SizeBytes, g.ModifiedUtc, g.Code?.Value, g.Media, g.Problem)).ToList());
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
