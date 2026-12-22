using PS2Kit.Core.Packages;

namespace PS2Kit.Core.Snes;

/// <summary>Whether a patch can be applied to an image; <c>Problem</c> says why not, in words the person can act on.</summary>
public sealed record PatchCheck(bool Ok, string? Problem);

/// <summary>A patch file that cannot be used (damaged, of another kind, too big): the message says what to do.</summary>
public sealed class RomPatchException(string message) : IOException(message);

/// <summary>
/// Translation patches the person already has, in the two short public formats: IPS (records, run-length records, optional
/// truncation) and BPS (actions with relative offsets and the CRC32 of source, target and patch). Applied in memory to the
/// image without copier header; the image of the computer is never changed. Every offset and length is checked against the
/// limits before it is used: a patch is untrusted input.
/// </summary>
public static class RomPatch
{
    public const long MaxPatchBytes = 16L * 1024 * 1024;
    public static long MaxOutputBytes => SnesRom.MaxRomBytes;

    private static ReadOnlySpan<byte> IpsMagic => "PATCH"u8;
    private static ReadOnlySpan<byte> IpsEnd => "EOF"u8;
    private static ReadOnlySpan<byte> BpsMagic => "BPS1"u8;

    public static string OtherVersionText => Texts.RomPatch_OtherVersion;
    public static string DamagedText => Texts.RomPatch_Damaged;
    public static string UnknownKindText => Texts.RomPatch_UnknownKind;
    public static string TooBigText => Texts.RomPatch_TooBig;

