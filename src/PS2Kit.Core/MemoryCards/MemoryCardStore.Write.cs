using PS2Kit.Core.Capacity;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;

namespace PS2Kit.Core.MemoryCards;

/// <summary>A save file on the computer, as the import question shows it.</summary>
public sealed record McIncoming(string Folder, string? Title, DateTimeOffset? Modified);

/// <summary>How a card was left by a write or a swap that stopped half way (<see cref="MemoryCardStore.CardsToRecover"/>).</summary>
public enum McStuckKind
{
    /// <summary>No <c>.bin</c>: the card is only in <c>.bin.anterior</c> and/or <c>.bin.troca</c>.</summary>
    Missing,

    /// <summary><c>.bin</c> and <c>.bin.troca</c>, no <c>.bin.anterior</c>: one rename is missing.</summary>
    SwapUnfinished,

    /// <summary><c>.bin</c>, <c>.bin.anterior</c> and <c>.bin.troca</c>: the <c>.troca</c> becomes a card of its own (<see cref="McStuck.ExtraName"/>).</summary>
    ExtraCopy,
}

/// <summary>A card to put right. <see cref="ExtraName"/>: the name the extra copy gets (<see cref="McStuckKind.ExtraCopy"/> only).</summary>
public sealed record McStuck(string Name, McStuckKind Kind, string? ExtraName);

/// <summary>Points of a write where the tests force a failure (<see cref="MemoryCardStore.OnStep"/>).</summary>
internal enum StoreStep
{
    Written, ReadBack, BeforeSwap, PreviousAside, OldMoved, NewMoved, NewChecked,
    RestoreCurrentAside, RestorePreviousBack,
}

public sealed partial class MemoryCardStore
{
    /// <summary>Called after each step of a write; only the tests set it, to force a failure there.</summary>
    internal Action<StoreStep>? OnStep { get; set; }

    /// <summary>False only in tests: a failure then leaves the files as a power cut would.</summary>
    internal bool UndoOnFailure { get; set; } = true;

    /// <summary>Reads a save file without writing anything. Throws <see cref="MemoryCardException"/> (<c>SaveFile*</c>).</summary>
    public McIncoming Inspect(string savePath)
    {
        var save = ReadSaveFile(savePath);
        var icon = save.Files.FirstOrDefault(f => f.Name == "icon.sys");
        return new McIncoming(save.Folder, icon is null ? null : IconSys.Title(icon.Data), McDate.Read(save.Modified));
    }

