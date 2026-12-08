using System.Buffers.Binary;

namespace PS2Kit.Core.Zso;

/// <summary>
/// Read-only, seekable view of the ISO inside a .zso file. The header and the first and last index entries are
/// checked on open; the rest of the index is read lazily in windows (a DVD index is 8-17 MB, and inspecting a game
/// only needs the first sectors), each window validated when it is loaded. The last decoded block is cached.
/// </summary>
public sealed class ZsoReadStream : Stream
{
    private const uint RawFlag = 0x80000000u;
    private const uint PosMask = 0x7FFFFFFFu;

    private readonly Stream _file;
    private readonly bool _leaveOpen;
    private const int WindowEntries = 4096;
    private readonly long _blocks;
    private readonly long _fileLen;
    private uint[] _window = [];
    private long _windowStart = -1;
    private readonly int _align;
    private readonly long _total;
    private readonly byte[] _cache = new byte[ZsoFormat.BlockSize];
    private readonly byte[] _comp = new byte[ZsoFormat.BlockSize];
    private long _cachedBlock = -1;
    private long _position;

    public ZsoReadStream(Stream file, bool leaveOpen)
    {
        _file = file;
        _leaveOpen = leaveOpen;
        try
        {
            if (!file.CanRead || !file.CanSeek) throw new ArgumentException("O arquivo precisa permitir leitura e busca.", nameof(file));

            long fileLen = file.Length;
            Span<byte> h = stackalloc byte[ZsoFormat.HeaderSize];
            file.Position = 0;
            if (file.ReadAtLeast(h, h.Length, throwOnEndOfStream: false) < h.Length || !h[..4].SequenceEqual(ZsoFormat.Magic))
                throw new InvalidZsoException();

            if (BinaryPrimitives.ReadUInt32LittleEndian(h[4..]) != ZsoFormat.HeaderSize)
                throw new InvalidZsoException("Este arquivo .zso tem um cabeçalho que o OPL não lê. Use a ISO original ou comprima de novo com o PS2 Kit.");
            if (BinaryPrimitives.ReadUInt32LittleEndian(h[16..]) != ZsoFormat.BlockSize)
                throw new InvalidZsoException("Este arquivo .zso foi comprimido com blocos que o OPL não lê (só blocos de 2048 bytes funcionam). Use a ISO original ou comprima de novo com o PS2 Kit.");

            ulong total = BinaryPrimitives.ReadUInt64LittleEndian(h[8..]);
            _align = h[21];
            if (total % ZsoFormat.BlockSize != 0 || _align > 11) throw new InvalidZsoException();

            ulong blocks = total / ZsoFormat.BlockSize;
            ulong indexBytes = (blocks + 1) * 4;
            if (indexBytes > (ulong)Math.Max(0, fileLen - ZsoFormat.HeaderSize)) throw new InvalidZsoException();
            _total = (long)total;

            _blocks = (long)blocks;
            _fileLen = fileLen;
            long dataStart = ZsoFormat.HeaderSize + (long)indexBytes;
            // Cheap checks on open: the first block starts after the index and the end of the data is inside the file.
            if (EntryPos(0) < dataStart || EntryPos(_blocks) > fileLen) throw new InvalidZsoException();
        }
        catch (Exception ex)
        {
            if (!leaveOpen) file.Dispose();
            if (ex is EndOfStreamException) throw new InvalidZsoException();
            throw;
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _total;

    public override long Position
    {
        get => _position;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _position = value;
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _total + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        if (target < 0) throw new IOException("Posição antes do início do arquivo.");
        _position = target;
        return target;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int done = 0;
        while (done < buffer.Length && _position < _total)
        {
            long block = _position / ZsoFormat.BlockSize;
            LoadBlock(block);
            int inBlock = (int)(_position % ZsoFormat.BlockSize);
            int n = Math.Min(ZsoFormat.BlockSize - inBlock, buffer.Length - done);
            n = (int)Math.Min(n, _total - _position);
            _cache.AsSpan(inBlock, n).CopyTo(buffer[done..]);
            done += n;
            _position += n;
        }
        return done;
    }

    private void LoadBlock(long block)
    {
        if (block == _cachedBlock) return;
        EnsureWindow(block);
        uint e = _window[block - _windowStart];
        long start = (long)(e & PosMask) << _align;
        long end = (long)(_window[block + 1 - _windowStart] & PosMask) << _align;
        long span = end - start;
        bool raw = (e & RawFlag) != 0;
        if (span < 1 || (raw && span < ZsoFormat.BlockSize)) throw new InvalidZsoException();

        _cachedBlock = -1;
        _file.Position = start;
        if (raw)
        {
            if (_file.ReadAtLeast(_cache, ZsoFormat.BlockSize, throwOnEndOfStream: false) < ZsoFormat.BlockSize)
                throw new InvalidZsoException();
        }
        else
        {
            int len = (int)Math.Min(span, ZsoFormat.BlockSize);
            if (_file.ReadAtLeast(_comp.AsSpan(0, len), len, throwOnEndOfStream: false) < len
                || !Lz4Block.TryDecompress(_comp.AsSpan(0, len), _cache, out _))
                throw new InvalidZsoException();
        }
        _cachedBlock = block;
    }

    /// <summary>Position (already shifted by align) of one index entry, read straight from the file.</summary>
    private long EntryPos(long entry)
    {
        Span<byte> b = stackalloc byte[4];
        _file.Position = ZsoFormat.HeaderSize + entry * 4;
        if (_file.ReadAtLeast(b, 4, throwOnEndOfStream: false) < 4) throw new InvalidZsoException();
        return (long)(BinaryPrimitives.ReadUInt32LittleEndian(b) & PosMask) << _align;
    }

    /// <summary>Makes sure the index window holds entries <paramref name="block"/> and block + 1, validated.</summary>
    private void EnsureWindow(long block)
    {
        if (_windowStart >= 0 && block >= _windowStart && block + 1 < _windowStart + _window.Length) return;

        long start = block / WindowEntries * WindowEntries;
        long count = Math.Min(WindowEntries + 1, _blocks + 1 - start); // one entry of overlap with the next window
        var raw = new byte[count * 4];
        _file.Position = ZsoFormat.HeaderSize + start * 4;
        if (_file.ReadAtLeast(raw, raw.Length, throwOnEndOfStream: false) < raw.Length) throw new InvalidZsoException();

        var w = new uint[count];
        long prev = -1;
        for (int i = 0; i < w.Length; i++)
        {
            w[i] = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(i * 4));
            long p = (long)(w[i] & PosMask) << _align;
            if (p <= prev || p > _fileLen) throw new InvalidZsoException();
            prev = p;
        }
        _window = w;
        _windowStart = start;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_leaveOpen) _file.Dispose();
        base.Dispose(disposing);
    }
}
