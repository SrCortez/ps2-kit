using PS2Kit.Core.Capacity;

namespace PS2Kit.Core.Tests.Capacity;

/// <summary>What a counterfeit does with data past its real capacity.</summary>
public enum BeyondEnd { Wrap, Drop, Stale }

/// <summary>
/// A pretend drive in memory: files are laid one after the other on a medium that announces <paramref name="announced"/>
/// bytes but really has <paramref name="real"/>. Nothing here touches a disk.
/// </summary>
internal sealed class FakeTestStore(long announced, long real, BeyondEnd beyondEnd = BeyondEnd.Wrap) : ITestStore
{
    private readonly byte[] _medium = new byte[real];
    private readonly Dictionary<string, (long Start, long Length)> _files = [];
    private long _used;
    private long? _total;

    public bool HasUserFiles { get; set; }
    public int Creates { get; private set; }
    public int Reads { get; private set; }
    public int Deletes { get; private set; }
    public int FileCount => _files.Count;

    /// <summary>The drive was pulled out: asking for the free space fails.</summary>
    public bool Gone { get; set; }

    /// <summary>The medium silently keeps its old content.</summary>
    public bool IgnoreWrites { get; set; }

    /// <summary>Called with the absolute position before each write/read; may throw.</summary>
    public Action<long>? OnWrite { get; set; }
    public Action<long>? OnRead { get; set; }
    public Action<string>? OnOpen { get; set; }
    public Action? OnFlush { get; set; }
    public Action? OnDelete { get; set; }

    /// <summary>Thrown by the cleanup at the end (not by the one at the start).</summary>
    public Exception? DeleteError { get; set; }

    public long TotalBytes { get => _total ?? announced; set => _total = value; }
    public uint? VolumeSerial { get; set; } = 0x1234ABCD;
    public long FreeBytes => Gone ? throw new DriveNotFoundException() : announced - _used;

    public Stream Create(string name)
    {
        Creates++;
        _files.Add(name, (_used, 0));
        return new FakeStream(this, name, _used);
    }

    public Stream OpenUncached(string name)
    {
        OnOpen?.Invoke(name);
        return new FakeStream(this, name, _files[name].Start);
    }

    public void DeleteAll()
    {
        Deletes++;
        OnDelete?.Invoke();
        if (Gone) throw new DriveNotFoundException("sumiu");
        if (DeleteError is not null && Deletes > 1) throw DeleteError;
        _files.Clear();
        _used = 0;
    }

    public void Corrupt(long position) => _medium[position] ^= 1;

    private void Write(long at, ReadOnlySpan<byte> data)
    {
        OnWrite?.Invoke(at);
        if (!IgnoreWrites && (at < real || beyondEnd == BeyondEnd.Wrap))
            data.CopyTo(_medium.AsSpan((int)(at % real)));
        _used = Math.Max(_used, at + data.Length);
    }

    private void Read(long at, Span<byte> data)
    {
        Reads++;
        OnRead?.Invoke(at);
        if (at < real || beyondEnd == BeyondEnd.Wrap)
            _medium.AsSpan((int)(at % real), data.Length).CopyTo(data);
        else if (beyondEnd == BeyondEnd.Drop) data.Clear();
        // BeyondEnd.Stale: the caller's buffer keeps what the previous read left in it.
    }

    private sealed class FakeStream(FakeTestStore store, string name, long start) : Stream
    {
        public override long Position { get; set; }
        public override long Length => store._files[name].Length;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override void Flush() => store.OnFlush?.Invoke();
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            store.Write(start + Position, buffer);
            Position += buffer.Length;
            store._files[name] = (start, Math.Max(Length, Position));
        }

        public override int Read(Span<byte> buffer)
        {
            int n = (int)Math.Min(buffer.Length, Length - Position);
            if (n <= 0) return 0;
            store.Read(start + Position, buffer[..n]);
            Position += n;
            return n;
        }
    }
}
