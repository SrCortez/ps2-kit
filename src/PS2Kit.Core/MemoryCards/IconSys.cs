using System.Buffers.Binary;
using System.Text;

namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// The title of a save, from its <c>icon.sys</c>: <c>PS2D</c> at 0, the line break (in bytes) at 6, the title at 192
/// (68 bytes, Shift-JIS, ends at a zero). Wide letters become plain ones and the two lines are joined with a space.
/// </summary>
internal static class IconSys
{
    private const int TitleOffset = 192, TitleBytes = 68, MinLength = 964;

    public static string? Title(ReadOnlySpan<byte> file)
    {
        if (file.Length < MinLength || !file[..4].SequenceEqual("PS2D"u8)) return null;
        var raw = file.Slice(TitleOffset, TitleBytes);
        var end = raw.IndexOf((byte)0);
        if (end >= 0) raw = raw[..end];
        int lineBreak = BinaryPrimitives.ReadUInt16LittleEndian(file[6..]);
        try
        {
            var sjis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
            var text = lineBreak > 0 && lineBreak < raw.Length
                ? Clean(sjis.GetString(raw[..lineBreak])) + " " + Clean(sjis.GetString(raw[lineBreak..]))
                : Clean(sjis.GetString(raw));
            text = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            return text.Length == 0 ? null : text;
        }
        catch (Exception e) when (e is ArgumentException or DecoderFallbackException)
        {
            return null;
        }
    }

    private static string Clean(string s)
    {
        var normal = s.Normalize(NormalizationForm.FormKC);
        return new string(normal.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
    }
}
