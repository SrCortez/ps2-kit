using System.Text.Json;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Library;

/// <summary>The MD5 of one game of the library, as read the last time, with what the file was then.</summary>
public sealed record LibraryCopySum(string Path, long SizeBytes, DateTime ModifiedUtc, string Md5, long ImageBytes);

/// <summary>
/// One file to read: an ISO of the PS2 library, or the data track (.bin) of a PS1 disc. <see cref="Name"/> is what the report
/// shows; the size and date are those the library saw, so a changed file is read again.
/// </summary>
public sealed record CopyTarget(string Path, string Name, long SizeBytes, DateTime ModifiedUtc)
{
    /// <summary>An ISO of the library; null when the index could not read it (no sum would mean anything).</summary>
    public static CopyTarget? Of(LibraryGame g) => g.Problem is null ? new(g.Path, g.Name, g.SizeBytes, g.ModifiedUtc) : null;

    /// <summary>The ISOs of the library that can be read.</summary>
    public static IReadOnlyList<CopyTarget> Of(IEnumerable<LibraryGame> games) => games.Select(Of).OfType<CopyTarget>().ToList();

    /// <summary>
    /// The data track of each disc of a PS1 game, as the Redump list keeps it: the first file of a .cue, when that file holds
    /// only track 1. A disc in a .zip, a .vcd, a .ccd or a .cue with every track in one file cannot be compared: it is left out.
    /// </summary>
    public static IReadOnlyList<CopyTarget> DataTracks(Ps1Game game)
    {
        var result = new List<CopyTarget>();
        if (game.Problem is not null) return result;
        foreach (var disc in game.Discs)
        {
            if (DataTrack(disc) is not { } bin) continue;
            var info = new FileInfo(bin);
            var name = game.MultiDisc ? TextFormat.With(Texts.LibraryCopyCheck_Disc, game.Name, disc.Number) : game.Name;
            result.Add(new CopyTarget(info.FullName, name, info.Length, info.LastWriteTimeUtc));
        }
        return result;
    }

