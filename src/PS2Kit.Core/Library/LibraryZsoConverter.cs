using System.Globalization;
using System.Text.Json;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Library;

/// <summary>A .zso of the library. <c>Name</c> is the file name without extension; <c>Problem</c> null = can convert.</summary>
public sealed record LibraryZso(string ZsoPath, string Name, long ZsoBytes, long IsoBytes, string? Problem);

/// <summary>An ISO created (and checked) from a .zso.</summary>
public sealed record ZsoConversion(string ZsoPath, string IsoPath);

/// <summary>
/// <c>Index</c> starts at 1. <c>Copy</c> is the current stage of the current game (it restarts at each stage);
/// <c>RoundDone</c> of <c>RoundTotal</c> is the whole round (each game counts its ISO twice: written and checked), so it never goes back.
/// </summary>
public sealed record ZsoConvertProgress(int Index, int Total, string Name, CopyProgress Copy, long RoundDone = 0, long RoundTotal = 0);

/// <summary>What a conversion round did. <c>Failures</c> are lines in Portuguese for the user.</summary>
public sealed record ZsoConvertReport(IReadOnlyList<ZsoConversion> Converted, IReadOnlyList<string> Failures, bool Cancelled);

/// <summary>How many created ISOs went to the Recycle Bin, and what was kept.</summary>
public sealed record ZsoUndoReport(int Removed, IReadOnlyList<string> Failures);

/// <summary>
/// Creates <c>.iso</c> files from the <c>.zso</c> files of the library, in the same folder and with the same name.
/// Each ISO is written as <c>.iso.part</c>, read back and compared by MD5 with the bytes that came out of the ZSO, and only
/// then renamed, never over an existing file. The .zso is never deleted: it can only go to the Recycle Bin when asked.
/// A record of the last round allows undoing it (the created ISOs go to the Recycle Bin) and finding leftovers.
/// </summary>
public sealed class LibraryZsoConverter(string recordFile, Func<string, long> freeBytes, IRecycleBin recycle)
{
    private const int FormatVersion = 1;
    private const string Writing = "gravando";
    private const string Ready = "pronta";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string MismatchMessage =
        "A conversão deste jogo não saiu igual ao original. O .zso continua intacto. Tente de novo; se repetir, o disco do acervo pode estar com problema.";

    /// <summary>Test seam: receives the MD5 read back from the new ISO and may change it.</summary>
    internal Func<string, string>? AlterReadBackMd5 { get; init; }

    /// <summary>Test seam: called with the .iso path just before the checked .part is renamed to it.</summary>
    internal Action<string>? BeforeRename { get; init; }

    /// <summary>Test seam: called with the .iso path right after the checked .part was renamed to it.</summary>
    internal Action<string>? AfterRename { get; init; }

    private sealed record Item(string ZsoPath, string IsoPath, string State, long IsoBytes, DateTime IsoWrittenUtc, bool ZsoRecycled);
    private sealed record Saved(int Version, string LibraryFolder, DateTime CreatedUtc, List<Item> Items);

