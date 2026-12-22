using System.Buffers.Binary;
using System.Text;

namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// One 512-byte directory entry of a PS2 memory card (also the entry format inside a <c>.psu</c>). Only the fields of the
/// design are kept; writing clears the other bytes. Dates stay raw (see <see cref="McDate"/>).
/// </summary>
internal sealed record McEntry(ushort Mode, uint Length, ulong Created, uint Cluster, uint DirEntry, ulong Modified,
    uint Attributes, string Name)
{
    public const int Size = 512;
    public const ushort FolderMode = 0x8427, FileMode = 0x8497, Exists = 0x8000, IsFileBit = 0x0010, IsFolderBit = 0x0020;
    private const int NameOffset = 64, NameBytes = 32, MaxNameLength = 31;

    public bool IsAlive => (Mode & Exists) != 0;
    public bool IsFile => IsAlive && (Mode & IsFileBit) != 0 && (Mode & IsFolderBit) == 0;
    public bool IsFolder => IsAlive && (Mode & IsFolderBit) != 0 && (Mode & IsFileBit) == 0;

    public static McEntry Read(ReadOnlySpan<byte> entry)
    {
        var raw = entry.Slice(NameOffset, NameBytes);
        var end = raw.IndexOf((byte)0);
        if (end < 0) end = NameBytes;
        return new McEntry(
            BinaryPrimitives.ReadUInt16LittleEndian(entry),
            BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]),
            BinaryPrimitives.ReadUInt64LittleEndian(entry[8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]),
            BinaryPrimitives.ReadUInt32LittleEndian(entry[20..]),
            BinaryPrimitives.ReadUInt64LittleEndian(entry[24..]),
            BinaryPrimitives.ReadUInt32LittleEndian(entry[32..]),
            Encoding.Latin1.GetString(raw[..end]));
    }

    public void Write(Span<byte> entry)
    {
        entry[..Size].Clear();
        BinaryPrimitives.WriteUInt16LittleEndian(entry, Mode);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], Length);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], Created);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[16..], Cluster);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[20..], DirEntry);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[24..], Modified);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[32..], Attributes);
        var name = Encoding.Latin1.GetBytes(Name);
        name.AsSpan(0, Math.Min(name.Length, NameBytes)).CopyTo(entry[NameOffset..]);
    }

    /// <summary>
    /// A name the program puts on a card: 1 to 31 visible ASCII characters, none of <c>/ \ ? * :</c>, not <c>.</c> or <c>..</c>.
    /// Space counts as not visible (decisão da sessão, 17/12/2026: the design says "ASCII visíveis").
    /// </summary>
    public static bool IsSafeName(string name) =>
        name.Length is >= 1 and <= MaxNameLength
        && name is not ("." or "..")
        && name.All(c => c is > ' ' and <= '~' && c is not ('/' or '\\' or '?' or '*' or ':'));
}
