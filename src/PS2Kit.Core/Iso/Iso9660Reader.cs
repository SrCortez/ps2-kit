using System.Buffers.Binary;
using System.Text;

namespace PS2Kit.Core.Iso;

/// <summary>Thrown when a file is not a readable ISO9660 image.</summary>
public sealed class InvalidIsoException : Exception
{
    public InvalidIsoException() : base("O arquivo não é uma imagem ISO válida.") { }
    public InvalidIsoException(string message) : base(message) { }
}

/// <summary>
/// Minimal ISO9660 reader (Primary Volume Descriptor only; UDF is never consulted).
/// Streams from disk and never loads the whole image.
/// </summary>
public sealed class Iso9660Reader : IDisposable
{
    private const int SectorSize = 2048;
    private const int MaxDirectoryBytes = 16 * 1024 * 1024;
    private const int MaxFileBytes = 256 * 1024 * 1024;

    /// <summary>Ceiling for <c>SYSTEM.CNF</c>: the real file has about 100 bytes, so 64 KB is more than enough.</summary>
    public const int MaxSystemCnfBytes = 64 * 1024;
    private const int MaxPathDepth = 32;

    private readonly Stream _stream;
    private readonly int _blockSize;
    private readonly Entry _root;

    private readonly record struct Entry(uint Lba, uint Length, bool IsDirectory, string Name);

    public long VolumeSizeBytes { get; }

    private Iso9660Reader(Stream stream, int blockSize, long volumeSizeBytes, Entry root)
    {
        _stream = stream;
        _blockSize = blockSize;
        VolumeSizeBytes = volumeSizeBytes;
        _root = root;
    }

    public static Iso9660Reader Open(string path)
    {
        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
            return Open(stream);
        }
        catch
        {
            stream?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens an image over a seekable stream of 2048-byte sectors. The reader owns the stream and
    /// disposes it; when this throws, the caller still owns (and must dispose) the stream.
    /// </summary>
    public static Iso9660Reader Open(Stream stream)
    {
        try
        {
            var pvd = new byte[SectorSize];
            if (stream.Length < 17L * SectorSize) throw new InvalidIsoException();
            stream.Position = 16L * SectorSize;
            stream.ReadExactly(pvd);

            if (pvd[0] != 1 || pvd[1] != (byte)'C' || pvd[2] != (byte)'D' || pvd[3] != (byte)'0'
                || pvd[4] != (byte)'0' || pvd[5] != (byte)'1')
                throw new InvalidIsoException();

            int blockSize = BinaryPrimitives.ReadUInt16LittleEndian(pvd.AsSpan(128));
            uint blocks = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(80));
            if (blockSize < 512 || (blockSize & (blockSize - 1)) != 0)
                throw new InvalidIsoException("A imagem ISO tem um tamanho de bloco inválido.");

            var root = ParseRecord(pvd.AsSpan(156, 34), out _) ?? throw new InvalidIsoException();
            if (!root.IsDirectory) throw new InvalidIsoException();

            return new Iso9660Reader(stream, blockSize, (long)blocks * blockSize, root);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidIsoException();
        }
    }

    public bool RootFileExists(string name) => FindFile(_root, name) is not null;

    /// <param name="maxBytes">
    /// The largest size accepted for this file; above it the image is refused. Give a small one for files that are small
    /// by nature (<see cref="MaxSystemCnfBytes"/>): the size comes from the image, and a broken or hostile one may declare
    /// hundreds of megabytes.
    /// </param>
    public byte[]? ReadRootFile(string name, int maxBytes = MaxFileBytes)
    {
        var e = FindFile(_root, name);
        return e is null ? null : ReadExtent(e.Value, maxBytes);
    }

    /// <summary>Reads a file by a backslash-separated path from the root, e.g. <c>GAME\SLUS_203.12</c>.</summary>
    /// <param name="maxBytes">Same ceiling as in <see cref="ReadRootFile"/>.</param>
    public byte[]? ReadFileByPath(string path, int maxBytes = MaxFileBytes) =>
        FindByPath(path) is { } file ? ReadExtent(file, maxBytes) : null;

