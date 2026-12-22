namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// The memory card file of the PCSX2 emulator: the same file system as the OPL card, with the 16-byte spare (ECC) after each
/// page. The PCSX2 also opens files without it; which one a file is comes from the superblock (clusters × 1024 or × 1056),
/// never from the extension nor from the size alone (32 MB with ECC is exactly 33 MB). Only 8, 16, 32 and 64 MB cards.
/// </summary>
internal static class Pcsx2Card
{
    public const int RawPageSize = McEcc.PageSize + McEcc.SpareSize;
    private static readonly int[] Sizes = [8, 16, 32, 64];

    /// <summary>
    /// The OPL card inside a PCSX2 file (with or without ECC), page 1 erased (the PCSX2 keeps 8 bytes of its own at 0x210
    /// without fixing that page's ECC). The ECC is checked on every page that means something except page 1; a free page is
    /// not looked at. Throws <see cref="MemoryCardException"/> (<c>NotFormatted</c> for a card the emulator never formatted,
    /// <c>SizeMismatch</c>, <c>UnsupportedSize</c>, <c>BadChecksum</c>, <c>HasDamagedSaves</c>, <c>InterruptedWrite</c>, ...).
    /// </summary>
    public static byte[] ToOpl(byte[] file)
    {
        if (file.Length == McCard.Ps1Bytes) throw new MemoryCardException(MemoryCardProblem.Ps1Card, "128 KB");
        var layout = McLayout.Read(file.AsSpan(0, Math.Min(file.Length, McEcc.PageSize)));
        CheckSize(layout.Clusters);
        long plain = (long)layout.Clusters * McLayout.ClusterSize;
        long raw = plain / McEcc.PageSize * RawPageSize;
        bool withEcc;
        if (file.Length == plain) withEcc = false;
        else if (file.Length == raw) withEcc = true;
        else throw new MemoryCardException(MemoryCardProblem.SizeMismatch, $"{file.Length} bytes for {layout.Clusters} clusters");

        var image = new byte[plain];
        int pages = (int)(plain / McEcc.PageSize);
        int stride = withEcc ? RawPageSize : McEcc.PageSize;
        for (int p = 0; p < pages; p++) file.AsSpan(p * stride, McEcc.PageSize).CopyTo(image.AsSpan(p * McEcc.PageSize));
        image.AsSpan(McEcc.PageSize, McEcc.PageSize).Fill(0xFF);

        var card = McCard.Open(image);
        Convertible(card);
        if (withEcc)
        {
            int pagesPerCluster = McLayout.ClusterSize / McEcc.PageSize;
            foreach (var cluster in card.UsedClusters)
                for (int k = 0; k < pagesPerCluster; k++)
                {
                    int p = cluster * pagesPerCluster + k;
                    if (p == 1) continue;
                    if (!McEcc.Matches(file.AsSpan(p * RawPageSize, McEcc.PageSize), file.AsSpan(p * RawPageSize + McEcc.PageSize, McEcc.SpareSize)))
                        throw new MemoryCardException(MemoryCardProblem.BadChecksum, $"page {p}");
                }
        }
        return image;
    }

    /// <summary>The PCSX2 file (with ECC) of an OPL card. Throws <see cref="MemoryCardException"/> for a card that should not travel.</summary>
    public static byte[] FromOpl(McCard card)
    {
        CheckSize(card.Layout.Clusters);
        Convertible(card);
        var image = card.Image;
        int pages = image.Length / McEcc.PageSize;
        var file = new byte[(long)pages * RawPageSize];
        for (int p = 0; p < pages; p++)
        {
            var page = image.AsSpan(p * McEcc.PageSize, McEcc.PageSize);
            page.CopyTo(file.AsSpan(p * RawPageSize));
            McEcc.WriteSpare(page, file.AsSpan(p * RawPageSize + McEcc.PageSize, McEcc.SpareSize));
        }
        return file;
    }

    private static void CheckSize(int clusters)
    {
        if (Array.IndexOf(Sizes, clusters / 1024) < 0 || clusters % 1024 != 0)
            throw new MemoryCardException(MemoryCardProblem.UnsupportedSize, $"clusters {clusters}");
    }

    private static void Convertible(McCard card)
    {
        if (card.IsInterrupted) throw new MemoryCardException(MemoryCardProblem.InterruptedWrite, "backup block in use");
        if (card.HasDamage) throw new MemoryCardException(MemoryCardProblem.HasDamagedSaves, "card has damage");
    }
}
