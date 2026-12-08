using System.Globalization;
using System.Text;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ul;

/// <summary>
/// One 64-byte record of <c>ul.cfg</c> (OPL <c>include/supportbase.h</c>):
/// name[32] (no NUL required) · "ul." · startup[12] · parts (byte 47) · media (48) · 4 zeros · 0x08 (53) · 10 zeros.
/// </summary>
public sealed record UlEntry
{
    public const int RecordSize = 64;
    public const int NameMax = 32;

    public string Name { get; }
    public GameCode Code { get; }
    public byte Parts { get; }
    public DiscMedia Media { get; }

    public UlEntry(string name, GameCode code, byte parts, DiscMedia media)
        : this(name, code, parts, media, strictAscii: true) { }

    // strictAscii=false is only for reading records written by other tools (Latin-1 names).
    private UlEntry(string name, GameCode code, byte parts, DiscMedia media, bool strictAscii)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length > NameMax || (strictAscii && !IsAscii(name)))
            throw new ArgumentException($"O nome para o ul.cfg precisa ser ASCII e ter no máximo {NameMax} caracteres: \"{name}\".", nameof(name));
        if ((code.Value ?? "").Length is 0 or > 12 || !IsAscii(code.Value!))
            throw new ArgumentException("Código de jogo inválido para o ul.cfg.", nameof(code));
        Name = name;
        Code = code;
        Parts = parts;
        Media = media;
    }

    private static string CString(ReadOnlySpan<byte> field)
    {
        int nul = field.IndexOf((byte)0);
        if (nul >= 0) field = field[..nul];
        return Encoding.Latin1.GetString(field);
    }

    private static bool IsAscii(string s) => s.All(c => c <= 0x7F);

    public byte[] ToBytes()
    {
        var b = new byte[RecordSize];
        Encoding.Latin1.GetBytes(Name, 0, Name.Length, b, 0);
        Encoding.ASCII.GetBytes("ul.", 0, 3, b, 32);
        Encoding.ASCII.GetBytes(Code.Value, 0, Code.Value.Length, b, 35);
        b[47] = Parts;
        b[48] = (byte)Media;
        b[53] = 0x08;
        return b;
    }

    public static UlEntry FromBytes(ReadOnlySpan<byte> b)
    {
        if (b.Length < RecordSize) throw new ArgumentException("Registro do ul.cfg menor que 64 bytes.", nameof(b));
        // Latin-1 is lossless byte for byte (ASCII would turn bytes above 0x7F into a question mark).
        var name = CString(b[..32]);
        var code = CString(b.Slice(35, 12));
        // The code becomes part of file names (parts, ART): only a canonical game code is accepted.
        if (!GameCode.TryParse(code, out var parsed) || parsed.Value != code)
            throw new ArgumentException("Código de jogo inválido no registro do ul.cfg.", nameof(b));
        return new UlEntry(name, parsed, b[47], (DiscMedia)b[48], strictAscii: false);
    }

    /// <summary>File name of a part (zero-based): <c>ul.%08X.&lt;code&gt;.%02x</c>.</summary>
    public string PartFileName(int part) =>
        string.Create(CultureInfo.InvariantCulture, $"ul.{UsbaCrc32.Compute(Name):X8}.{Code.Value}.{part:x2}");
}
