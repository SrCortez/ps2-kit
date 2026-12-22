namespace PS2Kit.Core.Formatting;

/// <summary>
/// The mark of a hard disk in the classic PS2 format (APA, read by HDLoader, uLaunchELF and the OPL in "HDD" mode). Windows
/// shows such a disk as empty, without partitions, even full of games and saves: every goal of the formatting looks for
/// the mark only to stop before erasing. Pure: reads bytes, opens nothing.
/// </summary>
public static class ApaHeader
{
    /// <summary>
    /// ps2sdk, libapa (<c>apa_header</c>): the first partition starts at sector 0 with a 4-byte checksum and then the
    /// magic <c>APA_MAGIC</c> = 0x00415041, that is 'A', 'P', 'A' and a zero byte, from byte 4.
    /// </summary>
    public static bool IsIn(ReadOnlySpan<byte> firstSector) =>
        firstSector.Length >= 8 && firstSector[4] == (byte)'A' && firstSector[5] == (byte)'P' && firstSector[6] == (byte)'A' && firstSector[7] == 0;

    /// <summary>The bytes the mark covers: the first sector of the smallest kind, whatever the disk reports.</summary>
    public const int MarkedBytes = 512;

    /// <summary>
    /// What the person allows to erase: the SHA-256 of the first <see cref="MarkedBytes"/> bytes, in upper case hexadecimal
    /// (64 characters). Two disks in the classic format practically never share it, even with the same identity.
    /// </summary>
    /// <exception cref="ArgumentException">Fewer than <see cref="MarkedBytes"/> bytes.</exception>
    public static string Mark(ReadOnlySpan<byte> start)
    {
        if (start.Length < MarkedBytes) throw new ArgumentException(Texts.ApaHeader_Mark, nameof(start));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(start[..MarkedBytes]));
    }

    /// <summary>The form of <see cref="Mark"/>: 64 characters 0-9 and A-F, nothing else.</summary>
    public static bool IsMark(string? text) =>
        text is { Length: 64 } && text.All(c => c is (>= '0' and <= '9') or (>= 'A' and <= 'F'));
}
