using PS2Kit.Core.Iso;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Games;

/// <summary>Where the data track of a .bin/.cue lives. <see cref="Length"/> counts bytes of the .bin from <see cref="Offset"/>.</summary>
public sealed record BinCueImage(string BinPath, long Offset, long Length, bool Raw2352, bool HasAudio);

/// <summary>Finds and opens the data track of a PS2 .bin/.cue as a plain 2048-byte-sector ISO stream.</summary>
public static class BinCueSource
{
    private const int RawSize = 2352;
    private const int UserSize = 2048;
    private const int BufferSize = 4 * 1024 * 1024;
    private static readonly byte[] SyncPattern = [0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0];

    public static BinCueImage Resolve(string path)
    {
        if (Path.GetExtension(path).Equals(".cue", StringComparison.OrdinalIgnoreCase)) return FromCue(path);

        // A lone .bin: a .cue with the same name wins, because it tells where the data track really is.
        var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var sibling = CueParser.Resolve(folder, Path.GetFileNameWithoutExtension(path) + ".cue");
        if (sibling is not null) return FromCue(sibling);

        long length = new FileInfo(path).Length;
        return new BinCueImage(path, 0, length, LooksRaw(path, 0), false);
    }

    public static Stream Open(BinCueImage image)
    {
        var file = new FileStream(image.BinPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (image.Raw2352) return new RawSectorStream(file, image.Offset, image.Length, leaveOpen: false);
            if (image.Offset == 0 && image.Length == file.Length) return file;
            return new RangeStream(file, image.Offset, image.Length);
        }
        catch { file.Dispose(); throw; }
    }

    private static BinCueImage FromCue(string cuePath)
    {
        CueSheet sheet;
        try { sheet = CueParser.Parse(File.ReadAllText(cuePath)); }
        catch (Ps1FormatException e) { throw new InvalidIsoException(e.Message); }

        var data = sheet.Tracks.FirstOrDefault(t => t.IsData)
            ?? throw new InvalidIsoException("Esta imagem não tem trilha de dados.");
        var hasAudio = sheet.Tracks.Any(t => !t.IsData);

        var cueFolder = Path.GetDirectoryName(Path.GetFullPath(cuePath)) ?? ".";
        var bin = CueParser.Resolve(cueFolder, sheet.Files[data.FileIndex]);
        if (bin is null)
            throw new InvalidIsoException(
                "O .cue não aponta para um .bin que exista na mesma pasta. Deixe os dois juntos e tente de novo.");

        bool plain2048 = data.Mode.EndsWith("/2048", StringComparison.OrdinalIgnoreCase);
        int sector = plain2048 ? UserSize : RawSize;
        long fileLength = new FileInfo(bin).Length;
        long offset = data.Index1Sectors * sector;

        // The data track ends where the next track of the same file starts (its INDEX 00 when present), else at the end of the file.
        var next = sheet.Tracks.FirstOrDefault(t => t.Number > data.Number && t.FileIndex == data.FileIndex);
        long end = next is null ? fileLength : Math.Min(fileLength, next.Index0Sectors * sector);
        long length = Math.Max(0, end - offset);

        bool raw = !plain2048 && (data.Mode.EndsWith("/2352", StringComparison.OrdinalIgnoreCase) || LooksRaw(bin, offset));
        return new BinCueImage(bin, offset, length, raw, hasAudio);
    }

    private static bool LooksRaw(string binPath, long offset)
    {
        using var f = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (f.Length < offset + SyncPattern.Length) return false;
        f.Position = offset;
        Span<byte> head = stackalloc byte[12];
        f.ReadExactly(head);
        return head.SequenceEqual(SyncPattern);
    }

    /// <summary>Read-only seekable window over part of another stream.</summary>
    private sealed class RangeStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _offset;
        private readonly long _length;
        private long _position;

        public RangeStream(Stream inner, long offset, long length) { _inner = inner; _offset = offset; _length = length; }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position
        {
            get => _position;
            set { ArgumentOutOfRangeException.ThrowIfNegative(value); _position = value; }
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            long left = _length - _position;
            if (left <= 0) return 0;
            if (buffer.Length > left) buffer = buffer[..(int)left];
            _inner.Position = _offset + _position;
            int n = _inner.Read(buffer);
            _position += n;
            return n;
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

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
