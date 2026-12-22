using PS2Kit.Core.Iso;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Games;

/// <summary>Where the data track of a .bin/.cue lives. <see cref="Length"/> counts bytes of the .bin from <see cref="Offset"/>.</summary>
/// <param name="Problem">Why the image cannot be used although it opens (cut short, or music tracks without the .cue), in pt-BR; else null.</param>
public sealed record BinCueImage(string BinPath, long Offset, long Length, bool Raw2352, bool HasAudio, string? Problem = null);

/// <summary>Finds and opens the data track of a PS2 .bin/.cue as a plain 2048-byte-sector ISO stream.</summary>
public static class BinCueSource
{
    private const int RawSize = 2352;
    private const int UserSize = 2048;
    private const int BufferSize = 4 * 1024 * 1024;
    public static string CutBinMessage => Texts.BinCueSource_CutBinMessage;

    private static string MissingBinMessage => Texts.BinCueSource_MissingBinMessage;

    public static string NeedsCueMessage => Texts.BinCueSource_NeedsCueMessage;

    private static readonly byte[] SyncPattern = [0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0];

    public static BinCueImage Resolve(string path)
    {
        if (Path.GetExtension(path).Equals(".cue", StringComparison.OrdinalIgnoreCase)) return FromCue(path);

        // A lone .bin: a .cue with the same name wins, because it tells where the data track really is.
        var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var sibling = CueParser.Resolve(folder, Path.GetFileNameWithoutExtension(path) + ".cue");
        if (sibling is not null) return FromCue(sibling);

        long length = new FileInfo(path).Length;
        bool raw = LooksRaw(path, 0);
        // Music sectors have no sync mark: a raw .bin that does not end in a data sector holds more than the data track.
        string? problem = !raw ? null
            : !LooksRaw(path, (length / RawSize - 1) * RawSize) ? NeedsCueMessage
            : length % RawSize != 0 ? CutBinMessage
            : null;
        return new BinCueImage(path, 0, length, raw, false, problem);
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
            ?? throw new InvalidIsoException(Texts.BinCueSource_FromCue);
        var hasAudio = sheet.Tracks.Any(t => !t.IsData);

        var cueFolder = Path.GetDirectoryName(Path.GetFullPath(cuePath)) ?? ".";
        bool plain2048 = data.Mode.EndsWith("/2048", StringComparison.OrdinalIgnoreCase);
        var bin = CueParser.Resolve(cueFolder, sheet.Files[data.FileIndex]) ?? (plain2048 ? null : Corrected(cuePath, sheet, data));
        if (bin is null) throw new InvalidIsoException(MissingBinMessage);

        int sector = plain2048 ? UserSize : RawSize;
        long fileLength = new FileInfo(bin).Length;
        long offset = data.Index1Sectors * sector;

        // The data track ends where the next track of the same file starts (its INDEX 00 when present), else at the end of the file.
        var next = sheet.Tracks.FirstOrDefault(t => t.Number > data.Number && t.FileIndex == data.FileIndex);
        long end = next is null ? fileLength : Math.Min(fileLength, next.Index0Sectors * sector);
        long length = Math.Max(0, end - offset);

        bool raw = !plain2048 && (data.Mode.EndsWith("/2352", StringComparison.OrdinalIgnoreCase) || LooksRaw(bin, offset));
        // The .cue places a track beyond the end of the file, or the last sector is not whole: the .bin was cut short.
        bool cut = offset >= fileLength || (next is not null && next.Index0Sectors * sector > fileLength) || length % sector != 0;
        return new BinCueImage(bin, offset, length, raw, hasAudio, cut ? CutBinMessage : null);
    }

    /// <summary>
    /// The data file found by the rule of <see cref="CueFiles"/> (a .cue with wrong .bin names), or null when in doubt.
    /// Only for 2352-byte sectors: the size checks of that rule count in them.
    /// </summary>
    private static string? Corrected(string cuePath, CueSheet sheet, CueTrack data)
    {
        try { return CueFiles.Find(cuePath, sheet).Paths[data.FileIndex]; }
        catch (Ps1FormatException) { return null; }
    }

    private static bool LooksRaw(string binPath, long offset)
    {
        using var f = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (offset < 0 || f.Length < offset + SyncPattern.Length) return false;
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