    private static readonly EnumerationOptions Enumeration = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive,
    };

    /// <summary>How many .zso can be converted now: the ones with an .iso or a leftover .iso.part of the same name beside are not counted.</summary>
    public int Count(string libraryFolder)
    {
        if (!Directory.Exists(libraryFolder)) return 0;
        try
        {
            return ZsoFiles(libraryFolder).Count(f =>
            {
                var iso = IsoPathOf(f.FullName);
                return !File.Exists(iso) && !File.Exists(PartOf(iso));
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    public IReadOnlyList<LibraryZso> Plan(string libraryFolder)
    {
        if (!Directory.Exists(libraryFolder))
            throw new DirectoryNotFoundException(LibraryIndex.MissingFolderMessage(libraryFolder));

        var result = new List<LibraryZso>();
        foreach (var f in ZsoFiles(libraryFolder).OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(f.Name);
            string? problem = null;
            long isoBytes = 0;
            // Opening checks the header against the file (cheap: the header and two index entries), so a .zso whose
            // header lies about the size shows up here as damaged instead of as a game of millions of GB.
            try
            {
                using var iso = GameSource.OpenIso(f.FullName);
                isoBytes = iso.Length;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problem = "Não consegui abrir este .zso. Feche outros programas que possam estar usando o arquivo e tente de novo.";
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                problem = "Este .zso está danificado ou não é um ZSO; não dá para converter. Use a ISO original do jogo.";
            }
            var isoPath = IsoPathOf(f.FullName);
            if (File.Exists(isoPath)) problem = $"Já existe {name}.iso nesta pasta.";
            else if (File.Exists(PartOf(isoPath)))
                problem = $"Ficou {Path.GetFileName(PartOf(isoPath))} nesta pasta, sobra de uma conversão interrompida. " +
                          "Use \"Apagar sobras\" ou apague esse arquivo e tente de novo.";
            result.Add(new LibraryZso(f.FullName, name, f.Length, isoBytes, problem));
        }
        return result;
    }

    /// <summary>Never throws <see cref="OperationCanceledException"/>: a cancelled round comes back with <c>Cancelled</c>.</summary>
    public Task<ZsoConvertReport> ConvertAsync(string libraryFolder, IReadOnlyList<LibraryZso> chosen,
        IProgress<ZsoConvertProgress>? progress, CancellationToken ct) =>
        Task.Run(() => ConvertCoreAsync(libraryFolder, chosen, progress, ct), CancellationToken.None);

    private async Task<ZsoConvertReport> ConvertCoreAsync(string libraryFolder, IReadOnlyList<LibraryZso> chosen,
        IProgress<ZsoConvertProgress>? progress, CancellationToken ct)
    {
        var converted = new List<ZsoConversion>();
        var failures = new List<string>();
        bool cancelled = false;

        var previous = Read(libraryFolder);
        // Leftovers of an interrupted round stay recorded, so they can still be found and deleted. The ISOs of the previous
        // round stay too until the first game of this one is done: if the program dies before, the earlier "Desfazer" still works.
        var previousReady = previous?.Items.Where(i => i.State == Ready).ToList() ?? [];
        var saved = new Saved(FormatVersion, libraryFolder, DateTime.UtcNow,
            [.. previous?.Items.Where(i => i.State == Writing && File.Exists(PartOf(i.IsoPath))) ?? [], .. previousReady]);
        var isoSizes = chosen.Select(z => z.IsoBytes).ToList();
        if (!Write(saved))
        {
            failures.Add("Não consegui gravar o registro que permite desfazer, na pasta de dados do programa. " +
                         "Confira se o disco do programa tem espaço livre e tente de novo.");
            return new ZsoConvertReport(converted, failures, false);
        }

        for (int index = 0; index < chosen.Count; index++)
        {
            if (ct.IsCancellationRequested) { cancelled = true; break; }
            var zso = chosen[index];
            var name = zso.Name;

            var why = WhyNot(libraryFolder, zso);
            if (why is not null) { failures.Add($"{name}: {why}"); continue; }

            var isoPath = IsoPathOf(zso.ZsoPath);
            var part = PartOf(isoPath);
            var item = new Item(zso.ZsoPath, isoPath, Writing, 0, default, false);
            saved.Items.Add(item);
            if (!Write(saved))
            {
                saved.Items.Remove(item);
                failures.Add($"{name}: não consegui anotar a conversão no registro do programa, então não converti. " +
                             "Os jogos seguintes também não foram convertidos. Confira se o disco do programa tem espaço livre.");
                break;
            }

            var copy = new CopyProgressAdapter(progress, index + 1, chosen.Count, name, isoSizes, checking: false);
            var check = new CopyProgressAdapter(progress, index + 1, chosen.Count, name, isoSizes, checking: true);
            copy.Report(new CopyProgress(0, zso.IsoBytes, 0, "Descomprimindo o jogo"));
            string? failure = null;
            bool foreignPart = false;
            bool partCreated = false;   // true only after this round opened the .part itself: only then it is ours to delete
            FileInfo? info = null;
            try
            {
                string expected;
                await using (var iso = GameSource.OpenIso(zso.ZsoPath))
                    expected = await StickConverter.WriteIsoAsync(iso, part, copy, ct, createNew: true, created: () => partCreated = true);
                ct.ThrowIfCancellationRequested();

                var actual = await StickConverter.Md5OfIsoAsync(part, asZso: false, check, ct);
                if (AlterReadBackMd5 is not null) actual = AlterReadBackMd5(actual);
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(MismatchMessage);

                ct.ThrowIfCancellationRequested();
                BeforeRename?.Invoke(isoPath);
                File.Move(part, isoPath, overwrite: false);
                AfterRename?.Invoke(isoPath);
                info = ReadyIso(isoPath);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (IOException e) when (!partCreated && StickConverter.IsAlreadyExists(e))
            {
                // Someone else put a .part there after the check: it is not ours, so it is neither truncated nor deleted.
                foreignPart = true;
                failure = $"{name}: apareceu um arquivo {Path.GetFileName(part)} na pasta durante a conversão; não mexi nele. " +
                          "Confira esse arquivo, apague-o se não for de nenhum programa aberto e tente de novo.";
            }
            catch (Exception e)
            {
                failure = FailureLine(name, isoPath, e);
            }

            if (foreignPart)
            {
                saved.Items.Remove(item);   // not recorded as a leftover: "Apagar sobras" must never delete it
                Write(saved);
                failures.Add(failure!);
                continue;
            }

            if (!cancelled && failure is null && info is null)
            {
                // The ISO was written, checked and renamed, and is no longer there (an antivirus quarantine, for example).
                // There is neither an ISO nor a .part of this game: nothing to record, and the round goes on.
                saved.Items.Remove(item);
                Write(saved);
                failures.Add($"{name}: a ISO foi criada e conferida, mas sumiu da pasta logo em seguida. O .zso continua intacto. " +
                             "Confira se o antivírus não tirou o arquivo da pasta e tente de novo.");
                continue;
            }

            if (cancelled || failure is not null)
            {
                // Only a .part this round created is deleted; one that cannot be deleted stays recorded as "gravando",
                // so it shows up as a leftover. A .part that was never ours is not touched and not recorded.
                if (!partCreated || (TryDelete(part) && !File.Exists(part))) saved.Items.Remove(item);
                Write(saved);
                if (cancelled) break;
                failures.Add(failure!);
                continue;
            }

            saved.Items[saved.Items.IndexOf(item)] = item with { State = Ready, IsoBytes = info!.Length, IsoWrittenUtc = info.LastWriteTimeUtc };
            if (converted.Count == 0)
            {
                // The first game of this round is done: from now on "Desfazer" is about this round only.
                var old = previousReady.ToHashSet(ReferenceEqualityComparer.Instance);
                saved.Items.RemoveAll(old.Contains);
            }
            converted.Add(new ZsoConversion(zso.ZsoPath, isoPath));
            if (!Write(saved))
            {
                failures.Add($"{name}: a ISO foi criada e conferida, mas não consegui anotar para desfazer. " +
                             "Os jogos seguintes não foram convertidos. Confira se o disco do programa tem espaço livre.");
                break;
            }
        }

        if (converted.Count == 0)
        {
            // Nothing was converted, so the earlier "Desfazer" must stay valid; leftovers stay recorded.
            var leftovers = saved.Items.Where(i => i.State == Writing).ToList();
            if (previous is not null)
                Write(previous with { Items = [.. previous.Items.Where(i => i.State == Ready), .. leftovers] });
            else if (leftovers.Count > 0) Write(saved);
            else Delete();
        }
        return new ZsoConvertReport(converted, failures, cancelled);
    }

    /// <summary>Null when the chosen .zso can be converted now; otherwise the reason (without the name).</summary>
    private string? WhyNot(string libraryFolder, LibraryZso zso)
    {
        if (zso.Problem is not null) return zso.Problem;
        if (!zso.ZsoPath.EndsWith(".zso", StringComparison.OrdinalIgnoreCase) || !IsInside(libraryFolder, zso.ZsoPath))
            return "este arquivo não está na pasta do acervo. Atualize a lista e tente de novo.";
        if (!File.Exists(zso.ZsoPath)) return "o .zso sumiu da pasta. Atualize a lista e tente de novo.";
        var isoPath = IsoPathOf(zso.ZsoPath);
        if (File.Exists(isoPath))
            return $"já existe {Path.GetFileName(isoPath)} nesta pasta; não gravo por cima. Apague ou renomeie esse arquivo e tente de novo.";
        if (File.Exists(PartOf(isoPath)))
            return $"já existe {Path.GetFileName(PartOf(isoPath))} nesta pasta, sobra de outra conversão. Apague esse arquivo e tente de novo.";

        long free;
        try { free = freeBytes(Path.GetDirectoryName(zso.ZsoPath)!); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "não consegui ver o espaço livre do disco do acervo. Confira se a unidade está conectada e tente de novo.";
        }
        long needed = zso.IsoBytes + CopyPlanner.SpareBytes;
        if (free < needed)
            return $"Falta espaço: a conversão precisa de {Gb(needed)} GB livres e o disco do acervo tem {Gb(free)} GB. " +
                   "Libere espaço no disco do acervo e tente de novo.";
        return null;
    }

    private static string FailureLine(string name, string isoPath, Exception e) => e switch
    {
        InvalidDataException when e.Message == MismatchMessage => $"{name}: {MismatchMessage}",
        InvalidZsoException => $"{name}: este .zso está danificado ou não é um ZSO; não dá para converter. Use a ISO original do jogo.",
        UnauthorizedAccessException =>
            $"{name}: o Windows não deixou gravar na pasta do acervo. Confira se a pasta não é só de leitura e tente de novo.",
        IOException when File.Exists(isoPath) =>
            $"{name}: apareceu um arquivo {Path.GetFileName(isoPath)} na pasta durante a conversão; não gravei por cima. Confira esse arquivo e tente de novo.",
        EndOfStreamException =>
            $"{name}: o .zso terminou antes do esperado; ele pode estar incompleto. Copie o .zso de novo e tente outra vez.",
        IOException =>
            $"{name}: não consegui gravar a ISO. Confira se o disco do acervo tem espaço e se nenhum programa está usando o arquivo, e tente de novo.",
        _ => $"{name}: não consegui ler este .zso. Confira se o arquivo está inteiro e tente de novo.",
    };

    /// <summary>Sends to the Recycle Bin the .zso of games converted in the last round. Returns failure lines.</summary>
    public IReadOnlyList<string> Recycle(string libraryFolder, IReadOnlyList<ZsoConversion> done)
    {
        var failures = new List<string>();
        var saved = Read(libraryFolder);
        bool changed = false;
        foreach (var d in done)
        {
            var name = Path.GetFileNameWithoutExtension(d.ZsoPath);
            int i = saved?.Items.FindIndex(it => it.State == Ready &&
                string.Equals(it.ZsoPath, d.ZsoPath, StringComparison.OrdinalIgnoreCase)) ?? -1;
            if (i < 0)
            {
                failures.Add($"{name}: este .zso não está na última conversão, então não mandei para a Lixeira.");
                continue;
            }
            var item = saved!.Items[i];
            if (!File.Exists(item.IsoPath))
            {
                failures.Add($"{name}: a ISO criada não está mais na pasta, então deixei o .zso onde está.");
                continue;
            }
            if (!File.Exists(item.ZsoPath))
            {
                failures.Add($"{name}: o .zso não está mais na pasta.");
                continue;
            }
            try
            {
                recycle.Send(item.ZsoPath);
            }
            catch (IOException e)
            {
                failures.Add($"{name}: {e.Message}");   // the Recycle Bin already says why and what to do, in Portuguese
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                failures.Add($"{name}: não consegui mandar o .zso para a Lixeira. Feche os programas que estejam usando o arquivo e tente de novo.");
                continue;
            }
            saved.Items[i] = item with { ZsoRecycled = true };
            changed = true;
        }
        if (changed && !Write(saved!))
            failures.Add("Não consegui atualizar o registro de desfazer. Confira se o disco do programa tem espaço livre.");
        return failures;
    }

    /// <summary>How many ISOs of the last round are still in the folder (only those can go to the Recycle Bin).</summary>
    public int UndoCount(string libraryFolder) =>
        Read(libraryFolder)?.Items.Count(i => i.State == Ready && File.Exists(i.IsoPath)) ?? 0;

    /// <summary>
    /// True when there is a record that <see cref="UndoCount"/> does not count for this folder (it is of another folder, or
    /// it cannot be read) and that converting here would replace.
    /// </summary>
    public bool HasOtherRecord(string libraryFolder) => File.Exists(recordFile) && Read(libraryFolder) is null;

    /// <summary>Sends to the Recycle Bin the ISOs created in the last round that are still as they were written.</summary>
    public ZsoUndoReport Undo(string libraryFolder)
    {
        var failures = new List<string>();
        int removed = 0;
        var saved = Read(libraryFolder);
        if (saved is null) return new ZsoUndoReport(0, failures);

        var kept = new List<Item>();
        foreach (var item in saved.Items)
        {
            if (item.State != Ready) { kept.Add(item); continue; }
            var name = Path.GetFileNameWithoutExtension(item.IsoPath);
            if (!File.Exists(item.IsoPath))
            {
                // Already gone (renamed by "Organizar nomes", moved or deleted): nothing left to undo, but say so.
                failures.Add($"{Path.GetFileName(item.IsoPath)} não está mais na pasta (talvez renomeada); nada a desfazer para este jogo.");
                continue;
            }
            if (!File.Exists(item.ZsoPath))
            {
                failures.Add($"{name}: a ISO ficou porque o .zso não está mais na pasta; restaure o .zso da Lixeira antes de desfazer.");
                kept.Add(item);
                continue;
            }
            var info = new FileInfo(item.IsoPath);
            if (info.Length != item.IsoBytes || info.LastWriteTimeUtc != item.IsoWrittenUtc)
            {
                failures.Add($"{name}: a ISO ficou porque mudou depois da conversão.");
                kept.Add(item);
                continue;
            }
            try
            {
                recycle.Send(item.IsoPath);
                removed++;
            }
            catch (IOException e)
            {
                failures.Add($"{name}: {e.Message}");   // the Recycle Bin already says why and what to do, in Portuguese
                kept.Add(item);
            }
            catch (UnauthorizedAccessException)
            {
                failures.Add($"{name}: não consegui mandar a ISO para a Lixeira. Feche os programas que estejam usando o arquivo e tente de novo.");
                kept.Add(item);
            }
        }

        if (!(kept.Count == 0 ? Delete() : Write(saved with { Items = kept })))
            failures.Add("Não consegui atualizar o registro de desfazer. Confira se o disco do programa tem espaço livre.");
        return new ZsoUndoReport(removed, failures);
    }

    /// <summary>The <c>.iso.part</c> files of an interrupted conversion that this program recorded.</summary>
    public IReadOnlyList<string> Leftovers(string libraryFolder) =>
        Read(libraryFolder)?.Items.Where(i => i.State == Writing).Select(i => PartOf(i.IsoPath))
            .Where(File.Exists).ToList() ?? [];

    /// <summary>Deletes the recorded leftovers; returns how many were deleted.</summary>
    public int DeleteLeftovers(string libraryFolder)
    {
        var saved = Read(libraryFolder);
        if (saved is null) return 0;
        int deleted = 0;
        var kept = new List<Item>();
        foreach (var item in saved.Items)
        {
            if (item.State != Writing) { kept.Add(item); continue; }
            var part = PartOf(item.IsoPath);
            if (!File.Exists(part)) continue;
            if (TryDelete(part)) deleted++; else kept.Add(item);
        }
        if (kept.Count == 0) Delete(); else Write(saved with { Items = kept });
        return deleted;
    }

    private static IEnumerable<FileInfo> ZsoFiles(string libraryFolder) =>
        new DirectoryInfo(libraryFolder).EnumerateFiles("*.zso", Enumeration)
            .Where(f => f.Extension.Equals(".zso", StringComparison.OrdinalIgnoreCase));

    private static string IsoPathOf(string zsoPath) => Path.ChangeExtension(zsoPath, ".iso");
    private static string PartOf(string isoPath) => isoPath + ".part";

    /// <summary>The size and date of the ISO just created; null when it is no longer in the folder (or cannot be seen).</summary>
    private static FileInfo? ReadyIso(string isoPath)
    {
        try
        {
            var info = new FileInfo(isoPath);
            if (!info.Exists) return null;
            _ = info.Length;   // read now, while it is known to be there
            return info;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool IsInside(string libraryFolder, string path) => LibraryPaths.IsInside(libraryFolder, path);

    private static string Gb(long bytes) => (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", PtBr);

    private Saved? Read(string libraryFolder)
    {
        try
        {
            if (!File.Exists(recordFile)) return null;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(recordFile));
            if (saved is null || saved.Version != FormatVersion || saved.Items is null ||
                string.IsNullOrEmpty(saved.LibraryFolder) ||
                !LibraryPaths.SameFolder(saved.LibraryFolder, libraryFolder) ||
                saved.Items.Any(i => !IsValidItem(i, libraryFolder)))
                return null;
            return saved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException
                                      or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>An item is only trusted when it is a .zso and its .iso of the same name, inside the library.</summary>
    private static bool IsValidItem(Item? i, string libraryFolder)
    {
        if (i is null || string.IsNullOrEmpty(i.ZsoPath) || string.IsNullOrEmpty(i.IsoPath) ||
            i.State is not (Writing or Ready)) return false;
        try
        {
            return i.ZsoPath.EndsWith(".zso", StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(Path.GetFullPath(IsoPathOf(i.ZsoPath)), Path.GetFullPath(i.IsoPath), StringComparison.OrdinalIgnoreCase) &&
                   IsInside(libraryFolder, i.ZsoPath);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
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

    /// <summary>
    /// Where the whole round is: each game counts its ISO twice (written, then read back to check). The games before
    /// <paramref name="index"/> (1-based) count as done, converted or not; a stage never counts past its game.
    /// </summary>
    internal static (long Done, long Total) RoundBytes(IReadOnlyList<long> isoBytes, int index, bool checking, long stageDone)
    {
        long total = 0, before = 0;
        for (int i = 0; i < isoBytes.Count; i++)
        {
            long size = Math.Max(0, isoBytes[i]);
            total += 2 * size;
            if (i < index - 1) before += 2 * size;
        }
        long current = index >= 1 && index <= isoBytes.Count ? Math.Max(0, isoBytes[index - 1]) : 0;
        long done = before + (checking ? current : 0) + Math.Clamp(stageDone, 0, current);
        return (Math.Min(done, total), total);
    }

    /// <summary>Turns the byte progress of one stage of one game into the progress of the whole round.</summary>
    private sealed class CopyProgressAdapter(IProgress<ZsoConvertProgress>? target, int index, int total, string name,
        IReadOnlyList<long> isoSizes, bool checking) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value)
        {
            if (target is null) return;
            var (done, all) = RoundBytes(isoSizes, index, checking, value.BytesDone);
            target.Report(new ZsoConvertProgress(index, total, name, value, done, all));
        }
    }
}
