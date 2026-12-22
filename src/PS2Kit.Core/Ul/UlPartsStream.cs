namespace PS2Kit.Core.Ul;

/// <summary>
/// The parts of a game read as one disc image, in order. Read-only and seekable; each file is opened on demand, one at
/// a time. The sizes are the ones given in <see cref="UlPart.Length"/>: a part that got shorter since then is an
/// <see cref="IOException"/>, never silent zeros.
/// </summary>
public sealed class UlPartsStream : Stream
{
    private const int FileBuffer = 1024 * 1024;

    private readonly IReadOnlyList<UlPart> _parts;
    private readonly long[] _starts;
    private readonly long _length;
    private long _position;
    private int _openIndex = -1;
    private FileStream? _open;
    private bool _disposed;

    public UlPartsStream(IReadOnlyList<UlPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _parts = parts;
        _starts = new long[parts.Count];
        long at = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            _starts[i] = at;
            at += parts[i].Length;
        }
        _length = at;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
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
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        return _position;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (!Prepare(buffer.Length, out var file, out var want)) return 0;
        int got = 0;
        while (got < want)
        {
            int n = file.Read(buffer.Slice(got, want - got));
            if (n == 0) throw ChangedPart();
            got += n;
        }
        _position += got;
        return got;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ReadCoreAsync(buffer, cancellationToken);

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadCoreAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private async ValueTask<int> ReadCoreAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (!Prepare(buffer.Length, out var file, out var want)) return 0;
        int got = 0;
        while (got < want)
        {
            int n = await file.ReadAsync(buffer.Slice(got, want - got), ct).ConfigureAwait(false);
            if (n == 0) throw ChangedPart();
            got += n;
        }
        _position += got;
        return got;
    }

    /// <summary>Opens the part under the position and says how much of the request it holds; false at the end.</summary>
    private bool Prepare(int requested, out FileStream file, out int want)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        file = null!;
        want = 0;
        if (requested == 0 || _position >= _length) return false;
        int i = PartAt(_position);
        if (_openIndex != i)
        {
            _open?.Dispose();
            _open = null;
            _openIndex = -1;
            _open = new FileStream(_parts[i].Path, FileMode.Open, FileAccess.Read, FileShare.Read, FileBuffer,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            _openIndex = i;
        }
        file = _open!;
        long inPart = _position - _starts[i];
        if (file.Position != inPart) file.Position = inPart;
        want = (int)Math.Min(requested, _parts[i].Length - inPart);
        return true;
    }

    private int PartAt(long position)
    {
        // Last part whose start is at or before the position (parts of 0 bytes are skipped by the search).
        int lo = 0, hi = _starts.Length - 1, found = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_starts[mid] <= position) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        while (found < _parts.Count - 1 && _parts[found].Length == 0) found++;
        return found;
    }

    private static IOException ChangedPart() =>
        new(Texts.UlPartsStream_ChangedPart);

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        if (disposing)
        {
            _open?.Dispose();
            _open = null;
        }
        base.Dispose(disposing);
    }
}
