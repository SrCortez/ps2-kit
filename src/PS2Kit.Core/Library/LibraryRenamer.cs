using System.Text.Json;

namespace PS2Kit.Core.Library;

/// <summary>One file that changed name: the full path before and after.</summary>
public sealed record LibraryMove(string From, string To);

/// <summary>What a rename or undo did. <c>Failures</c> are lines in Portuguese for the user.</summary>
public sealed record LibraryRenameReport(IReadOnlyList<LibraryMove> Moved, IReadOnlyList<string> Failures);

/// <summary>
/// Renames library files and keeps a record of each swap so the whole organization can be undone.
/// Never overwrites a file: a name that is already taken is reported, not replaced.
/// </summary>
public sealed class LibraryRenamer(string recordFile)
{
    private const int FormatVersion = 1;
    private const string TempSuffix = ".ps2kit-tmp.iso";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Test seam: called with each move after it was noted as pending and just before the file is renamed.</summary>
    internal Action<LibraryMove>? BeforeMove { get; init; }

    /// <summary>
    /// <c>Moves</c> are the renames done and confirmed. <c>Pending</c> is the one rename that was about to be made when the
    /// record was last written: it may or may not have happened, so whoever reads it looks at the folder to find out.
    /// (Records written before <c>Pending</c> existed read as "no pending".)
    /// </summary>
    private sealed record Saved(int Version, string LibraryFolder, DateTime CreatedUtc, List<LibraryMove> Moves, LibraryMove? Pending = null);

    public LibraryRenameReport Apply(string libraryFolder, IReadOnlyList<LibraryRename> chosen)
    {
        var moved = new List<LibraryMove>();
        var failures = new List<string>();
        var original = ReadRaw();
        var previous = Read(libraryFolder);
        var saved = new Saved(FormatVersion, libraryFolder, DateTime.UtcNow, []);
        var wrote = false;

        foreach (var rename in chosen)
        {
            var move = new LibraryMove(rename.FromPath, rename.ToPath);
            if (!IsValidMove(move, libraryFolder))
            {
                failures.Add(IsPath(move.From) && IsPath(move.To)
                    ? $"{rename.FromName}: não troquei o nome porque a troca sairia da pasta do acervo ou não é de um arquivo .iso. " +
                      "Atualize a lista e tente de novo."
                    : FailureLine(rename.FromName, new ArgumentException()));
                continue;
            }

            // The rename is noted as pending before it is made, so a rename is never left out of the record. Until the
            // first rename of this round is done the earlier record stays (with this one as pending): if the program dies
            // before, the earlier "Desfazer" still works. A rename that cannot even start is not noted.
            if (CanStart(move))
            {
                var before = moved.Count == 0 && previous is not null ? previous with { Pending = move } : saved with { Pending = move };
                if (!Write(before))
                {
                    failures.Add(moved.Count == 0
                        ? "Não consegui gravar o registro que permite desfazer, na pasta de dados do programa. " +
                          "Confira se o disco do programa tem espaço livre e tente de novo."
                        : $"{rename.FromName}: não troquei o nome porque não consegui anotar para desfazer. " +
                          "Os jogos seguintes também não foram renomeados. Confira se o disco do programa tem espaço livre.");
                    break;
                }
                wrote = true;
            }

            try
            {
                BeforeMove?.Invoke(move);
                MoveFile(move.From, move.To);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                failures.Add(FailureLine(rename.FromName, e));
                continue;
            }
            moved.Add(move);
            saved.Moves.Add(move);
        }

        if (moved.Count == 0)
        {
            // Nothing changed, so the record goes back to exactly what it was: the earlier "Desfazer" must stay valid.
            if (wrote) Restore(original);
        }
        else if (!Write(saved))
        {
            failures.Add("Não consegui atualizar o registro de desfazer. Confira se o disco do programa tem espaço livre.");
        }
        return new LibraryRenameReport(moved, failures);
    }

