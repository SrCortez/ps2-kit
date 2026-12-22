using System.Buffers.Binary;
using System.IO.Compression;

namespace PS2Kit.Core.Cso;

/// <summary>
/// Read-only, seekable view of the ISO inside a .cso (versions 0 and 1). Same contract as <c>ZsoReadStream</c>: the header
/// and the first and last index entries are checked on open, the index is read in windows of 4096 entries (each one
/// checked when loaded) and the last block is kept. A compressed block must inflate to exactly its size: the reader
/// never asks the inflater for more than that plus one byte, which is what stops a block that grows without end.
/// </summary>
public sealed class CsoReadStream : Stream
{
    private const uint RawFlag = 0x80000000u;
    private const uint PosMask = 0x7FFFFFFFu;
    private const int WindowEntries = 4096;

    private readonly Stream _file;
    private readonly bool _leaveOpen;
    private readonly long _fileLen;
    private readonly long _total;
    private readonly int _block;
    private readonly int _shift;
    private readonly long _blocks;
    private uint[] _window = [];
    private long _windowStart = -1;
    private readonly byte[] _cache;
    private byte[] _comp = [];
    private long _cachedBlock = -1;
    private long _position;

    public CsoReadStream(Stream file, bool leaveOpen)
    {
        _file = file;
        _leaveOpen = leaveOpen;
        try
        {
            if (!file.CanRead || !file.CanSeek) throw new ArgumentException(Texts.CsoReadStream_CsoReadStream, nameof(file));
            _fileLen = file.Length;
            Span<byte> h = stackalloc byte[CsoFormat.HeaderSize];
            file.Position = 0;
            if (file.ReadAtLeast(h, h.Length, throwOnEndOfStream: false) < h.Length || !h[..4].SequenceEqual(CsoFormat.Magic))
                throw new InvalidCsoException();

            // The header size field (offset 4) is not reliable in versions 0 and 1 (README_CSO.md): it is ignored.
            if (h[20] > 1) throw new InvalidCsoException(InvalidCsoException.UnsupportedText);
            uint block = BinaryPrimitives.ReadUInt32LittleEndian(h[16..]);
            if (block == 0) throw new InvalidCsoException();   // no block size at all: not a real .cso
            if (block < CsoFormat.MinBlock || block > CsoFormat.MaxBlock || (block & (block - 1)) != 0)
                throw new InvalidCsoException(InvalidCsoException.UnsupportedText);

            ulong total = BinaryPrimitives.ReadUInt64LittleEndian(h[8..]);
            if (total == 0 || total % 2048 != 0 || total > CsoFormat.MaxIsoBytes) throw new InvalidCsoException();
            _shift = h[21];
            if (_shift > 31) throw new InvalidCsoException();

            _block = (int)block;
            _total = (long)total;
            _blocks = (_total + _block - 1) / _block;
            long indexBytes = checked((_blocks + 1) * 4);
            if (indexBytes > _fileLen - CsoFormat.HeaderSize) throw new InvalidCsoException();
            long dataStart = CsoFormat.HeaderSize + indexBytes;
            if (EntryPos(0) < dataStart || EntryPos(_blocks) > _fileLen) throw new InvalidCsoException();
            _cache = new byte[_block];
        }
        catch (Exception ex)
        {
            if (!leaveOpen) file.Dispose();
            if (ex is EndOfStreamException or OverflowException) throw new InvalidCsoException();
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
        if (target < 0) throw new IOException(Texts.CsoReadStream_Seek);
        _position = target;
        return target;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int done = 0;
        while (done < buffer.Length && _position < _total)
        {
            long block = _position / _block;
            int size = LoadBlock(block);
            int inBlock = (int)(_position - block * _block);
            int n = Math.Min(size - inBlock, buffer.Length - done);
            _cache.AsSpan(inBlock, n).CopyTo(buffer[done..]);
            done += n;
            _position += n;
        }
        return done;
    }

    /// <summary>Decodes block <paramref name="block"/> into the cache and returns its size (the last one may be shorter).</summary>
    private int LoadBlock(long block)
    {
        int expected = (int)Math.Min(_block, _total - block * _block);
        if (block == _cachedBlock) return expected;
        EnsureWindow(block);
        uint e = _window[block - _windowStart];
        long start = Pos(e);
        long span = Pos(_window[block + 1 - _windowStart]) - start;
        bool raw = (e & RawFlag) != 0;

        _cachedBlock = -1;
        if (raw)
        {
            if (span < expected) throw new InvalidCsoException();
            _file.Position = start;
            if (_file.ReadAtLeast(_cache.AsSpan(0, expected), expected, throwOnEndOfStream: false) < expected)
                throw new InvalidCsoException();
        }
        else
        {
            // A compressed block bigger than the block plus padding is a broken index: refused before anything is read.
            if (span < 1 || span > _block + CsoFormat.MaxPadding) throw new InvalidCsoException();
            int len = (int)span;
            if (_comp.Length < len) _comp = new byte[_block + CsoFormat.MaxPadding];
            _file.Position = start;
            if (_file.ReadAtLeast(_comp.AsSpan(0, len), len, throwOnEndOfStream: false) < len) throw new InvalidCsoException();
            try
            {
                using var inflate = new DeflateStream(new MemoryStream(_comp, 0, len, writable: false), CompressionMode.Decompress);
                if (inflate.ReadAtLeast(_cache.AsSpan(0, expected), expected, throwOnEndOfStream: false) < expected)
                    throw new InvalidCsoException();
                Span<byte> one = stackalloc byte[1];
                if (inflate.Read(one) != 0) throw new InvalidCsoException();
            }
            catch (InvalidDataException) { throw new InvalidCsoException(); }
        }
        _cachedBlock = block;
        return expected;
    }

    private long Pos(uint entry) => (long)(entry & PosMask) << _shift;

    /// <summary>Position of one index entry, read straight from the file.</summary>
    private long EntryPos(long entry)
    {
        Span<byte> b = stackalloc byte[4];
        _file.Position = CsoFormat.HeaderSize + entry * 4;
        if (_file.ReadAtLeast(b, 4, throwOnEndOfStream: false) < 4) throw new InvalidCsoException();
        return Pos(BinaryPrimitives.ReadUInt32LittleEndian(b));
    }

    /// <summary>Makes sure the index window holds entries <paramref name="block"/> and block + 1, checked.</summary>
    private void EnsureWindow(long block)
    {
        if (_windowStart >= 0 && block >= _windowStart && block + 1 < _windowStart + _window.Length) return;

        long start = block / WindowEntries * WindowEntries;
        long count = Math.Min(WindowEntries + 1, _blocks + 1 - start); // one entry of overlap with the next window
        var raw = new byte[count * 4];
        _file.Position = CsoFormat.HeaderSize + start * 4;
        if (_file.ReadAtLeast(raw, raw.Length, throwOnEndOfStream: false) < raw.Length) throw new InvalidCsoException();

        var w = new uint[count];
        long prev = -1;
        for (int i = 0; i < w.Length; i++)
        {
            w[i] = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(i * 4));
            long p = Pos(w[i]);
            if (p <= prev || p > _fileLen) throw new InvalidCsoException();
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