    /// <summary>True for <c>.ips</c> and <c>.bps</c>.</summary>
    public static bool IsKnown(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".ips" or ".bps";

    /// <summary>
    /// Whether the patch fits the image: a BPS says which image it was made for (size and CRC32) and that is compared; an IPS
    /// cannot say it, so it is only tried on a copy in memory.
    /// </summary>
    public static PatchCheck Check(string patchPath, SnesRomInfo rom)
    {
        try
        {
            var patch = ReadPatch(patchPath);
            if (patch.AsSpan().StartsWith(BpsMagic))
            {
                var header = BpsHeader(patch);
                if (header.SourceSize != rom.RomBytes || header.SourceCrc != rom.Crc32) return new(false, OtherVersionText);
            }
            Apply(SnesRom.LoadRom(rom), patch);
            return new(true, null);
        }
        catch (RomPatchException e) { return new(false, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(false, Texts.SnesRom_Unreadable); }
    }

    /// <summary>The patched image (without copier header), made from <paramref name="rom"/> read again and checked.</summary>
    public static byte[] ApplyTo(SnesRomInfo rom, string patchPath)
    {
        var output = Apply(SnesRom.LoadRom(rom), ReadPatch(patchPath));
        if (output.LongLength < SnesRom.MinRomBytes) throw new RomPatchException(DamagedText);
        return output;
    }

    /// <summary>Reads <paramref name="rom"/> (without copier header) and <paramref name="patch"/> to their ends and writes the result to <paramref name="output"/>.</summary>
    public static void Apply(Stream rom, Stream patch, Stream output)
    {
        var result = Apply(ReadBounded(rom, MaxOutputBytes), ReadBounded(patch, MaxPatchBytes));
        output.Write(result);
    }

    internal static byte[] Apply(byte[] rom, byte[] patch)
    {
        if (patch.AsSpan().StartsWith(BpsMagic)) return ApplyBps(rom, patch);
        if (patch.AsSpan().StartsWith(IpsMagic)) return ApplyIps(rom, patch);
        throw new RomPatchException(UnknownKindText);
    }

    private static byte[] ReadPatch(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException(Texts.SnesSaves_Missing, path);
        if (info.Length > MaxPatchBytes) throw new RomPatchException(TooBigText);
        return File.ReadAllBytes(path);
    }

    private static byte[] ReadBounded(Stream s, long max)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int got;
        while ((got = s.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + got > max) throw new RomPatchException(TooBigText);
            buffer.Write(chunk, 0, got);
        }
        return buffer.ToArray();
    }

    // ---- IPS

    private static byte[] ApplyIps(byte[] rom, byte[] patch)
    {
        var output = new byte[rom.Length];
        rom.CopyTo(output, 0);
        var length = (long)rom.Length;
        var pos = IpsMagic.Length;
        while (true)
        {
            if (pos + 3 > patch.Length) throw new RomPatchException(DamagedText);
            if (patch.AsSpan(pos, 3).SequenceEqual(IpsEnd))
            {
                pos += 3;
                if (patch.Length - pos == 3)
                {
                    // The truncation extension: the size of the result.
                    var cut = patch[pos] << 16 | patch[pos + 1] << 8 | patch[pos + 2];
                    if (cut < length) length = cut;
                }
                else if (patch.Length != pos) throw new RomPatchException(DamagedText);
                break;
            }
            if (pos + 5 > patch.Length) throw new RomPatchException(DamagedText);
            var offset = patch[pos] << 16 | patch[pos + 1] << 8 | patch[pos + 2];
            var size = patch[pos + 3] << 8 | patch[pos + 4];
            pos += 5;
            if (size == 0)
            {
                if (pos + 3 > patch.Length) throw new RomPatchException(DamagedText);
                var count = patch[pos] << 8 | patch[pos + 1];
                var value = patch[pos + 2];
                pos += 3;
                Grow(ref output, ref length, (long)offset + count);
                output.AsSpan(offset, count).Fill(value);
            }
            else
            {
                if (pos + size > patch.Length) throw new RomPatchException(DamagedText);
                Grow(ref output, ref length, (long)offset + size);
                patch.AsSpan(pos, size).CopyTo(output.AsSpan(offset));
                pos += size;
            }
        }
        return length == output.Length ? output : output[..(int)length];
    }

    /// <summary>Makes room up to <paramref name="end"/> (zero-filled), within <see cref="MaxOutputBytes"/>.</summary>
    private static void Grow(ref byte[] output, ref long length, long end)
    {
        if (end > MaxOutputBytes) throw new RomPatchException(TooBigText);
        if (end <= output.Length)
        {
            if (end > length) length = end;
            return;
        }
        Array.Resize(ref output, (int)end);
        length = end;
    }

    // ---- BPS

    private readonly record struct Bps(long SourceSize, long TargetSize, int ActionsAt, uint SourceCrc, uint TargetCrc);

    private static Bps BpsHeader(byte[] patch)
    {
        if (patch.Length < BpsMagic.Length + 3 + 12) throw new RomPatchException(DamagedText);
        var end = patch.Length - 12;
        var patchCrc = BitConverter.ToUInt32(patch, patch.Length - 4);
        if (Crc32.Compute(patch.AsSpan(0, patch.Length - 4)) != patchCrc) throw new RomPatchException(DamagedText);
        var pos = BpsMagic.Length;
        var source = Number(patch, ref pos, end);
        var target = Number(patch, ref pos, end);
        var metadata = Number(patch, ref pos, end);
        if (metadata > end - pos) throw new RomPatchException(DamagedText);
        pos += (int)metadata;
        if (target > MaxOutputBytes) throw new RomPatchException(TooBigText);
        if (source > MaxOutputBytes) throw new RomPatchException(OtherVersionText);
        return new Bps(source, target, pos, BitConverter.ToUInt32(patch, end), BitConverter.ToUInt32(patch, end + 4));
    }

    private static byte[] ApplyBps(byte[] source, byte[] patch)
    {
        var h = BpsHeader(patch);
        if (h.SourceSize != source.Length || Crc32.Compute(source) != h.SourceCrc) throw new RomPatchException(OtherVersionText);
        var end = patch.Length - 12;
        var target = new byte[h.TargetSize];
        long output = 0, sourceRel = 0, targetRel = 0;
        var pos = h.ActionsAt;
        while (pos < end)
        {
            var data = Number(patch, ref pos, end);
            var command = (int)(data & 3);
            var length = (data >> 2) + 1;
            if (length > target.Length - output) throw new RomPatchException(DamagedText);
            switch (command)
            {
                case 0:   // SourceRead
                    if (output + length > source.Length) throw new RomPatchException(DamagedText);
                    source.AsSpan((int)output, (int)length).CopyTo(target.AsSpan((int)output));
                    break;
                case 1:   // TargetRead
                    if (length > end - pos) throw new RomPatchException(DamagedText);
                    patch.AsSpan(pos, (int)length).CopyTo(target.AsSpan((int)output));
                    pos += (int)length;
                    break;
                case 2:   // SourceCopy
                {
                    sourceRel += Signed(Number(patch, ref pos, end));
                    if (sourceRel < 0 || sourceRel + length > source.Length) throw new RomPatchException(DamagedText);
                    source.AsSpan((int)sourceRel, (int)length).CopyTo(target.AsSpan((int)output));
                    sourceRel += length;
                    break;
                }
                default:  // TargetCopy: may overlap what it writes, so byte by byte
                {
                    targetRel += Signed(Number(patch, ref pos, end));
                    if (targetRel < 0 || targetRel >= output) throw new RomPatchException(DamagedText);
                    for (var i = 0L; i < length; i++) target[output + i] = target[targetRel++];
                    break;
                }
            }
            output += length;
        }
        if (output != target.Length || Crc32.Compute(target) != h.TargetCrc) throw new RomPatchException(DamagedText);
        return target;
    }

    private static long Signed(long data) => (data & 1) != 0 ? -(data >> 1) : data >> 1;

    /// <summary>The variable-length number of BPS, refused when it runs past <paramref name="end"/> or grows beyond reason.</summary>
    private static long Number(byte[] patch, ref int pos, int end)
    {
        long data = 0, shift = 1;
        while (true)
        {
            if (pos >= end) throw new RomPatchException(DamagedText);
            var x = patch[pos++];
            data += (x & 0x7F) * shift;
            if ((x & 0x80) != 0) break;
            if (shift > 1L << 48) throw new RomPatchException(DamagedText);
            shift <<= 7;
            data += shift;
        }
        if (data < 0 || data > 1L << 40) throw new RomPatchException(DamagedText);
        return data;
    }
}
