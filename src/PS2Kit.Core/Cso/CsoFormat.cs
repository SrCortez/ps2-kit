namespace PS2Kit.Core.Cso;

/// <summary>
/// Constants of the CSO container, versions 0 and 1 (maxcso's README_CSO.md; only the format was read, no code copied):
/// 24-byte header, u32 index (31-bit position shifted left, high bit = block stored without compression), raw deflate blocks.
/// </summary>
public static class CsoFormat
{
    public const int HeaderSize = 24;
    public const int MinBlock = 2048, MaxBlock = 1024 * 1024;

    /// <summary>Padding accepted after a compressed block; more than this is a damaged index.</summary>
    public const int MaxPadding = 64 * 1024;

    /// <summary>Largest ISO accepted inside a .cso: a dual-layer DVD has about 8.5 GB.</summary>
    public const long MaxIsoBytes = 9_000_000_000;

    public static ReadOnlySpan<byte> Magic => "CISO"u8;
}

/// <summary>The .cso file is damaged, is not a PS2 image, or uses a kind of compression the program does not read.</summary>
public sealed class InvalidCsoException(string message) : Exception(message)
{
    public static string DamagedText => Texts.CsoFormat_DamagedText;

    public static string UnsupportedText => Texts.CsoFormat_UnsupportedText;

    public InvalidCsoException() : this(DamagedText) { }
}