    /// <summary>True when the file exists (same path rules as <see cref="ReadFileByPath"/>), without reading its data.</summary>
    public bool FileExistsByPath(string path) => FindByPath(path) is not null;

    private Entry? FindByPath(string path)
    {
        var parts = path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Length > MaxPathDepth) return null;

        var dir = _root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            var next = Find(dir, parts[i], wantDirectory: true);
            if (next is null) return null;
            dir = next.Value;
        }
        return FindFile(dir, parts[^1]);
    }

    private Entry? FindFile(Entry dir, string name) => Find(dir, name, wantDirectory: false);

    private Entry? Find(Entry dir, string name, bool wantDirectory)
    {
        string wanted = Normalize(name);
        foreach (var e in ReadDirectory(dir))
        {
            if (e.IsDirectory == wantDirectory && string.Equals(Normalize(e.Name), wanted, StringComparison.OrdinalIgnoreCase))
                return e;
        }
        return null;
    }

    private static string Normalize(string name)
    {
        int semi = name.IndexOf(';');
        if (semi >= 0) name = name[..semi];
        return name.EndsWith('.') ? name[..^1] : name;
    }

    private List<Entry> ReadDirectory(Entry dir)
    {
        if (dir.Length > MaxDirectoryBytes) throw new InvalidIsoException("A imagem ISO tem uma pasta com tamanho inválido.");
        var data = ReadBytes(dir.Lba, dir.Length);
        var list = new List<Entry>();
        int pos = 0;
        while (pos < data.Length)
        {
            int len = data[pos];
            if (len == 0)
            {
                // Records never straddle sectors: zero length means "skip to the next sector".
                int next = (pos / _blockSize + 1) * _blockSize;
                if (next <= pos) break;
                pos = next;
                continue;
            }
            if (len < 34 || pos + len > data.Length)
                throw new InvalidIsoException("A imagem ISO tem uma pasta corrompida.");

            var entry = ParseRecord(data.AsSpan(pos, len), out bool special);
            if (entry is not null && !special) list.Add(entry.Value);
            pos += len;
        }
        return list;
    }

    /// <summary>Parses one directory record; null when malformed. <paramref name="special"/> is true for '.' and '..'.</summary>
    private static Entry? ParseRecord(ReadOnlySpan<byte> rec, out bool special)
    {
        special = false;
        if (rec.Length < 34) return null;
        int nameLen = rec[32];
        if (33 + nameLen > rec.Length) throw new InvalidIsoException("A imagem ISO tem uma pasta corrompida.");

        uint lba = BinaryPrimitives.ReadUInt32LittleEndian(rec[2..]);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(rec[10..]);
        bool isDir = (rec[25] & 0x02) != 0;

        if (nameLen == 1 && rec[33] <= 1)
        {
            special = true;
            return new Entry(lba, size, isDir, "");
        }
        return new Entry(lba, size, isDir, Encoding.Latin1.GetString(rec.Slice(33, nameLen)));
    }

    private byte[] ReadExtent(Entry file, int maxBytes = MaxFileBytes)
    {
        if (file.Length > Math.Min(maxBytes, MaxFileBytes)) throw new InvalidIsoException("O arquivo dentro da ISO é grande demais para ser lido.");
        return ReadBytes(file.Lba, file.Length);
    }

    private byte[] ReadBytes(uint lba, uint length)
    {
        long start = (long)lba * _blockSize;
        if (start + length > _stream.Length)
            throw new InvalidIsoException("A imagem do jogo está incompleta ou corrompida. Copie o arquivo de novo da origem (ou refaça a imagem do disco) e tente outra vez.");
        var buffer = new byte[length];
        _stream.Position = start;
        _stream.ReadExactly(buffer);
        return buffer;
    }

    public void Dispose() => _stream.Dispose();
}
