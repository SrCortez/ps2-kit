namespace PS2Kit.Core.Capacity;

/// <summary>
/// An <see cref="UncachedReadStream"/> that can be read from any position: keeps one aligned window read straight from
/// the device and serves the caller from it. For readers that seek (a ZSO) and still must not be answered from memory.
/// </summary>
internal sealed class UncachedSeekStream(string path) : Stream
{
    private const int Alignment = 4096;
    private readonly UncachedReadStream _file = new(path);
    private readonly byte[] _window = new byte[TestPattern.BlockBytes];
    private long _windowStart = -1;
    private int _windowBytes;
    private long _position;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _file.Length;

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
        if (buffer.IsEmpty || _position >= Length) return 0;
        if (_windowStart < 0 || _position < _windowStart || _position >= _windowStart + _windowBytes) Fill();
        int at = (int)(_position - _windowStart);
        int n = Math.Min(buffer.Length, _windowBytes - at);
        if (n <= 0) return 0;
        _window.AsSpan(at, n).CopyTo(buffer);
        _position += n;
        return n;
    }

    private void Fill()
    {
        _windowStart = _position / Alignment * Alignment;
        _windowBytes = 0;
        _file.Position = _windowStart;
        // One read gives the whole block or what is left of the file; a short read that is not the end comes again.
        while (_windowBytes < _window.Length && _file.Position % Alignment == 0)
        {
            int got = _file.Read(_window.AsSpan(_windowBytes));
            if (got == 0) break;
            _windowBytes += got;
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => Length + offset,
        };
        return _position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _file.Dispose();
        base.Dispose(disposing);
    }
}
