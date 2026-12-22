using System.IO.Compression;
using PS2Kit.Core.Packages;

namespace PS2Kit.Core.Snes;

/// <summary>
/// One Super Nintendo cartridge image of the person's computer. <c>RomBytes</c> and <c>Crc32</c> are of the image without the
/// 512 bytes of a copier (<c>CopierHeader</c>); <c>EntryInZip</c> is the name of the image inside a <c>.zip</c> (only its last
/// part, never used as a path). <c>Problem</c> says, in words the person can act on, why it cannot be written; then the other
/// fields may be empty.
/// </summary>
public sealed record SnesRomInfo(string Path, string FileName, long RomBytes, string? HeaderTitle, uint Crc32, bool CopierHeader,
    string? EntryInZip, string? Problem)
{
    /// <summary>The size of the image as it goes to the stick unchanged: with the copier header, when it has one.</summary>
    public long FileBytes => RomBytes + (CopierHeader ? SnesRom.CopierBytes : 0);

    /// <summary>The extension of the image itself (the one inside the zip for a <c>.zip</c>), in lower case.</summary>
    public string RomExtension => System.IO.Path.GetExtension(EntryInZip ?? FileName).ToLowerInvariant();
}

/// <summary>
/// Reads Super Nintendo images: <c>.sfc</c>, <c>.smc</c>, <c>.fig</c>, <c>.swc</c>, <c>.bin</c> and a <c>.zip</c> with one of them.
/// Never writes, never extracts to disk. Everything read is untrusted: sizes are checked before reading and a zip entry is read
/// only up to the limit, whatever it says about itself.
/// </summary>
public static class SnesRom
{
    public static readonly string[] Extensions = [".sfc", ".smc", ".fig", ".swc", ".bin", ".zip"];

    /// <summary>The images themselves (what a zip may hold).</summary>
    private static readonly string[] RomExtensions = [".sfc", ".smc", ".fig", ".swc", ".bin"];

    /// <summary>The largest image accepted, without copier header. The biggest cartridges have 6 MB; hacks go a little over.</summary>
    public const long MaxRomBytes = 16L * 1024 * 1024;

    /// <summary>The smallest image: one bank of 32 KiB.</summary>
    public const long MinRomBytes = 32 * 1024;

    public const int CopierBytes = 512;

    /// <summary>A zip with more entries than this is not a cartridge package.</summary>
    private const int MaxZipEntries = 1000;

    public static string TooBigText => Texts.SnesRom_TooBig;
    public static string TooSmallText => Texts.SnesRom_TooSmall;
    public static string ZipNoRomText => Texts.SnesRom_ZipNoRom;
    public static string ZipManyRomsText => Texts.SnesRom_ZipManyRoms;
    public static string BadZipText => Texts.SnesRom_BadZip;
    public static string UnreadableText => Texts.SnesRom_Unreadable;
    public static string ChangedText => Texts.SnesRom_Changed;