    /// <summary>A <c>.psu</c> of the computer, its size checked before it is read; the format is decided by the content.</summary>
    private static McSaveData ReadSaveFile(string path)
    {
        byte[] bytes;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length > PsuFile.MaxBytes) throw new MemoryCardException(MemoryCardProblem.SaveFileDamaged, "bigger than 64 MB");
            bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new MemoryCardException(MemoryCardProblem.SaveFileUnknown, e.Message, inner: e);
        }
        return PsuFile.Read(bytes);
    }

    /// <summary>
    /// Puts the save file <paramref name="savePath"/> on the card: the new card is built in memory, written to <c>.part</c>,
    /// read back from the stick and compared, and only then swapped by name, the card that was there kept as
    /// <c>.bin.anterior</c>. The card kept before goes to <c>.bin.troca</c> during the swap and is deleted only once the new
    /// card is in place and read back. Nothing is written if the card is not the one that was opened
    /// (<paramref name="fingerprint"/>), if a swap of it stopped half way (<c>SwapPending</c>), or if the stick has no room.
    /// Throws <see cref="MemoryCardException"/>, <see cref="StickEditException"/> (stick gone) or <see cref="OperationCanceledException"/>.
    /// </summary>
    public async Task ImportAsync(string root, string cardName, string fingerprint, string savePath, bool replace, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var path = CardPath(root, cardName);
        if (File.Exists(path + SwapSuffix)) throw new MemoryCardException(MemoryCardProblem.SwapPending, ".troca exists");
        var (card, bytes) = Load(root, path);
        if (Fingerprint(bytes) != fingerprint) throw new MemoryCardException(MemoryCardProblem.CardChanged, "fingerprint differs");
        var save = ReadSaveFile(savePath);
        var image = McCardEditor.Import(card, save, replace, _now());
        ct.ThrowIfCancellationRequested();
        await Task.Run(() => WriteAndSwap(root, path, fingerprint, image, ct), ct);
    }

    /// <summary>
    /// The swap, by names only: kept card → <c>.troca</c>, card → <c>.anterior</c>, <c>.part</c> → card, card read back,
    /// <c>.troca</c> deleted. Every state a power cut can leave is one <see cref="RestorePrevious"/> puts right without
    /// deleting a card; a failure the program sees is undone here, back to the two cards it found.
    /// </summary>
    private void WriteAndSwap(string root, string path, string fingerprint, byte[] image, CancellationToken ct)
    {
        CheckRoom(path, image.Length);
        var part = path + ".part";
        var previous = path + PreviousSuffix;
        var swap = path + SwapSuffix;
        bool partMade = false, aside = false, oldMoved = false, newMoved = false;
        try
        {
            partMade = true;
            WritePart(part, image, ct);

            // The card on the stick must still be the one that was opened, and no swap may have started meanwhile.
            Step(StoreStep.BeforeSwap);
            if (File.Exists(swap)) throw new MemoryCardException(MemoryCardProblem.SwapPending, ".troca appeared");
            if (Fingerprint(ReadLimited(root, path, McCard.MaxFileBytes)) != fingerprint)
                throw new MemoryCardException(MemoryCardProblem.CardChanged, "card changed during the write");

            if (File.Exists(previous))
            {
                File.Move(previous, swap);
                aside = true;
                Step(StoreStep.PreviousAside);
            }
            File.Move(path, previous);
            oldMoved = true;
            Step(StoreStep.OldMoved);
            File.Move(part, path);
            newMoved = true;
            partMade = false;
            Step(StoreStep.NewMoved);
            if (!SameOnDisk(path, image)) throw new MemoryCardException(MemoryCardProblem.ReadBackFailed, "card in place differs");
            Step(StoreStep.NewChecked);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (UndoOnFailure) Undo();
            throw StickWriteFailed(root, e);
        }
        catch
        {
            if (UndoOnFailure) Undo();
            throw;
        }

        // Done: the card kept before can go. If it cannot, the window offers it as a card of its own.
        if (aside) TryDelete(swap);

        void Undo()
        {
            // Back to the two cards found, one rename at a time; any rename that fails leaves a state the window puts right.
            try
            {
                if (newMoved)
                {
                    File.Move(path, part);
                    newMoved = false;
                    partMade = true;
                }
                if (oldMoved && !File.Exists(path)) { File.Move(previous, path); oldMoved = false; }
                if (aside && !oldMoved && !File.Exists(previous)) File.Move(swap, previous);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* CardsToRecover offers the rest */ }
            if (partMade) TryDelete(part);
        }
    }

    /// <summary>Room for the card and <see cref="CopyPlanner.SpareBytes"/> on the drive of <paramref name="path"/>, or <c>StickFull</c> in MB.</summary>
    private void CheckRoom(string path, long bytes)
    {
        const long Mb = 1024 * 1024;
        long free = _freeBytes(path);
        long needed = bytes + CopyPlanner.SpareBytes;
        if (free < needed) throw new MemoryCardException(MemoryCardProblem.StickFull, $"{needed} > {free}", (needed + Mb - 1) / Mb, free / Mb);
    }

    /// <summary>
    /// The card in a <c>.part</c> of our own (one left by a crash is ours too, and is replaced): reserved, written in one go,
    /// flushed to the device, read back from the device and in one piece. The caller deletes it on failure.
    /// </summary>
    private void WritePart(string part, byte[] image, CancellationToken ct)
    {
        using (var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(image.Length);
            fs.Write(image);
            fs.Flush(true);
        }
        Step(StoreStep.Written);
        ct.ThrowIfCancellationRequested();
        if (!SameOnDisk(part, image)) throw new MemoryCardException(MemoryCardProblem.ReadBackFailed, "stick gave back other bytes");
        Step(StoreStep.ReadBack);
        if (_countExtents(part) > 1) throw new MemoryCardException(MemoryCardProblem.Fragmented, "new card in pieces");
        ct.ThrowIfCancellationRequested();
    }

    private static Exception StickWriteFailed(string root, Exception e) =>
        !Directory.Exists(root)
            ? new StickEditException(StickGameEdits.StickMissingText, e)
            : new MemoryCardException(MemoryCardProblem.WriteFailed, e.Message, inner: e);

    private void Step(StoreStep step) => OnStep?.Invoke(step);

    /// <summary>The file as the device gives it back, compared with what was meant to be there.</summary>
    private static bool SameOnDisk(string path, byte[] expected)
    {
        using var stream = new UncachedReadStream(path);
        if (stream.Length != expected.Length) return false;
        var buffer = new byte[1 << 20];
        long at = 0;
        int got;
        while ((got = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (at + got > expected.Length || !buffer.AsSpan(0, got).SequenceEqual(expected.AsSpan((int)at, got))) return false;
            at += got;
        }
        return at == expected.Length;
    }

    /// <summary>
    /// "Voltar ao cartão anterior". A card left half way (<see cref="CardsToRecover"/>) is put right first:
    /// <list type="bullet">
    /// <item><c>.troca</c> alone → <c>.bin</c>; <c>.anterior</c> alone → <c>.bin</c>; <c>.anterior</c> and <c>.troca</c> →
    /// <c>.anterior</c> to <c>.bin</c>, <c>.troca</c> to <c>.anterior</c>;</item>
    /// <item><c>.bin</c> and <c>.troca</c> → <c>.troca</c> to <c>.anterior</c>;</item>
    /// <item>all three → the <c>.troca</c> becomes a card of its own (its name is returned).</item>
    /// </list>
    /// Otherwise the card and the kept one swap, through <c>.troca</c> (a second call swaps them back). Nothing is ever
    /// deleted. Throws <see cref="MemoryCardException"/> (<c>NoPrevious</c>, <c>WriteFailed</c>) or <see cref="StickEditException"/>.
    /// </summary>
    /// <returns>The name of the new card made from an extra copy; null otherwise.</returns>
    public string? RestorePrevious(string root, string cardName)
    {
        var path = CardPath(root, cardName);
        var previous = path + PreviousSuffix;
        var swap = path + SwapSuffix;
        try
        {
            bool hasBin = File.Exists(path), hasPrevious = File.Exists(previous), hasSwap = File.Exists(swap);
            if (hasSwap)
            {
                if (hasBin && hasPrevious)
                {
                    var extra = ExtraName(root, cardName);
                    File.Move(swap, CardPath(root, extra));
                    return extra;
                }
                if (hasBin) { File.Move(swap, previous); return null; }
                if (hasPrevious)
                {
                    File.Move(previous, path);
                    Step(StoreStep.RestorePreviousBack);
                    File.Move(swap, previous);
                    return null;
                }
                File.Move(swap, path);
                return null;
            }
            if (!hasPrevious) throw new MemoryCardException(MemoryCardProblem.NoPrevious, "no kept card");
            if (!hasBin)
            {
                File.Move(previous, path);
                return null;
            }
            File.Move(path, swap);
            Step(StoreStep.RestoreCurrentAside);
            File.Move(previous, path);
            Step(StoreStep.RestorePreviousBack);
            File.Move(swap, previous);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw StickWriteFailed(root, e);
        }
    }

    /// <summary>
    /// "&lt;name&gt;_salvo" (then "_salvo2", "_salvo3"...), cut so the whole name has at most 31 letters, with no
    /// <c>.bin</c>, <c>.anterior</c> or <c>.troca</c> of that name on the stick.
    /// </summary>
    private static string ExtraName(string root, string cardName)
    {
        var dir = Path.Combine(root, FolderName);
        for (int n = 1; ; n++)
        {
            var tail = n == 1 ? "_salvo" : "_salvo" + n;
            var name = cardName[..Math.Min(cardName.Length, 31 - tail.Length)].TrimEnd(' ', '.') + tail;
            if (!NameTaken(dir, name)) return name;
        }
    }

    private static bool NameTaken(string dir, string name) =>
        File.Exists(Path.Combine(dir, name + ".bin")) || File.Exists(Path.Combine(dir, name + ".bin" + PreviousSuffix))
        || File.Exists(Path.Combine(dir, name + ".bin" + SwapSuffix));

    /// <summary>A kept copy (<c>.bin.anterior</c> or <c>.bin.troca</c>) of <paramref name="name"/> is on the stick.</summary>
    internal static bool HasKeptCopy(string root, string name)
    {
        var dir = Path.Combine(root, FolderName);
        return File.Exists(Path.Combine(dir, name + ".bin" + PreviousSuffix)) || File.Exists(Path.Combine(dir, name + ".bin" + SwapSuffix));
    }

    /// <summary>Cards a stopped write or swap left: any <c>.bin.troca</c>, or a <c>.bin.anterior</c> with no <c>.bin</c>.</summary>
    public IReadOnlyList<McStuck> CardsToRecover(string root)
    {
        var dir = Path.Combine(root, FolderName);
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(dir)) return [];
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".bin" + SwapSuffix, StringComparison.OrdinalIgnoreCase))
                    names.Add(name[..^(".bin" + SwapSuffix).Length]);
                else if (name.EndsWith(".bin" + PreviousSuffix, StringComparison.OrdinalIgnoreCase)
                    && !File.Exists(Path.Combine(dir, name[..^PreviousSuffix.Length])))
                    names.Add(name[..^(".bin" + PreviousSuffix).Length]);
            }
            var list = new List<McStuck>();
            foreach (var name in names)
            {
                var path = Path.Combine(dir, name + ".bin");
                bool hasBin = File.Exists(path), hasPrevious = File.Exists(path + PreviousSuffix);
                var kind = !hasBin ? McStuckKind.Missing : hasPrevious ? McStuckKind.ExtraCopy : McStuckKind.SwapUnfinished;
                list.Add(new McStuck(name, kind, kind == McStuckKind.ExtraCopy ? ExtraName(root, name) : null));
            }
            return list;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
