using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PS2Kit.Core.Capacity;

/// <summary>
/// Reads a file straight from the device (<c>FILE_FLAG_NO_BUFFERING</c>), so Windows cannot answer from memory what
/// the drive never kept. That flag demands aligned offset, length and memory: the read goes to an aligned native
/// buffer and is then copied to the caller. Position must be a multiple of 4096 (covers 512 and 4096 byte sectors).
/// </summary>
internal sealed class UncachedReadStream : Stream
{
    private const int Alignment = 4096;
    private const int BufferBytes = TestPattern.BlockBytes;
    private const FileOptions NoBuffering = (FileOptions)0x20000000;
    private const int ErrorHandleEof = 38;

    private readonly SafeFileHandle _file;
    private readonly byte[] _managed = new byte[BufferBytes];
    private readonly nint _memory;
    private readonly nint _aligned;
    private bool _disposed;

    public UncachedReadStream(string path)
    {
        _file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, NoBuffering);
        _memory = Marshal.AllocHGlobal(BufferBytes + Alignment);
        _aligned = (_memory + Alignment - 1) / Alignment * Alignment;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => RandomAccess.GetLength(_file);
    public override long Position { get; set; }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty || Position >= Length) return 0;
        int wanted = Math.Min(buffer.Length, BufferBytes) / Alignment * Alignment;
        if (wanted == 0 || Position % Alignment != 0)
            throw new ArgumentException($"Uncached reads need position and length in multiples of {Alignment}.");

        var at = new Overlapped { Offset = Position };
        if (!ReadFile(_file, _aligned, wanted, out int got, ref at))
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == ErrorHandleEof) return 0;
            throw new IOException(TextFormat.With(Texts.UncachedReadStream_Read, Marshal.GetPInvokeErrorMessage(error), error),
                unchecked((int)0x80070000) | error);
        }
        // Marshal.Copy only fills arrays; going through one keeps this project free of unsafe code.
        Marshal.Copy(_aligned, _managed, 0, got);
        _managed.AsSpan(0, got).CopyTo(buffer);
        Position += got;
        return got;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            _file.Dispose();
            Marshal.FreeHGlobal(_memory);
        }
        base.Dispose(disposing);
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool ReadFile(SafeFileHandle file, nint buffer, int count, out int read, ref Overlapped at);

    /// <summary>OVERLAPPED: with a synchronous handle it only says where to read.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Overlapped
    {
        public nint Internal;
        public nint InternalHigh;
        public long Offset;
        public nint Event;
    }
}
