using System.IO.Compression;
using System.Text;

namespace PS2Kit.Core.Tests.Snes;

/// <summary>
/// Made-up Super Nintendo cartridges, built byte by byte in the test: an internal header with a title and the checksum pair,
/// the rest a pattern. No real game is used anywhere.
/// </summary>
internal static class SnesTestRoms
{
    /// <summary>A LoROM image (header at 0x7FC0) of <paramref name="size"/> bytes.</summary>
    public static byte[] LoRom(string title, int size = 32 * 1024, byte fill = 0x11) => Build(title, size, 0x7FC0, 0x20, fill);

    /// <summary>A HiROM image (header at 0xFFC0) of <paramref name="size"/> bytes.</summary>
    public static byte[] HiRom(string title, int size = 64 * 1024, byte fill = 0x22) => Build(title, size, 0xFFC0, 0x21, fill);

    /// <summary>The same image with the 512 bytes of a copier in front.</summary>
    public static byte[] WithCopierHeader(byte[] rom) => [.. new byte[512], .. rom];

    private static byte[] Build(string title, int size, int at, byte map, byte fill)
    {
        var rom = new byte[size];
        for (var i = 0; i < size; i++) rom[i] = (byte)(fill + i * 7);
        var name = Encoding.ASCII.GetBytes(title.PadRight(21));
        Array.Copy(name, 0, rom, at, 21);
        rom[at + 0x15] = map;
        // checksum pair: complement + checksum = 0xFFFF
        const ushort checksum = 0x1234;
        const ushort complement = 0xFFFF ^ checksum;
        rom[at + 0x1C] = complement & 0xFF;
        rom[at + 0x1D] = complement >> 8;
        rom[at + 0x1E] = checksum & 0xFF;
        rom[at + 0x1F] = checksum >> 8;
        return rom;
    }

    public static string Write(string folder, string name, byte[] bytes)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static string Zip(string folder, string name, params (string Entry, byte[] Bytes)[] entries)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, bytes) in entries)
        {
            using var s = zip.CreateEntry(entry).Open();
            s.Write(bytes);
        }
        return path;
    }
}
