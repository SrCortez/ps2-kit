using PS2Kit.Core.Games;

namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// One save of a card, as listed. <see cref="Title"/> comes from its <c>icon.sys</c>; <see cref="Code"/> from the folder name
/// (two letters, then <c>SLUS-20312</c>): only for showing, it may be of another region or a sister game.
/// A damaged save can be neither exported nor replaced, and it makes the whole card read-only.
/// </summary>
public sealed record McSave(string Folder, string? Title, GameCode? Code, int SizeKb, DateTimeOffset? Modified,
    int FileCount, bool Damaged, bool HasFolders);

/// <summary>One file of a save, with its raw entry fields (dates as in <see cref="McDate"/>).</summary>
internal sealed record McFile(string Name, ushort Mode, ulong Created, ulong Modified, uint Attributes, byte[] Data);

/// <summary>The whole content of a save: what goes into a <c>.psu</c> and what is put on a card.</summary>
internal sealed record McSaveData(string Folder, ushort Mode, ulong Created, ulong Modified, uint Attributes,
    IReadOnlyList<McFile> Files)
{
    /// <summary>Every field and every byte, in order.</summary>
    public bool SameAs(McSaveData other)
    {
        if (Folder != other.Folder || Mode != other.Mode || Created != other.Created || Modified != other.Modified
            || Attributes != other.Attributes || Files.Count != other.Files.Count) return false;
        for (int i = 0; i < Files.Count; i++)
        {
            McFile a = Files[i], b = other.Files[i];
            if (a.Name != b.Name || a.Mode != b.Mode || a.Created != b.Created || a.Modified != b.Modified
                || a.Attributes != b.Attributes || !a.Data.AsSpan().SequenceEqual(b.Data)) return false;
        }
        return true;
    }

    /// <summary>Total bytes of the files.</summary>
    public long DataBytes => Files.Sum(f => (long)f.Data.Length);
}