    private static string? DataTrack(Ps1Disc disc)
    {
        if (disc.Kind != Ps1SourceKind.Cue || CueFiles.IsCcd(disc.Path)) return null;
        try
        {
            var cue = CueFiles.Open(disc.Path);
            var first = cue.Sheet.Tracks.Where(t => t.FileIndex == 0).ToList();
            if (first.Count != 1 || !first[0].IsData || cue.Paths.Count == 0) return null;
            return File.Exists(cue.Paths[0]) ? cue.Paths[0] : null;
        }
        catch (Exception e) when (e is Ps1FormatException or IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>A game that could not be read, with the reason (the exception of the Core, already in the language of the screen).</summary>
public sealed record LibraryCopyFailure(string Name, Exception Error);

/// <summary>How a round went: the sums of all the games known now, how many were read in this round, the failures.</summary>
public sealed record LibraryCopyReport(IReadOnlyList<LibraryCopySum> Sums, int ReadNow, IReadOnlyList<LibraryCopyFailure> Failures, bool Cancelled);

/// <summary>Where a round is: the game being read (1-based), its name and how much of the whole round's bytes are read (0..1).</summary>
public sealed record LibraryCopyProgress(int Game, int Games, string Name, double Fraction);

/// <summary>
/// "Conferir as cópias do acervo": the MD5 of each ISO of the library, kept in the program's data folder (never in the
/// library) so that a game already read is not read again while its size and date stay the same. Only reads the games.
/// The comparison with the Redump list is made when the result is shown, so a newer list needs no new reading.
/// </summary>
/// <param name="file"><c>conferencia-acervo.json</c> in the program's data folder.</param>
public sealed class LibraryCopyCheck(string file, Func<IReadOnlyList<string>, IProgress<double>?, CancellationToken, Task<string>>? md5 = null)
{
    private const int FormatVersion = 1;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly Func<IReadOnlyList<string>, IProgress<double>?, CancellationToken, Task<string>> _md5 = md5 ?? GameHasher.Md5Async;
    private readonly object _lock = new();

    private sealed record Saved(int Version, List<LibraryCopySum> Games);

    /// <summary>The sums still valid for these games: same path, size and date as when read. Reads only the kept file.</summary>
    public IReadOnlyList<LibraryCopySum> Known(IEnumerable<LibraryGame> games) => Known(CopyTarget.Of(games));

    /// <summary>The sums still valid for these files: same path, size and date as when read. Reads only the kept file.</summary>
    public IReadOnlyList<LibraryCopySum> Known(IEnumerable<CopyTarget> targets)
    {
        var saved = Read();
        var result = new List<LibraryCopySum>();
        foreach (var g in targets)
            if (saved.TryGetValue(g.Path, out var s) && Matches(s, g)) result.Add(s);
        return result;
    }

    /// <summary>
    /// Reads the games whose sum is not known (or whose file changed), one by one, keeping each sum as soon as it is read, so a
    /// cancelled round goes on from where it stopped. A game that cannot be read is a failure and the round goes on.
    /// </summary>
    public Task<LibraryCopyReport> RunAsync(IReadOnlyList<LibraryGame> games, IProgress<LibraryCopyProgress>? progress, CancellationToken ct) =>
        RunAsync(CopyTarget.Of(games), progress, ct);

    /// <inheritdoc cref="RunAsync(IReadOnlyList{LibraryGame}, IProgress{LibraryCopyProgress}?, CancellationToken)"/>
    public async Task<LibraryCopyReport> RunAsync(IReadOnlyList<CopyTarget> games, IProgress<LibraryCopyProgress>? progress, CancellationToken ct)
    {
        var saved = Read();
        var known = new List<LibraryCopySum>();
        var toRead = new List<CopyTarget>();
        foreach (var g in games)
        {
            if (saved.TryGetValue(g.Path, out var s) && Matches(s, g)) known.Add(s);
            else toRead.Add(g);
        }

        long total = Math.Max(1, toRead.Sum(g => g.SizeBytes));
        long before = 0;
        int readNow = 0;
        var failures = new List<LibraryCopyFailure>();
        var cancelled = false;
        for (int i = 0; i < toRead.Count; i++)
        {
            var g = toRead[i];
            if (ct.IsCancellationRequested) { cancelled = true; break; }
            var start = before;
            progress?.Report(new LibraryCopyProgress(i + 1, toRead.Count, g.Name, (double)start / total));
            try
            {
                var info = new FileInfo(g.Path);
                if (!info.Exists) throw new FileNotFoundException(TextFormat.With(Texts.LibraryCopyCheck_Missing, g.Path), g.Path);
                var size = info.Length;
                var modified = info.LastWriteTimeUtc;
                var sum = await _md5([g.Path], new Progress<double>(f =>
                    progress?.Report(new LibraryCopyProgress(i + 1, toRead.Count, g.Name, (start + f * g.SizeBytes) / total))), ct).ConfigureAwait(false);
                info.Refresh();
                // Changed while it was read: the sum is of nothing that exists now.
                if (info.Length != size || info.LastWriteTimeUtc != modified) throw new IOException(TextFormat.With(Texts.LibraryCopyCheck_Changed, g.Name));
                var entry = new LibraryCopySum(g.Path, size, modified, sum, GameHasher.IsoLength(g.Path));
                known.Add(entry);
                Keep(entry);
                readNow++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { cancelled = true; break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or PS2Kit.Core.Zso.InvalidZsoException)
            {
                failures.Add(new LibraryCopyFailure(g.Name, e));
            }
            before += g.SizeBytes;
        }
        if (!cancelled) progress?.Report(new LibraryCopyProgress(toRead.Count, toRead.Count, "", 1.0));
        return new LibraryCopyReport(known, readNow, failures, cancelled);
    }

    private static bool Matches(LibraryCopySum s, CopyTarget g) => s.SizeBytes == g.SizeBytes && s.ModifiedUtc == g.ModifiedUtc;

    private Dictionary<string, LibraryCopySum> Read()
    {
        lock (_lock)
        {
            var result = new Dictionary<string, LibraryCopySum>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(file)) return result;
                var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(file));
                if (saved?.Version != FormatVersion || saved.Games is null) return result;
                foreach (var g in saved.Games)
                    if (g is { Path.Length: > 0, Md5.Length: 32 }) result[g.Path] = g;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // A damaged file only means reading the games again; it is replaced at the next sum.
            }
            return result;
        }
    }

    /// <summary>Adds or replaces one sum; written as a .part and then moved, so a crash never leaves half a file.</summary>
    private void Keep(LibraryCopySum entry)
    {
        lock (_lock)
        {
            var all = Read();
            all[entry.Path] = entry;
            var dir = System.IO.Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var part = file + ".part";
            File.WriteAllText(part, JsonSerializer.Serialize(new Saved(FormatVersion, all.Values.OrderBy(v => v.Path, StringComparer.OrdinalIgnoreCase).ToList()), Options));
            File.Move(part, file, overwrite: true);
        }
    }
}
