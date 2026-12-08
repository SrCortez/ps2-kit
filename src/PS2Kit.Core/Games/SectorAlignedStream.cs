namespace PS2Kit.Core.Games;

/// <summary>The disc in a reader could not be read; the message already says what to do.</summary>
public sealed class DiscReadException(string drive, Exception? inner)
    : IOException($"Não consegui ler o disco do leitor {drive}. Limpe o disco e tente de novo, ou use uma ISO.", inner);

/// <summary>
/// Read-only view over a stream that only accepts reads of whole sectors at sector offsets (a CD/DVD volume):
/// any range the caller asks for is turned into aligned whole-sector reads of the inner stream.
/// </summary>
internal sealed class SectorAlignedStream : Stream
{
    private const int MaxChunkSectors = 256; // 512 KiB per inner read

    private readonly Stream _inner;
    private readonly long _length;
    private readonly int _sectorSize;
    private readonly byte[] _chunk;
    private readonly string _drive;
    private long _position;

    /// <param name="drive">The reader letter (like <c>E:</c>) used in the message when the disc cannot be read.</param>
    public SectorAlignedStream(Stream inner, long length, int sectorSize = 2048, string drive = "")
    {
        _drive = drive;
        _inner = inner;
        _length = length;
        _sectorSize = sectorSize;
        _chunk = new byte[MaxChunkSectors * sectorSize];
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => _position = value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : value;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (buffer.Length == 0 || _position >= _length) return 0;
        var want = (int)Math.Min(buffer.Length, _length - _position);
        var firstSector = _position / _sectorSize;
        var inSector = (int)(_position - firstSector * _sectorSize);
        var sectors = (int)Math.Min(MaxChunkSectors, ((long)inSector + want + _sectorSize - 1) / _sectorSize);

        var wanted = sectors * _sectorSize;
        var got = 0;
        try
        {
            _inner.Seek(firstSector * _sectorSize, SeekOrigin.Begin);
            while (got < wanted)
            {
                var n = _inner.Read(_chunk, got, wanted - got);
                if (n <= 0) break;
                got += n;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new DiscReadException(_drive, e);
        }
        // Less than what was asked, and not because the disc ended: a read error, never a silent truncation.
        var needed = (int)Math.Min(wanted, ((_length - firstSector * _sectorSize) + _sectorSize - 1) / _sectorSize * _sectorSize);
        if (got < inSector + want && got < needed) throw new DiscReadException(_drive, null);
        var available = Math.Max(0, got - inSector);
        var copy = Math.Min(want, available);
        _chunk.AsSpan(inSector, copy).CopyTo(buffer);
        _position += copy;
        return copy;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => _length + offset,
        };
        if (target < 0) throw new IOException("Posição inválida no disco.");
        _position = target;
        return _position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _inner.Dispose();
        base.Dispose(disposing);
    }
}