    public int UndoCount(string libraryFolder) =>
        Read(libraryFolder) is { } saved ? saved.Moves.Count + (ResolvePending(saved.Pending) is null ? 0 : 1) : 0;

    /// <summary>
    /// True when there is a record that <see cref="UndoCount"/> does not count for this folder (it is of another folder, or
    /// it cannot be read) and that organizing here would replace.
    /// </summary>
    public bool HasOtherRecord(string libraryFolder) => File.Exists(recordFile) && Read(libraryFolder) is null;

    public LibraryRenameReport Undo(string libraryFolder)
    {
        var moved = new List<LibraryMove>();
        var failures = new List<string>();
        var saved = Read(libraryFolder);
        if (saved is null) return new LibraryRenameReport(moved, failures);

        // The pending rename is the newest one, so it goes back first.
        LibraryMove? keptPending = null;
        if (ResolvePending(saved.Pending) is { } pending)
        {
            try
            {
                MoveFile(pending.To, pending.From);
                moved.Add(new LibraryMove(pending.To, pending.From));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                failures.Add(FailureLine(Path.GetFileName(pending.To), e));
                keptPending = saved.Pending;
            }
        }

        var kept = new List<LibraryMove>();
        for (var i = saved.Moves.Count - 1; i >= 0; i--)
        {
            var move = saved.Moves[i];
            var name = Path.GetFileName(move.To);
            var sameFile = string.Equals(move.From, move.To, StringComparison.OrdinalIgnoreCase);
            if (!File.Exists(move.To) || (!sameFile && File.Exists(move.From)))
            {
                failures.Add($"{name}: não voltei o nome porque o arquivo mudou depois da organização.");
                kept.Add(move);
                continue;
            }
            try
            {
                MoveFile(move.To, move.From);
                moved.Add(new LibraryMove(move.To, move.From));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                failures.Add(FailureLine(name, e));
                kept.Add(move);
            }
        }

        kept.Reverse();
        if (!(kept.Count == 0 && keptPending is null ? Delete() : Write(saved with { Moves = kept, Pending = keptPending })))
            failures.Add("Não consegui atualizar o registro de desfazer. Confira se o disco do programa tem espaço livre.");
        return new LibraryRenameReport(moved, failures);
    }

    private static bool CaseOnly(string from, string to) =>
        string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && !string.Equals(from, to, StringComparison.Ordinal);

    /// <summary>The name a file has for an instant while only its letter case changes.</summary>
    private static string TempOf(string from) =>
        Path.Combine(Path.GetDirectoryName(from) ?? "", Path.GetFileNameWithoutExtension(from) + TempSuffix);

    /// <summary>True when the file is there and its new name is free: only then the rename is worth noting as pending.</summary>
    private static bool CanStart(LibraryMove move) =>
        File.Exists(move.From) && (CaseOnly(move.From, move.To) || !File.Exists(move.To));

    /// <summary>
    /// Looks at the folder to see what became of the pending rename. Null when it did not happen (nothing to undo);
    /// otherwise <c>From</c> is the name to give back and <c>To</c> the name the file has now, which is the temporary
    /// name when a change of letter case stopped halfway.
    /// </summary>
    private static LibraryMove? ResolvePending(LibraryMove? pending)
    {
        if (pending is null) return null;
        if (!CaseOnly(pending.From, pending.To))
            return File.Exists(pending.To) && !File.Exists(pending.From) ? pending : null;

        var actual = ActualName(pending.From);
        if (actual is null)
        {
            var tmp = TempOf(pending.From);
            return File.Exists(tmp) ? new LibraryMove(pending.From, tmp) : null;
        }
        return string.Equals(actual, Path.GetFileName(pending.To), StringComparison.Ordinal) ? pending : null;
    }

