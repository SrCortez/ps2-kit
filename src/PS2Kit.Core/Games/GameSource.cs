using PS2Kit.Core.Cso;
using PS2Kit.Core.Packages;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Games;

/// <summary>Where a game's disc image comes from.</summary>
public enum SourceKind { Iso, Zso, BinCue, OpticalDrive, Cso, Package }

/// <summary>One door to the bytes of a game: opens any supported source as a plain ISO stream.</summary>
public static class GameSource
{
    private const int BufferSize = 4 * 1024 * 1024;

    // A .zso is read block by block (2 KB) at scattered places (header, last index entry, index window, ISO9660
    // sectors), so a big buffer would refill megabytes on every seek.
    internal const int ZsoBufferSize = 16 * 1024;

    /// <summary>Largest disc image taken from a container: a dual-layer DVD has about 8.5 GB.</summary>
    public const long MaxImageBytes = CsoFormat.MaxIsoBytes;

    /// <summary>Extensions the Games screen takes, with the dot, lower case.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".iso", ".zso", ".cso", ".cue", ".bin", ".zip", ".7z"];

    /// <summary>True when <paramref name="path"/> ends in one of <see cref="Extensions"/>.</summary>
    public static bool HasGameExtension(string path) =>
        Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The file holds the ISO inside it (.zso, .cso, package): its own length is not the size of the disc image.</summary>
    public static bool IsWrapped(SourceKind kind) => kind is SourceKind.Zso or SourceKind.Cso or SourceKind.Package;

    public static SourceKind KindOf(string path)
    {
        if (OpticalDrives.IsDevicePath(path)) return SourceKind.OpticalDrive;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".zso" => SourceKind.Zso,
            ".cso" => SourceKind.Cso,
            ".zip" or ".7z" => SourceKind.Package,
            ".bin" or ".cue" => SourceKind.BinCue,
            _ => SourceKind.Iso,
        };
    }

    /// <summary>
    /// Opens the game as a read-only seekable stream whose <see cref="Stream.Length"/> is the ISO size in bytes.
    /// The caller disposes it. A bad .zso throws <see cref="InvalidZsoException"/>, a bad .cso <see cref="InvalidCsoException"/>;
    /// a bad .bin/.cue throws <see cref="PS2Kit.Core.Iso.InvalidIsoException"/>.
    /// </summary>
    /// <param name="ct">Stops a long read inside one file (a package read forward); plain files ignore it.</param>
    public static Stream OpenIso(string path, CancellationToken ct = default) => OpenIso(path, null, ct);

    /// <param name="wrapZsoFile">Test seam: wraps the .zso file stream (to count the bytes read from it).</param>
    internal static Stream OpenIso(string path, Func<Stream, Stream>? wrapZsoFile, CancellationToken ct = default)
    {
        if (OpticalDrives.IsDevicePath(path)) return OpticalDrives.Open(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".bin" or ".cue") return BinCueSource.Open(BinCueSource.Resolve(path));
        if (ext is ".zip" or ".7z") return IsoPackage.Open(path, ct);
        if (ext is not (".iso" or ".zso" or ".cso"))
            throw new NotSupportedException(Texts.GameSource_OpenIso);

        if (ext == ".iso")
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, ZsoBufferSize, FileOptions.Asynchronous);
        try
        {
            if (ext == ".cso") return new CsoReadStream(file, leaveOpen: false);
            return new ZsoReadStream(wrapZsoFile?.Invoke(file) ?? file, leaveOpen: false);
        }
        catch { file.Dispose(); throw; }
    }
}
