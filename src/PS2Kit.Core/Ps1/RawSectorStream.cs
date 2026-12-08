namespace PS2Kit.Core.Ps1;

/// <summary>
/// Read-only, seekable view of the 2048-byte user data of 2352-byte raw CD sectors.
/// The user data starts at byte 24 of a sector in mode 2 and at byte 16 in mode 1 (mode is byte 15).
/// </summary>
public sealed class RawSectorStream : Stream
{
    private const int RawSize = 2352;
    private const int UserSize = 2048;
    private const int ModeOffset = 15;

    private readonly Stream _raw;
    private readonly long _offset;
    private readonly bool _leaveOpen;
    private readonly long _sectorCount;
    private readonly byte[] _sector = new byte[RawSize];
    private long _cachedSector = -1;
    private long _position;

    /// <param name="raw">Seekable stream holding the raw sectors.</param>
    /// <param name="offset">Where the first raw sector starts in <paramref name="raw"/>.</param>
    /// <param name="length">Number of bytes of raw sectors from <paramref name="offset"/>; a partial last sector is ignored.</param>
    /// <param name="leaveOpen">Keep <paramref name="raw"/> open on dispose.</param>
    public RawSectorStream(Stream raw, long offset, long length, bool leaveOpen)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (!raw.CanSeek || !raw.CanRead) throw new ArgumentException("The raw stream must be readable and seekable.", nameof(raw));
        _raw = raw;
        _offset = offset;
        _leaveOpen = leaveOpen;
        _sectorCount = length / RawSize;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _sectorCount * UserSize;

    public override long Position
    {
        get => _position;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _position = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int total = 0;
        while (total < buffer.Length && _position < Length)
        {
            long index = _position / UserSize;
            int within = (int)(_position % UserSize);
            int dataStart = LoadSector(index);
            int n = Math.Min(buffer.Length - total, UserSize - within);
            _sector.AsSpan(dataStart + within, n).CopyTo(buffer[total..]);
            total += n;
            _position += n;
        }
        return total;
    }

    /// <summary>Loads a raw sector into the cache and returns where its user data starts.</summary>
    private int LoadSector(long index)
    {
        if (_cachedSector != index)
        {
            _cachedSector = -1;
            _raw.Position = _offset + index * RawSize;
            _raw.ReadExactly(_sector);
            _cachedSector = index;
        }
        return _sector[ModeOffset] switch
        {
            1 => 16,
            2 => 24,
            _ => throw new InvalidDataException("O arquivo não é uma imagem com setores de 2352 bytes."),
        };
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        Position = target;
        return _position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_leaveOpen) _raw.Dispose();
        base.Dispose(disposing);
    }
}