    /// <summary>The file name as the folder spells it (Windows finds a file whatever the letter case asked for); null when it is not there.</summary>
    private static string? ActualName(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            var name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            return Directory.EnumerateFiles(dir, name).Select(Path.GetFileName)
                .FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static void MoveFile(string from, string to)
    {
        if (CaseOnly(from, to))
        {
            // Only the letter case changes: Windows sees the same name, so go through a temporary one.
            // The temporary name keeps ".iso" so the library still lists the game if the program dies here
            // (the pending note in the record lets "Desfazer" give the original name back).
            var tmp = TempOf(from);
            File.Move(from, tmp, overwrite: false);
            try { File.Move(tmp, to, overwrite: false); }
            catch
            {
                try { File.Move(tmp, from, overwrite: false); }
                catch { throw new StrandedException(Path.GetFileName(tmp)); }
                throw;
            }
            return;
        }
        File.Move(from, to, overwrite: false);
    }

    private sealed class StrandedException(string tempName) : IOException
    {
        public string TempName { get; } = tempName;
    }

    private static string FailureLine(string name, Exception e) => e switch
    {
        FileNotFoundException or DirectoryNotFoundException =>
            $"{name}: o arquivo sumiu da pasta. Atualize a lista e tente de novo.",
        UnauthorizedAccessException =>
            $"{name}: o Windows não deixou trocar o nome. Confira se o arquivo não é só de leitura.",
        StrandedException s => $"{name}: ficou com o nome {s.TempName}. Troque o nome de volta no Explorer.",
        NotSupportedException or ArgumentException =>
            $"{name}: o Windows não aceitou este nome. Troque o nome à mão no Explorer.",
        _ => $"{name}: o arquivo está aberto em outro programa ou o nome novo já existe. Feche o programa e tente de novo.",
    };

    private Saved? Read(string libraryFolder)
    {
        try
        {
            if (!File.Exists(recordFile)) return null;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(recordFile));
            if (saved is null || saved.Version != FormatVersion || saved.Moves is null ||
                string.IsNullOrEmpty(saved.LibraryFolder) || !LibraryPaths.SameFolder(saved.LibraryFolder, libraryFolder))
                return null;
            // A move that cannot be trusted is left out; the good ones can still be undone.
            return saved with
            {
                Moves = saved.Moves.Where(m => IsValidMove(m, libraryFolder)).ToList(),
                Pending = IsValidMove(saved.Pending, libraryFolder) ? saved.Pending : null,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>A move is only trusted when both ends are ISOs in one folder inside the library.</summary>
    private static bool IsValidMove(LibraryMove? m, string libraryFolder)
    {
        if (m is null || string.IsNullOrEmpty(m.From) || string.IsNullOrEmpty(m.To)) return false;
        try
        {
            if (!m.From.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ||
                !m.To.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return false;
            var from = Path.GetFullPath(m.From);
            var to = Path.GetFullPath(m.To);
            var dir = Path.GetDirectoryName(from);
            if (dir is null || !string.Equals(dir, Path.GetDirectoryName(to), StringComparison.OrdinalIgnoreCase)) return false;
            return LibraryPaths.IsInside(libraryFolder, dir);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>False when Windows does not even take the text as a path (a forbidden character, too long).</summary>
    private static bool IsPath(string path)
    {
        try { return !string.IsNullOrEmpty(path) && Path.GetFullPath(path).Length > 0; }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>The record file exactly as it is now; null when there is none (or it cannot be read).</summary>
    private string? ReadRaw()
    {
        try { return File.Exists(recordFile) ? File.ReadAllText(recordFile) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private void Restore(string? original)
    {
        if (original is null) { Delete(); return; }
        try
        {
            var tmp = recordFile + ".tmp";
            File.WriteAllText(tmp, original);
            File.Move(tmp, recordFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The record written by this round stays; it holds no finished rename of this round.
        }
    }

    private bool Write(Saved saved)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(recordFile));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = recordFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(saved, Options));
            File.Move(tmp, recordFile, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool Delete()
    {
        try { File.Delete(recordFile); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
