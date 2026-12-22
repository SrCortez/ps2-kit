using System.Buffers.Binary;

namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// Puts a save on a card, in memory: the result is a <b>new</b> image and <see cref="McCard.Image"/> never changes. Only free
/// clusters (and, when replacing, the clusters the owner map gives to the old save) are used. The result is opened again from
/// scratch and every other save must come out identical, or nothing is returned.
/// </summary>
internal static class McCardEditor
{
    private const uint LastInChain = 0xFFFFFFFF, InUse = 0x80000000, Exists = McEntry.Exists;
    private const int ClusterSize = McLayout.ClusterSize;

    private static int FolderClusters(McSaveData save) => (save.Files.Count + 2 + 1) / 2;
    private static int DataClusters(int length) => (length + ClusterSize - 1) / ClusterSize;

    /// <summary>Where the entry of the save goes in the root: the first deleted entry (or the one of the save being replaced), else the end.</summary>
    private static (int Index, bool Grow) RootSlot(McCard card, int replacedIndex)
    {
        for (int i = 2; i < card.RootLength; i++)
        {
            if (i == replacedIndex) return (i, false);
            var mode = BinaryPrimitives.ReadUInt16LittleEndian(card.Image.AsSpan(card.RootEntryOffset(i)));
            if ((mode & Exists) == 0) return (i, false);
        }
        var end = card.RootLength;
        return (end, end % 2 == 0 && end / 2 >= card.RootClusters.Count);
    }

