using System.Security.Cryptography;
using PS2Kit.Core.Client;

namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// What the memory cards window shows of one card. <see cref="FreeKb"/> and <see cref="TotalKb"/> count what the console
/// uses (1 KB per cluster). <see cref="CanWrite"/> is false for a card with a damaged save or an interrupted write.
/// <see cref="PreviousDate"/> is the date of the kept card (<c>.bin.anterior</c>), null when there is none.
/// <see cref="Fingerprint"/> is the SHA-256 of the file as it was read: a write is refused if the card changed since.
/// <see cref="Interrupted"/> says which of the two reasons turned <see cref="CanWrite"/> off.
/// </summary>
public sealed record MemoryCardContents(string Name, int SizeMb, IReadOnlyList<McSave> Saves, int FreeKb, int TotalKb,
    bool CanWrite, DateTimeOffset? PreviousDate, string Fingerprint, bool Interrupted = false);

/// <summary>
/// Reads and writes the virtual memory cards of the stick (<c>VMC\&lt;name&gt;.bin</c>) and save files on the computer.
/// Writes only in the <c>VMC</c> folder of the stick and in the file the user chose in "Salvar como". An open card is never
/// written over: a new card goes to <c>.part</c>, is read back, compared and swapped by name, the old one kept.
/// </summary>
/// <param name="countExtents">How many pieces a file is stored in (<c>FragmentationChecker.CountExtents</c> in the app).</param>
/// <param name="freeBytes">Free bytes of the drive of a path.</param>
/// <param name="now">The clock (dates of what is written).</param>
public sealed partial class MemoryCardStore(Func<string, int> countExtents, Func<string, long> freeBytes, Func<DateTimeOffset> now)
{
    internal const string FolderName = "VMC";
    internal const string PreviousSuffix = ".anterior";
    internal const string SwapSuffix = ".troca";

    private readonly Func<string, int> _countExtents = countExtents;
    private readonly Func<string, long> _freeBytes = freeBytes;
    private readonly Func<DateTimeOffset> _now = now;

    /// <summary>Reads and lists a card. Throws <see cref="MemoryCardException"/>, <see cref="StickEditException"/> (stick gone) or IO errors.</summary>
    public MemoryCardContents Open(string root, string cardName)
    {
        var path = CardPath(root, cardName);
        var (card, bytes) = Load(root, path);
        return new MemoryCardContents(cardName, card.SizeMb, card.Saves, card.FreeClusters, card.Layout.UsableClusters,
            !card.HasDamage && !card.IsInterrupted, PreviousDate(path), Fingerprint(bytes), card.IsInterrupted);
    }

    private static DateTimeOffset? PreviousDate(string path)
    {
        try
        {
            var previous = new FileInfo(path + PreviousSuffix);
            return previous.Exists ? new DateTimeOffset(previous.LastWriteTimeUtc, TimeSpan.Zero) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string Fingerprint(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>
    /// <c>VMC\&lt;name&gt;.bin</c> of the stick; <see cref="ArgumentException"/> for a name that would leave that folder, and
    /// <see cref="StickEditException"/> when the stick is gone.
    /// </summary>
    internal static string CardPath(string root, string cardName)
    {
        if (!Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);
        var dir = Path.Combine(root, FolderName);
        var file = cardName + ".bin";
        if (!StickGameEdits.IsPlainName(file) || string.IsNullOrWhiteSpace(cardName))
            throw new ArgumentException("Card name out of the VMC folder.", nameof(cardName));
        var full = StickGameEdits.Inside(root, Path.Combine(dir, file));
        if (full is null || !string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Card name out of the VMC folder.", nameof(cardName));
        return full;
    }

    /// <summary>Reads the whole card (size checked first) and opens it.</summary>
    private static (McCard Card, byte[] Bytes) Load(string root, string path)
    {
        var bytes = ReadLimited(root, path, McCard.MaxFileBytes);
        return (McCard.Open(bytes), bytes);
    }

    private static byte[] ReadLimited(string root, string path, long limit)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length > limit) throw new MemoryCardException(MemoryCardProblem.UnsupportedSize, $"{fs.Length} bytes");
            var bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && !Directory.Exists(root))
        {
            throw new StickEditException(StickGameEdits.StickMissingText, e);
        }
    }

    /// <summary>
    /// Writes the save <paramref name="folder"/> as a <c>.psu</c> in <paramref name="destination"/> (the file chosen in "Salvar como",
    /// which already asked before replacing one): written to a new <c>.part</c> next to it, read back, compared, renamed. The card is
    /// only read. Throws <see cref="MemoryCardException"/> (<c>SaveDamaged</c>, <c>SaveHasFolders</c>, <c>PcWriteFailed</c>).
    /// </summary>
    public async Task ExportAsync(string root, string cardName, string folder, string destination, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (card, _) = Load(root, CardPath(root, cardName));
        var save = card.ReadSave(folder);
        var bytes = PsuFile.Write(save);
        await WriteOnPcAsync(destination, bytes, back => PsuFile.Read(back, checkNames: false).SameAs(save), ct);
    }

    /// <summary>A file on the computer: new <c>.part</c> (never one that exists), flushed, read back, checked, then moved over the destination.</summary>
    private static async Task WriteOnPcAsync(string destination, byte[] bytes, Func<byte[], bool> same, CancellationToken ct)
    {
        string? created = null;   // only a file this call created is ever deleted
        try
        {
            FileStream? fs = null;
            for (int i = 0; fs is null; i++)
            {
                var part = i == 0 ? destination + ".part" : $"{destination}.{i}.part";
                try
                {
                    fs = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    created = part;
                }
                catch (IOException) when (i < 9 && File.Exists(part)) { /* someone else's file: try another name */ }
            }
            await using (fs)
            {
                await fs.WriteAsync(bytes, ct);
                fs.Flush(true);
            }
            var back = await File.ReadAllBytesAsync(created!, ct);
            bool ok;
            try { ok = back.AsSpan().SequenceEqual(bytes) && same(back); }
            catch (MemoryCardException) { ok = false; }
            if (!ok) throw new MemoryCardException(MemoryCardProblem.PcWriteFailed, "read back differs");
            File.Move(created!, destination, overwrite: true);
            created = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new MemoryCardException(MemoryCardProblem.PcWriteFailed, e.Message, inner: e);
        }
        finally
        {
            if (created is not null) TryDelete(created);
        }
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* nothing more to do */ }
    }

    /// <summary>"&lt;save folder&gt;.psu", with what Windows refuses in a file name turned into "_" (and a "_" before CON, NUL...).</summary>
    public static string SuggestedFileName(string folder)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(folder.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return (Apps.AppNames.IsReserved(name) ? "_" + name : name) + ".psu";
    }
}