    /// <summary>True for the extensions this reader knows (case ignored).</summary>
    public static bool IsKnown(string path) =>
        Extensions.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    /// <summary>
    /// The images of a folder and, with <paramref name="subfolders"/>, of the folders inside it (a folder that cannot be read is
    /// skipped). Ordered by the path inside the folder. A <c>.bin</c> that cannot be a cartridge (a CD image) is left out.
    /// With <paramref name="cache"/>, an image already known and unchanged is not opened again. Cancelling throws.
    /// </summary>
    public static IReadOnlyList<SnesRomInfo> Scan(string folder, bool subfolders = false, CancellationToken ct = default,
        SnesRomCache? cache = null)
    {
        List<string> files;
        try
        {
            files = !Directory.Exists(folder) ? [] : Directory.EnumerateFiles(folder, "*", new EnumerationOptions
            {
                RecurseSubdirectories = subfolders, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive,
            }).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
        var list = new List<SnesRomInfo>();
        foreach (var file in files.Where(IsKnown).OrderBy(f => System.IO.Path.GetRelativePath(folder, f), StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var rom = cache?.Get(file) ?? Read(file);
            // A .bin is also a CD image (PS1, PS2): one too big for a cartridge is simply not one.
            if (rom.Problem == TooBigText && rom.RomExtension == ".bin") continue;
            list.Add(rom);
        }
        cache?.Save();
        return list;
    }

    public static SnesRomInfo Read(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        try
        {
            if (System.IO.Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return ReadZip(path, name);
            var length = new FileInfo(path).Length;
            if (length > MaxRomBytes + CopierBytes) return Fail(path, name, null, TooBigText);
            return Parse(path, name, null, File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail(path, name, null, UnreadableText);
        }
    }

    /// <summary>The image as it goes to the stick, unchanged (copier header included). Throws <see cref="IOException"/> when it changed since <see cref="Read"/>.</summary>
    public static byte[] LoadFile(SnesRomInfo rom)
    {
        if (rom.Problem is not null) throw new InvalidOperationException(rom.Problem);
        byte[] bytes;
        if (rom.EntryInZip is null)
        {
            if (new FileInfo(rom.Path).Length != rom.FileBytes) throw new IOException(ChangedText);
            bytes = File.ReadAllBytes(rom.Path);
        }
        else
        {
            try
            {
                using var zip = ZipFile.OpenRead(rom.Path);
                var entry = OnlyRom(zip) ?? throw new IOException(ChangedText);
                bytes = ReadBounded(entry) ?? throw new IOException(ChangedText);
            }
            catch (InvalidDataException) { throw new IOException(BadZipText); }
        }
        if (bytes.LongLength != rom.FileBytes || Crc32.Compute(bytes.AsSpan(rom.CopierHeader ? CopierBytes : 0)) != rom.Crc32)
            throw new IOException(ChangedText);
        return bytes;
    }

    /// <summary>The image without the copier header (what a patch applies to), checked like <see cref="LoadFile"/>.</summary>
    public static byte[] LoadRom(SnesRomInfo rom)
    {
        var bytes = LoadFile(rom);
        return rom.CopierHeader ? bytes[CopierBytes..] : bytes;
    }

    private static SnesRomInfo ReadZip(string path, string name)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.Entries.Count > MaxZipEntries) return Fail(path, name, null, ZipNoRomText);
            var roms = zip.Entries.Where(e => e.Name.Length > 0 && RomExtensions.Contains(System.IO.Path.GetExtension(e.Name).ToLowerInvariant())).ToList();
            if (roms.Count == 0) return Fail(path, name, null, ZipNoRomText);
            if (roms.Count > 1) return Fail(path, name, null, ZipManyRomsText);
            var entry = roms[0];
            var inside = LastName(entry.FullName);
            if (entry.Length > MaxRomBytes + CopierBytes) return Fail(path, name, inside, TooBigText);
            var bytes = ReadBounded(entry);
            return bytes is null ? Fail(path, name, inside, TooBigText) : Parse(path, name, inside, bytes);
        }
        catch (InvalidDataException) { return Fail(path, name, null, BadZipText); }
        catch (NotSupportedException) { return Fail(path, name, null, BadZipText); }
    }

    /// <summary>The only image of the zip, or null when it now holds none or more than one.</summary>
    private static ZipArchiveEntry? OnlyRom(ZipArchive zip)
    {
        if (zip.Entries.Count > MaxZipEntries) return null;
        var roms = zip.Entries.Where(e => e.Name.Length > 0 && RomExtensions.Contains(System.IO.Path.GetExtension(e.Name).ToLowerInvariant())).ToList();
        return roms.Count == 1 ? roms[0] : null;
    }

    /// <summary>The name after the last slash of a zip path: <c>pasta/../x.sfc</c> gives <c>x.sfc</c>.</summary>
    private static string LastName(string fullName)
    {
        var n = fullName.Replace('\\', '/');
        return n[(n.LastIndexOf('/') + 1)..];
    }

    /// <summary>The bytes of the entry, or null when they pass the limit (the size the zip declares is not trusted).</summary>
    private static byte[]? ReadBounded(ZipArchiveEntry entry)
    {
        const long limit = MaxRomBytes + CopierBytes;
        using var s = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int got;
        while ((got = s.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + got > limit) return null;
            buffer.Write(chunk, 0, got);
        }
        return buffer.ToArray();
    }

    private static SnesRomInfo Parse(string path, string name, string? entry, byte[] file)
    {
        var copier = file.Length % 1024 == CopierBytes;
        var rom = copier ? file.AsSpan(CopierBytes) : file.AsSpan();
        if (rom.Length < MinRomBytes) return Fail(path, name, entry, TooSmallText);
        if (rom.Length > MaxRomBytes) return Fail(path, name, entry, TooBigText);
        return new SnesRomInfo(path, name, rom.Length, Title(rom), Crc32.Compute(rom), copier, entry, null);
    }

    private static SnesRomInfo Fail(string path, string name, string? entry, string problem) =>
        new(path, name, 0, null, 0, false, entry, problem);

    /// <summary>
    /// The title of the internal header: LoROM (0x7FC0), HiROM (0xFFC0) or ExHiROM (0x40FFC0), whichever looks right: the
    /// checksum and its complement adding to 0xFFFF, a readable title and a map byte of that kind. Null when no title is readable.
    /// </summary>
    internal static string? Title(ReadOnlySpan<byte> rom)
    {
        string? best = null;
        var bestScore = -1;
        foreach (var (at, hi) in new[] { (0x7FC0, false), (0xFFC0, true), (0x40FFC0, true) })
        {
            if (rom.Length < at + 0x20) continue;
            var header = rom.Slice(at, 0x20);
            var score = 0;
            var complement = header[0x1C] | header[0x1D] << 8;
            var checksum = header[0x1E] | header[0x1F] << 8;
            if ((complement ^ checksum) == 0xFFFF) score += 4;
            var title = Readable(header[..21]);
            if (title is not null) score += 2;
            var map = header[0x15] & 0x0F;
            if ((header[0x15] & 0xE0) == 0x20 && (hi ? map is 1 or 5 : map is 0 or 2 or 3)) score += 1;
            if (score > bestScore)
            {
                bestScore = score;
                best = title;
            }
        }
        return best;
    }

    /// <summary>The title when every byte is printable ASCII, without the spaces at the end; null otherwise or when blank.</summary>
    private static string? Readable(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
            if (b is < 0x20 or > 0x7E) return null;
        var text = System.Text.Encoding.ASCII.GetString(bytes).TrimEnd();
        return text.Trim().Length == 0 ? null : text.Trim();
    }
}
