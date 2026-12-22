namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// The <c>.psu</c> (EMS) save file: no signature; the folder entry (length = files + 2), "." and "..", then for each file its
/// 512-byte entry followed by its data padded to a multiple of 1024. Cluster and position mean nothing here. The padding is
/// never read (zero or 0xFF, both seen); only the last file may come without it. There is no checksum.
/// </summary>
internal static class PsuFile
{
    public const int MaxBytes = 64 * 1024 * 1024;
    private const int Entry = McEntry.Size, Pad = 1024;

    public static byte[] Write(McSaveData save)
    {
        long size = 3L * Entry + save.Files.Sum(f => Entry + Padded(f.Data.Length));
        var b = new byte[size];
        new McEntry(save.Mode, (uint)(save.Files.Count + 2), save.Created, 0, 0, save.Modified, save.Attributes, save.Folder).Write(b);
        new McEntry(McEntry.FolderMode, 0, save.Created, 0, 0, save.Modified, 0, ".").Write(b.AsSpan(Entry));
        new McEntry(McEntry.FolderMode, 0, save.Created, 0, 0, save.Modified, 0, "..").Write(b.AsSpan(2 * Entry));
        int pos = 3 * Entry;
        foreach (var f in save.Files)
        {
            new McEntry(f.Mode, (uint)f.Data.Length, f.Created, 0, 0, f.Modified, f.Attributes, f.Name).Write(b.AsSpan(pos));
            f.Data.CopyTo(b, pos + Entry);
            pos += Entry + Padded(f.Data.Length);
        }
        return b;
    }

    private static int Padded(int length) => (length + Pad - 1) / Pad * Pad;

    /// <summary>A folder entry first, then "." and "..": what any PSU starts with.</summary>
    public static bool LooksLikePsu(ReadOnlySpan<byte> file)
    {
        if (file.Length < 3 * Entry) return false;
        var folder = McEntry.Read(file);
        return folder.IsFolder && McEntry.Read(file[Entry..]).Name == "." && McEntry.Read(file[(2 * Entry)..]).Name == "..";
    }

    /// <summary>
    /// Throws <see cref="MemoryCardProblem.SaveFileUnknown"/>, <c>SaveFileDamaged</c>, <c>SaveFileBadName</c> or <c>SaveHasFolders</c>.
    /// <paramref name="checkNames"/> false only to read back a <c>.psu</c> just exported: what the console wrote is taken as it is
    /// (a name with a space, 32 letters); the rule of names is for what goes <b>into</b> a card.
    /// </summary>
    public static McSaveData Read(byte[] file, bool checkNames = true)
    {
        if (file.Length > MaxBytes) throw Fail(MemoryCardProblem.SaveFileDamaged, "bigger than 64 MB");
        if (!LooksLikePsu(file)) throw Fail(MemoryCardProblem.SaveFileUnknown, "no PSU header");
        var folder = McEntry.Read(file);
        // Each file takes at least one entry: a count past what the file can hold is damage, before anything is reserved.
        if (folder.Length < 2 || folder.Length - 2 > (file.Length - 3L * Entry) / Entry) throw Fail(MemoryCardProblem.SaveFileDamaged, "entry count");
        if (checkNames && !McEntry.IsSafeName(folder.Name)) throw Fail(MemoryCardProblem.SaveFileBadName, "folder name");

        int count = (int)folder.Length - 2;
        var files = new List<McFile>(count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        long pos = 3L * Entry;
        for (int i = 0; i < count; i++)
        {
            if (pos + Entry > file.Length) throw Fail(MemoryCardProblem.SaveFileDamaged, "entry past the end");
            var e = McEntry.Read(file.AsSpan((int)pos, Entry));
            if (e.IsFolder) throw Fail(MemoryCardProblem.SaveHasFolders, e.Name);
            if (!e.IsFile) throw Fail(MemoryCardProblem.SaveFileDamaged, "entry that is not a file");
            if (checkNames && (!McEntry.IsSafeName(e.Name) || !names.Add(e.Name))) throw Fail(MemoryCardProblem.SaveFileBadName, "file name");
            long start = pos + Entry, end = start + e.Length;
            if (end > file.Length) throw Fail(MemoryCardProblem.SaveFileDamaged, "data past the end");
            files.Add(new McFile(e.Name, e.Mode, e.Created, e.Modified, e.Attributes, file.AsSpan((int)start, (int)e.Length).ToArray()));
            pos = start + Padded((int)e.Length);
            if (pos > file.Length && i < count - 1) throw Fail(MemoryCardProblem.SaveFileDamaged, "padding missing before the last file");
        }
        return new McSaveData(folder.Name, folder.Mode, folder.Created, folder.Modified, folder.Attributes, files);
    }

    private static MemoryCardException Fail(MemoryCardProblem p, string detail) => new(p, "PSU: " + detail);
}
