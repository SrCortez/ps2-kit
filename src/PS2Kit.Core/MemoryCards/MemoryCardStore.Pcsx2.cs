using PS2Kit.Core.Client;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.MemoryCards;

public sealed partial class MemoryCardStore
{
    /// <summary>
    /// "Trazer do PCSX2…": the card of the PCSX2 file <paramref name="pcsx2Path"/> (only read) becomes the <b>new</b> card
    /// <c>VMC\&lt;newName&gt;.bin</c>, written as in an import (<c>.part</c>, read back, in one piece) and then named; an existing
    /// card is never replaced. Throws <see cref="ArgumentException"/> (<see cref="VmcStore.NameProblem"/>),
    /// <see cref="InvalidOperationException"/> (<see cref="VmcStore.ExistsText"/>), <see cref="MemoryCardException"/> or
    /// <see cref="StickEditException"/>.
    /// </summary>
    public async Task<VmcEntry> BringAsync(string pcsx2Path, string root, string newName, CancellationToken ct)
    {
        if (VmcStore.NameProblem(newName) is { } problem) throw new ArgumentException(problem, nameof(newName));
        var path = CardPath(root, newName);
        if (File.Exists(path)) throw new InvalidOperationException(VmcStore.ExistsText);
        if (HasKeptCopy(root, newName)) throw new InvalidOperationException(VmcStore.KeptCopyText);
        byte[] file;
        using (var fs = new FileStream(pcsx2Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (fs.Length > McCard.MaxFileBytes) throw new MemoryCardException(MemoryCardProblem.UnsupportedSize, $"{fs.Length} bytes");
            file = new byte[fs.Length];
            await fs.ReadExactlyAsync(file, ct);
        }
        var image = Pcsx2Card.ToOpl(file);
        var card = McCard.Open(image);
        ct.ThrowIfCancellationRequested();
        await Task.Run(() => WriteNew(root, path, image, ct), ct);
        return new VmcEntry(newName, card.SizeMb, true, false);
    }

    private void WriteNew(string root, string path, byte[] image, CancellationToken ct)
    {
        CheckRoom(path, image.Length);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        bool partMade = false;
        try
        {
            partMade = true;
            WritePart(part, image, ct);
            File.Move(part, path);   // never over a card that appeared meanwhile
            partMade = false;
        }
        catch (IOException) when (File.Exists(path) && partMade)
        {
            TryDelete(part);
            throw new InvalidOperationException(VmcStore.ExistsText);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (partMade) TryDelete(part);
            throw StickWriteFailed(root, e);
        }
        catch
        {
            if (partMade) TryDelete(part);
            throw;
        }
    }

    /// <summary>
    /// "Levar para o PCSX2…": the card as a PCSX2 file (with ECC) in <paramref name="destination"/>, the file chosen in
    /// "Salvar como". The card on the stick is only read. Throws <see cref="MemoryCardException"/> (<c>PcWriteFailed</c>, ...).
    /// </summary>
    public async Task SendAsync(string root, string cardName, string destination, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (card, _) = Load(root, CardPath(root, cardName));
        var file = Pcsx2Card.FromOpl(card);
        await WriteOnPcAsync(destination, file, back => SameButPage1(Pcsx2Card.ToOpl(back), card.Image), ct);
    }

    /// <summary>Equal except page 1, which means nothing to the console and which reading a PCSX2 file always erases.</summary>
    private static bool SameButPage1(byte[] a, byte[] b)
    {
        const int Page = McLayout.PageSize;
        return a.Length == b.Length && a.AsSpan(0, Page).SequenceEqual(b.AsSpan(0, Page)) && a.AsSpan(2 * Page).SequenceEqual(b.AsSpan(2 * Page));
    }
}