    /// <summary>
    /// Throws <see cref="MemoryCardProblem.InterruptedWrite"/>, <c>HasDamagedSaves</c>, <c>SaveFileBadName</c>, <c>SaveFileDamaged</c>,
    /// <c>SaveExists</c>, <c>CardFull</c> (with KB), <c>NameTakenByFile</c> or <c>CheckFailed</c> (the check of the result did not match).
    /// </summary>
    public static byte[] Import(McCard card, McSaveData save, bool replace, DateTimeOffset now)
    {
        if (card.IsInterrupted) throw new MemoryCardException(MemoryCardProblem.InterruptedWrite, "backup block in use");
        if (card.HasDamage) throw new MemoryCardException(MemoryCardProblem.HasDamagedSaves, "card has damage");
        Validate(save);

        if (card.HasLooseFile(save.Folder)) throw new MemoryCardException(MemoryCardProblem.NameTakenByFile, save.Folder);
        var oldId = card.IdOf(save.Folder);
        if (oldId > 0 && !replace) throw new MemoryCardException(MemoryCardProblem.SaveExists, save.Folder);
        var old = oldId > 0 ? card.ClustersOf(save.Folder).ToHashSet() : [];
        var oldIndex = oldId > 0 ? card.RootIndexOf(save.Folder) : -1;

        // Free for this save: free in the card, or the old save's own clusters (never by following its chains again).
        var free = new List<int>();
        for (int c = 0; c < card.Layout.UsableEnd; c++)
            if (card.IsFree(c) || (old.Contains(c) && !card.Layout.IsBadCluster(c))) free.Add(c);
        var (slot, grow) = RootSlot(card, oldIndex);
        long needed = FolderClusters(save) + save.Files.Sum(f => (long)DataClusters(f.Data.Length)) + (grow ? 1 : 0);
        if (needed > free.Count) throw new MemoryCardException(MemoryCardProblem.CardFull, $"{needed} > {free.Count}", needed, free.Count);

        var image = (byte[])card.Image.Clone();
        void SetFat(int c, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(card.FatOffset(c)), v);
        Span<byte> Cluster(int c) => image.AsSpan(card.ClusterOffset(c), ClusterSize);

        // 1. The old save goes: its root entry loses 0x8000, its clusters lose bit 31.
        if (oldId > 0)
        {
            var at = card.RootEntryOffset(oldIndex);
            var mode = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(at));
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(at), (ushort)(mode & ~Exists));
            foreach (var c in old) SetFat(c, card.Fat(c) & ~InUse);
        }

        // 2. Clusters from the lowest free one up; each chain linked in the FAT.
        int next = 0;
        List<int> Take(int count)
        {
            var list = free.GetRange(next, count);
            next += count;
            for (int i = 0; i < list.Count; i++) SetFat(list[i], i == list.Count - 1 ? LastInChain : InUse | (uint)list[i + 1]);
            foreach (var c in list) Cluster(c).Clear();
            return list;
        }

        var firstOf = new uint[save.Files.Count];
        for (int f = 0; f < save.Files.Count; f++)
        {
            var data = save.Files[f].Data;
            var chain = Take(DataClusters(data.Length));
            firstOf[f] = chain.Count > 0 ? (uint)chain[0] : LastInChain;
            for (int k = 0; k < chain.Count; k++)
                data.AsSpan(k * ClusterSize, Math.Min(ClusterSize, data.Length - k * ClusterSize)).CopyTo(Cluster(chain[k]));
        }

        var folder = Take(FolderClusters(save));
        Span<byte> Entry(int i) => image.AsSpan(card.ClusterOffset(folder[i / 2]) + i % 2 * McEntry.Size, McEntry.Size);
        new McEntry(McEntry.FolderMode, 0, save.Created, 0, (uint)slot, save.Modified, 0, ".").Write(Entry(0));
        new McEntry(McEntry.FolderMode, 0, save.Created, 0, 0, save.Modified, 0, "..").Write(Entry(1));
        for (int f = 0; f < save.Files.Count; f++)
        {
            var file = save.Files[f];
            new McEntry(file.Mode, (uint)file.Data.Length, file.Created, firstOf[f], 0, file.Modified, file.Attributes, file.Name).Write(Entry(f + 2));
        }

        // 3. The root: a new cluster at the end of its chain when it is full, then the entry, then "." (count and date).
        var rootChain = card.RootClusters.ToList();
        if (grow)
        {
            var added = Take(1)[0];
            SetFat(rootChain[^1], InUse | (uint)added);
            rootChain.Add(added);
        }
        var entryAt = card.ClusterOffset(rootChain[slot / 2]) + slot % 2 * McEntry.Size;
        new McEntry(save.Mode, (uint)(save.Files.Count + 2), save.Created, (uint)folder[0], 0, save.Modified, save.Attributes, save.Folder)
            .Write(image.AsSpan(entryAt, McEntry.Size));
        var dot = card.ClusterOffset(0);
        if (slot == card.RootLength) BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(dot + 4), (uint)(card.RootLength + 1));
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(dot + 24), McDate.Write(now));

        Verify(card, image, save, oldId > 0 ? old : null);
        return image;
    }

    private static void Validate(McSaveData save)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (!McEntry.IsSafeName(save.Folder) || save.Files.Any(f => !McEntry.IsSafeName(f.Name) || !names.Add(f.Name)))
            throw new MemoryCardException(MemoryCardProblem.SaveFileBadName, "names");
        var folder = new McEntry(save.Mode, 0, 0, 0, 0, 0, 0, save.Folder);
        if (!folder.IsFolder || save.Files.Any(f => !new McEntry(f.Mode, 0, 0, 0, 0, 0, 0, f.Name).IsFile))
            throw new MemoryCardException(MemoryCardProblem.SaveFileDamaged, "modes");
    }

    /// <summary>
    /// The result opened from scratch: no damage, every other save identical (data, modes, dates, and the bytes of every cluster
    /// owned before), and the new save equal to what was imported. Anything else is <see cref="MemoryCardProblem.CheckFailed"/> (nothing was written).
    /// </summary>
    internal static void Verify(McCard before, byte[] image, McSaveData save, HashSet<int>? replaced)
    {
        McCard after;
        try { after = McCard.Open(image); }
        catch (MemoryCardException e) { throw Mismatch("reopen: " + e.Message); }
        if (after.HasDamage || after.IsInterrupted) throw Mismatch("damage after the write");

        foreach (var s in before.Saves)
        {
            if (s.Folder == save.Folder) continue;
            var other = after.Saves.SingleOrDefault(x => x.Folder == s.Folder);
            if (other is null || other != s) throw Mismatch("listing of " + s.Folder);
            if (!s.HasFolders && !after.ReadSave(s.Folder).SameAs(before.ReadSave(s.Folder))) throw Mismatch("content of " + s.Folder);
        }

        // Every cluster that belonged to something else (a save, a file of the root, a lost one) keeps its FAT entry and its bytes.
        for (int c = 0; c < before.Layout.AllocEnd; c++)
        {
            var owner = before.Owner(c);
            bool keep = owner > 0 ? replaced is null || !replaced.Contains(c) : owner < 0 && (before.Fat(c) & InUse) != 0;
            if (!keep) continue;
            if (after.Fat(c) != before.Fat(c)
                || !image.AsSpan(before.ClusterOffset(c), ClusterSize).SequenceEqual(before.Image.AsSpan(before.ClusterOffset(c), ClusterSize)))
                throw Mismatch($"cluster {c} changed");
        }

        if (!after.ReadSave(save.Folder).SameAs(save)) throw Mismatch("new save differs");
    }

    private static MemoryCardException Mismatch(string detail) => new(MemoryCardProblem.CheckFailed, "Check after import: " + detail);
}
