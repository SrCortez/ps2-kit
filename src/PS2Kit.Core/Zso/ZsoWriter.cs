using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace PS2Kit.Core.Zso;

public sealed record ZsoWriteResult(long IsoBytes, long FileBytes, string IsoMd5);

/// <summary>Writes an ISO as a ZSO (LZ4 blocks of 2048 bytes) to a seekable, empty output stream.</summary>
public static class ZsoWriter
{
    private const int BatchBlocks = 256;
    private const int B = ZsoFormat.BlockSize;

    public static Task<ZsoWriteResult> WriteAsync(
        Stream iso, Stream output, long maxFileBytes, IProgress<long>? progress, CancellationToken ct) =>
        WriteAsync(iso, output, maxFileBytes, progress, ct, null);

    /// <param name="forceAlign">Test seam: use this align instead of the one computed from the ISO size.</param>
    internal static async Task<ZsoWriteResult> WriteAsync(
        Stream iso, Stream output, long maxFileBytes, IProgress<long>? progress, CancellationToken ct, int? forceAlign)
    {
        long total = iso.Length;
        if (total % B != 0)
            throw new InvalidDataException("A ISO tem um tamanho que não é múltiplo de 2048 bytes; ela pode estar cortada. Use outra cópia do jogo.");
        ct.ThrowIfCancellationRequested();

        long blocks = total / B;
        int align = forceAlign ?? ZsoFormat.AlignFor(total);
        long unit = 1L << align;
        long dataStart = RoundUp(ZsoFormat.HeaderSize + 4 * (blocks + 1), unit);
        if (RoundUp(dataStart, B) > maxFileBytes) throw new ZsoTooLargeException();

        var index = new uint[blocks + 1];
        long pos = dataStart;

        // Reserve header + index (and the alignment gap before the first block) with zeros.
        output.SetLength(0);
        output.Position = 0;
        await WriteZerosAsync(output, dataStart, ct).ConfigureAwait(false);

        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var pool = ArrayPool<byte>.Shared;
        byte[] src = pool.Rent(BatchBlocks * B);
        byte[] comp = pool.Rent(BatchBlocks * B);
        var sizes = new int[BatchBlocks];
        long done = 0;
        try
        {
            iso.Position = 0;
            while (done < total)
            {
                ct.ThrowIfCancellationRequested();
                int n = (int)Math.Min(BatchBlocks, (total - done) / B);
                await iso.ReadExactlyAsync(src.AsMemory(0, n * B), ct).ConfigureAwait(false);
                md5.AppendData(src, 0, n * B);

                await Task.Run(() => Parallel.For(0, n, new ParallelOptions { CancellationToken = ct }, i =>
                    sizes[i] = CompressBlock(src.AsSpan(i * B, B), comp.AsSpan(i * B, B - 1), unit)), ct).ConfigureAwait(false);

                for (int i = 0; i < n; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    bool raw = sizes[i] == 0;
                    int size = raw ? B : sizes[i];
                    if (RoundUp(RoundUp(pos, unit) + size, B) > maxFileBytes) throw new ZsoTooLargeException();

                    long aligned = RoundUp(pos, unit);
                    if (aligned > pos) await WriteZerosAsync(output, aligned - pos, ct).ConfigureAwait(false);
                    pos = aligned;
                    index[done / B + i] = (uint)(pos >> align) | (raw ? 0x80000000u : 0u);

                    var data = raw ? src.AsMemory(i * B, B) : comp.AsMemory(i * B, size);
                    await output.WriteAsync(data, ct).ConfigureAwait(false);
                    pos += size;
                }
                done += (long)n * B;
                progress?.Report(done);
            }
        }
        finally
        {
            pool.Return(src);
            pool.Return(comp);
        }

        // End of data: aligned so the final index entry is exact, then padding to a multiple of 2048.
        long endData = RoundUp(pos, unit);
        long fileLen = RoundUp(endData, B);
        if (fileLen > maxFileBytes) throw new ZsoTooLargeException();
        await WriteZerosAsync(output, fileLen - pos, ct).ConfigureAwait(false);
        index[blocks] = (uint)(endData >> align);

        var head = new byte[ZsoFormat.HeaderSize + index.Length * 4];
        ZsoFormat.Magic.CopyTo(head);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), ZsoFormat.HeaderSize);
        BinaryPrimitives.WriteUInt64LittleEndian(head.AsSpan(8), (ulong)total);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(16), B);
        head[20] = 1;
        head[21] = (byte)align;
        for (int i = 0; i < index.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(ZsoFormat.HeaderSize + i * 4), index[i]);
        output.Position = 0;
        await output.WriteAsync(head, ct).ConfigureAwait(false);
        output.Position = fileLen;
        await output.FlushAsync(ct).ConfigureAwait(false);

        return new ZsoWriteResult(total, fileLen, Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant());
    }

    /// <summary>Compressed size, or 0 when the block must be stored raw.</summary>
    private static int CompressBlock(ReadOnlySpan<byte> block, Span<byte> dest, long unit)
    {
        int size = Lz4Block.Compress(block, dest);
        if (size <= 0 || RoundUp(size, unit) >= B) return 0;

        Span<byte> check = stackalloc byte[B];
        if (!Lz4Block.TryDecompress(dest[..size], check, out int consumed) || consumed != size || !check.SequenceEqual(block))
            return 0;
        return size;
    }

    private static long RoundUp(long v, long unit) => (v + unit - 1) / unit * unit;

    private static async Task WriteZerosAsync(Stream s, long count, CancellationToken ct)
    {
        if (count <= 0) return;
        var zeros = new byte[(int)Math.Min(count, 64 * 1024)];
        while (count > 0)
        {
            int n = (int)Math.Min(count, zeros.Length);
            await s.WriteAsync(zeros.AsMemory(0, n), ct).ConfigureAwait(false);
            count -= n;
        }
    }
}
