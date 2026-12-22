using System.IO.Compression;
using PS2Kit.Core.Games;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;

namespace PS2Kit.Core.Packages;

/// <summary>
/// A PS2 ISO inside a .zip or a .7z, read straight from the package. The package must hold exactly one <c>.iso</c> (any folder,
/// any case; empty files and Mac leftovers in <c>__MACOSX</c> do not count). The entry name is only compared, never used as a
/// path: nothing is extracted and nothing is written to this computer.
/// </summary>
public static class IsoPackage
{
    private static readonly string[] OtherGameFiles = [".bin", ".cue", ".zso", ".cso", ".zip", ".7z", ".img", ".mdf", ".nrg", ".chd"];

    /// <summary>One candidate file of the package, whatever the library.</summary>
    private sealed record Item(string Name, long Size, bool Encrypted, uint? Crc, Func<Stream> Open);

    /// <summary>Opens the only .iso of a .zip or .7z as a seekable stream. Problems throw <see cref="PackageException"/>.</summary>
    /// <param name="ct">Stops a long forward read (going back inside a .7z decompresses from the start).</param>
    public static Stream Open(string path, CancellationToken ct = default)
    {
        bool sevenZip = path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);
        IDisposable? package = null;
        try
        {
            IReadOnlyList<Item> items;
            if (sevenZip)
            {
                var archive = Translate(() => SevenZipArchive.OpenArchive(path, null));
                package = archive;
                items = Translate(() => archive.Entries.Where(e => !e.IsDirectory && e.Key is not null)
                    .Select(e => new Item(e.Key!, e.Size, e.IsEncrypted, e.Crc == 0 ? null : (uint)e.Crc, e.OpenEntryStream))
                    .ToList());
            }
            else
            {
                var zip = Translate(() => ZipFile.OpenRead(path));
                package = zip;
                // The central directory is read here, not at the opening: a broken one throws now, translated.
                items = Translate(() => zip.Entries.Where(e => !e.FullName.EndsWith('/') && !e.FullName.EndsWith('\\'))
                    .Select(e => new Item(e.FullName, e.Length, e.IsEncrypted, e.Crc32, e.Open))
                    .ToList());
            }

            var iso = Choose(items);
            if (iso.Encrypted) throw PackageException.Of(PackageProblem.Password);
            if (iso.Size % 2048 != 0 || iso.Size > GameSource.MaxImageBytes) throw PackageException.Of(PackageProblem.BadImageSize);

            // The first opening is made now: a .zip entry whose method .NET does not read fails here, with its own text.
            Stream? first = OpenEntry(iso, sevenZip);
            Stream Next()
            {
                var s = first ?? OpenEntry(iso, sevenZip);
                first = null;
                return s;
            }
            var stream = new PackageIsoStream(Next, iso.Size, iso.Crc, package, ct);
            package = null;   // owned by the stream from now on
            return stream;
        }
        finally
        {
            package?.Dispose();
        }
    }

    private static Item Choose(IReadOnlyList<Item> items)
    {
        var useful = items.Where(i => i.Size > 0 && !IsMacLeftover(i.Name)).ToList();
        var isos = useful.Where(i => i.Name.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)).ToList();
        if (isos.Count > 1) throw PackageException.Of(PackageProblem.SeveralIsos, isos.Count);
        if (isos.Count == 1) return isos[0];
        if (useful.Any(i => OtherGameFiles.Any(x => i.Name.EndsWith(x, StringComparison.OrdinalIgnoreCase))))
            throw PackageException.Of(PackageProblem.OtherFormat);
        throw PackageException.Of(PackageProblem.NoIso);
    }

    private static bool IsMacLeftover(string name)
    {
        var parts = name.Split('/', '\\');
        return parts.Any(p => p.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) || parts[^1].StartsWith("._", StringComparison.Ordinal);
    }

    private static Stream OpenEntry(Item item, bool sevenZip)
    {
        try { return new TranslatingStream(Translate(item.Open)); }
        catch (PackageException e) when (!sevenZip && e.Problem == PackageProblem.Damaged && e.InnerException is InvalidDataException)
        {
            // The central directory was read fine: an entry that does not open uses a method .NET does not read.
            throw PackageException.Of(PackageProblem.UnsupportedMethod, inner: e.InnerException);
        }
    }

    /// <summary>Runs <paramref name="action"/> and turns what the package libraries throw into a <see cref="PackageException"/>.</summary>
    internal static T Translate<T>(Func<T> action)
    {
        try { return action(); }
        catch (Exception e) when (Problem(e) is { } problem) { throw PackageException.Of(problem, inner: e); }
    }

    /// <summary>
    /// What a library exception means; null when it is not about the package (a disk error, a cancellation): those pass as they are.
    /// </summary>
    private static PackageProblem? Problem(Exception e) => e switch
    {
        PackageException or OperationCanceledException or ObjectDisposedException => null,
        CryptographicException => PackageProblem.Password,
        OutOfMemoryException or InsufficientMemoryException => PackageProblem.OutOfMemory,
        NotSupportedException => PackageProblem.UnsupportedMethod,
        SharpCompressException or InvalidDataException or EndOfStreamException or InvalidOperationException
            or ArgumentException or IndexOutOfRangeException or OverflowException or InvalidCastException => PackageProblem.Damaged,
        _ => null,
    };

    /// <summary>The entry as the library gives it, with its exceptions translated while it is read.</summary>
    private sealed class TranslatingStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            try { return inner.Read(buffer); }
            catch (Exception e) when (Problem(e) is { } problem) { throw PackageException.Of(problem, inner: e); }
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
