namespace PS2Kit.Core.Ps1;

/// <summary>
/// An empty, formatted PS1 memory card image (128 KiB), built from the public card layout: frames of 128 bytes,
/// the first block holding the "MC" header, 15 free directory frames, the reserve frames and a copy of the header
/// in frame 63. Each written frame ends with the XOR of its first 127 bytes.
/// </summary>
public static class BlankVmc
{
    public const int Size = 128 * 1024;
    private const int Frame = 128;
    private const int ChecksumOffset = Frame - 1;

    public static byte[] Create()
    {
        var card = new byte[Size];

        var header = card.AsSpan(0, Frame);
        header[0] = 0x4D; // 'M'
        header[1] = 0x43; // 'C'
        Seal(header);

        for (var i = 1; i <= 15; i++)
        {
            var dir = card.AsSpan(i * Frame, Frame);
            dir[0] = 0xA0;                 // free block
            dir[8] = 0xFF; dir[9] = 0xFF;  // no next block
            Seal(dir);
        }

        for (var i = 16; i <= 35; i++)
        {
            var reserve = card.AsSpan(i * Frame, Frame);
            reserve[..4].Fill(0xFF);       // no broken sector
            reserve[8] = 0xFF; reserve[9] = 0xFF;
            Seal(reserve);
        }

        header.CopyTo(card.AsSpan(63 * Frame, Frame));
        return card;
    }

    private static void Seal(Span<byte> frame)
    {
        byte x = 0;
        foreach (var b in frame[..ChecksumOffset]) x ^= b;
        frame[ChecksumOffset] = x;
    }
}
