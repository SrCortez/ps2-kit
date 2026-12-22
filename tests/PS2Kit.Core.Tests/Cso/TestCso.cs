using System.Buffers.Binary;
using System.IO.Compression;

namespace PS2Kit.Core.Tests.Cso;

/// <summary>Writes .cso files for tests (format of maxcso's README_CSO.md: header, u32 index, raw deflate blocks).</summary>
internal static class TestCso
{
    /// <param name="rawBlocks">Says which blocks stay without compression; null: every block is compressed.</param>
    public static byte[] Make(byte[] iso, int blockSize = 2048, int shift = 0, byte version = 1, Func<int, bool>? rawBlocks = null,
        uint headerSize = 24)
    {
        int blocks = (iso.Length + blockSize - 1) / blockSize;
        int unit = 1 << shift;
        long Align(long p) => (p + unit - 1) / unit * unit;

        var data = new MemoryStream();
        var entries = new uint[blocks + 1];
        long dataStart = Align(24 + 4L * (blocks + 1));
        long pos = dataStart;
        for (int i = 0; i < blocks; i++)
        {
            int len = Math.Min(blockSize, iso.Length - i * blockSize);
            var chunk = iso.AsSpan(i * blockSize, len).ToArray();
            bool raw = rawBlocks?.Invoke(i) == true;
            var bytes = raw ? chunk : Deflate(chunk);
            entries[i] = (uint)(pos >> shift) | (raw ? 0x80000000u : 0);
            data.Write(bytes);
            long end = Align(pos + bytes.Length);
            data.Write(new byte[end - pos - bytes.Length]);
            pos = end;
        }
        entries[blocks] = (uint)(pos >> shift);

        var file = new byte[pos];
        "CISO"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), headerSize);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(8), (ulong)iso.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), (uint)blockSize);
        file[20] = version;
        file[21] = (byte)shift;
        for (int i = 0; i < entries.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(24 + i * 4), entries[i]);
        data.ToArray().CopyTo(file, dataStart);
        return file;
    }

    public static byte[] Deflate(byte[] data)
    {
        var ms = new MemoryStream();
        using (var d = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) d.Write(data);
        return ms.ToArray();
    }

    /// <summary>Bytes that look like a disc: sector numbers and a pattern, so a misplaced block shows.</summary>
    public static byte[] Iso(int sectors, int seed = 1)
    {
        var iso = new byte[sectors * 2048];
        var rnd = new Random(seed);
        for (int s = 0; s < sectors; s++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(iso.AsSpan(s * 2048), s);
            // half random (does not compress), half repeated (compresses)
            rnd.NextBytes(iso.AsSpan(s * 2048 + 4, 1020));
        }
        return iso;
    }
}
