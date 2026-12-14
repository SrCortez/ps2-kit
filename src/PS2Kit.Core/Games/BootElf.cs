using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Games;

/// <summary>The program a PS2 disc starts with, read only to tell whether a cheat was made for it.</summary>
public sealed class BootElf(byte[] data)
{
    public const int MaxBytes = 32 * 1024 * 1024;

    /// <summary>The number PCSX2 uses to tell disc editions apart: every 32-bit word, XORed.</summary>
    public uint Crc { get; } = Compute(data);

    /// <summary>Null when it cannot be known (split game, PS1, unreadable image). Never throws, except for cancellation.</summary>
    public static BootElf? Of(InstalledGame game, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (game.Storage is not (GameStorage.IsoCd or GameStorage.IsoDvd)) return null;
        try
        {
            var stream = GameSource.OpenIso(game.Path);
            Iso9660Reader iso;
            try { iso = Iso9660Reader.Open(stream); }
            catch { stream.Dispose(); throw; }
            using (iso)
            {
                if (iso.ReadRootFile("SYSTEM.CNF", Iso9660Reader.MaxSystemCnfBytes) is not { } cnf) return null;
                if (SystemCnf.ParseBoot2Path(Encoding.Latin1.GetString(cnf)) is not { } path) return null;
                ct.ThrowIfCancellationRequested();
                return iso.ReadFileByPath(path, MaxBytes) is { } elf ? new BootElf(elf) : null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidIsoException or InvalidZsoException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Does the program have, at that address, the instruction this hook code (<c>9AAAAAAA VVVVVVVV</c>) looks for? Null when
    /// the address is outside what the boot program loads: many games load the rest later, so that says nothing.
    /// </summary>
    public bool? HasHook(string code)
    {
        var digits = code.Replace(" ", "");
        if (digits.Length != 16 || !TryHex(digits[..8], out var address) || !TryHex(digits[8..], out var wanted)) return null;
        return WordAt(address & 0x01FFFFFC) is { } word ? word == wanted : null;
    }

    private static bool TryHex(string text, out uint value) =>
        uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);

    /// <summary>The 32-bit word the program puts at that memory address; null when it loads nothing there.</summary>
    internal uint? WordAt(uint address)
    {
        if (data.Length < 52 || !data.AsSpan(0, 4).SequenceEqual("\u007fELF"u8)) return null;
        long table = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(28));
        int size = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(42));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(44));
        if (size < 32) return null;
        for (var i = 0; i < count; i++)
        {
            var at = table + (long)i * size;
            if (at + 32 > data.Length) return null;
            var entry = data.AsSpan((int)at, 32);
            if (BinaryPrimitives.ReadUInt32LittleEndian(entry) != 1) continue; // only what is loaded into memory
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
            long start = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            long length = BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]);
            if (address < start || address + 4L > start + length) continue;
            var where = offset + (address - start);
            return where + 4 <= data.Length ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)where)) : null;
        }
        return null;
    }

    private static uint Compute(ReadOnlySpan<byte> elf)
    {
        uint crc = 0;
        for (; elf.Length >= 4; elf = elf[4..]) crc ^= BinaryPrimitives.ReadUInt32LittleEndian(elf);
        return crc;
    }
}
