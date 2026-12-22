namespace PS2Kit.Core.Packages;

/// <summary>
/// Read-only, seekable view over an entry that can only be read forward. The first bytes stay in memory; going back further opens
/// the entry again and reads forward to the place. A read from the first to the last byte in one opening is checked against the
/// size and the CRC of the package. It never reads more than one byte past the declared length (a package that grows without
/// end is refused), and it only implements the synchronous <see cref="Read(Span{byte})"/>: the asynchronous path of the LZMA
/// reader of SharpCompress has known faults, so <see cref="ReadAsync(Memory{byte}, CancellationToken)"/> calls the synchronous one.
/// </summary>
public sealed class PackageIsoStream : Stream
{
    public const int HeadBytes = 4 * 1024 * 1024;

    private const int SkipChunk = 64 * 1024;
    private const long CancelCheckBytes = 1024 * 1024;

    private readonly Func<Stream> _open;
    private readonly long _length;
    private readonly uint? _crc;
    private readonly IDisposable? _owner;
    private readonly CancellationToken _ct;
    private readonly byte[] _head;
    private int _headFilled;
    private Stream? _entry;
    private long _entryPos;
    private Crc32 _running;
    private long _position;
    private byte[]? _skip;
    private bool _disposed;

    /// <param name="open">Opens the entry from its first byte; called again when the reading has to go back.</param>
    /// <param name="length">Size of the entry announced by the package.</param>
    /// <param name="crc">CRC-32 announced by the package; null when it gives none.</param>
    /// <param name="owner">Disposed with the stream (the open package).</param>
    /// <param name="ct">Checked at each read and every megabyte while skipping forward.</param>
    public PackageIsoStream(Func<Stream> open, long length, uint? crc, IDisposable? owner, CancellationToken ct = default,
        int headBytes = HeadBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfNegative(headBytes);
        _open = open;
        _length = length;
        _crc = crc;
        _owner = owner;
        _ct = ct;
        _head = new byte[(int)Math.Min(headBytes, length)];
    }

    /// <summary>How many times the entry was opened (tests: going back inside the head must not open it again).</summary>
    internal int Openings { get; private set; }

    public override bool CanRead => !_disposed;
    public override bool CanSeek => !_disposed;
    public override bool CanWrite => false;
    public override long Length => _length;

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
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        if (target < 0) throw new IOException(Texts.PackageIsoStream_Seek);
        _position = target;
        return target;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ct.ThrowIfCancellationRequested();
        if (buffer.Length == 0 || _position >= _length) return 0;
        int want = (int)Math.Min(buffer.Length, _length - _position);

        if (_position < _headFilled)
        {
            int n = (int)Math.Min(want, _headFilled - _position);
            _head.AsSpan((int)_position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        if (_entry is null || _entryPos > _position) Reopen();
        while (_entryPos < _position)
        {
            _skip ??= new byte[SkipChunk];
            int n = ReadEntry(_skip.AsSpan(0, (int)Math.Min(_skip.Length, _position - _entryPos)));
            // Checked about every megabyte: skipping to the end of a DVD inside a .7z can take minutes.
            if (_entryPos / CancelCheckBytes != (_entryPos - n) / CancelCheckBytes) _ct.ThrowIfCancellationRequested();
        }

        int got = ReadEntry(buffer[..want]);
        _position += got;
        return got;
    }

    /// <summary>
    /// Reads at least one byte of the entry (fewer than asked is fine), feeds the CRC and the head, and checks size and CRC as
    /// soon as the last byte was read, before those bytes are given to anyone.
    /// </summary>
    private int ReadEntry(Span<byte> into)
    {
        int n = _entry!.Read(into);
        if (n <= 0) throw PackageException.Of(PackageProblem.Damaged);   // shorter than the package said
        var got = into[..n];
        _running.Append(got);
        KeepHead(got);
        _entryPos += n;
        if (_entryPos == _length) CheckEnd();
        return n;
    }

    /// <summary>Copies the first bytes to the head; bytes already there (a new opening) must be the same ones.</summary>
    private void KeepHead(ReadOnlySpan<byte> got)
    {
        if (_entryPos >= _head.Length) return;
        int start = (int)_entryPos;
        int n = Math.Min(got.Length, _head.Length - start);
        int known = Math.Max(0, Math.Min(_headFilled - start, n));
        if (!got[..known].SequenceEqual(_head.AsSpan(start, known))) throw PackageException.Of(PackageProblem.Damaged);
        got.Slice(known, n - known).CopyTo(_head.AsSpan(start + known));
        _headFilled = Math.Max(_headFilled, start + n);
    }

    private void CheckEnd()
    {
        Span<byte> one = stackalloc byte[1];
        if (_entry!.Read(one) != 0) throw PackageException.Of(PackageProblem.Damaged);   // longer than the package said
        if (_crc is { } expected && _running.Value != expected) throw PackageException.Of(PackageProblem.Damaged);
    }

    private void Reopen()
    {
        _entry?.Dispose();
        _entry = null;
        _entry = _open();
        _entryPos = 0;
        _running = new Crc32();
        Openings++;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Read(buffer.Span));
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Read(buffer.AsSpan(offset, count)));
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            try { _entry?.Dispose(); }
            finally { _owner?.Dispose(); }
        }
        base.Dispose(disposing);
    }
}
