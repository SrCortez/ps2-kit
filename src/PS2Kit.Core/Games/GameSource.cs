using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Games;

/// <summary>Where a game's disc image comes from.</summary>
public enum SourceKind { Iso, Zso, BinCue, OpticalDrive }

/// <summary>One door to the bytes of a game: opens any supported source as a plain ISO stream.</summary>
public static class GameSource
{
    private const int BufferSize = 4 * 1024 * 1024;

    // A .zso is read block by block (2 KB) at scattered places (header, last index entry, index window, ISO9660
    // sectors), so a big buffer would refill megabytes on every seek.
    internal const int ZsoBufferSize = 16 * 1024;

    public static SourceKind KindOf(string path)
    {
        if (OpticalDrives.IsDevicePath(path)) return SourceKind.OpticalDrive;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".zso" => SourceKind.Zso,
            ".bin" or ".cue" => SourceKind.BinCue,
            _ => SourceKind.Iso,
        };
    }

    /// <summary>
    /// Opens the game as a read-only seekable stream whose <see cref="Stream.Length"/> is the ISO size in bytes.
    /// The caller disposes it. A bad .zso throws <see cref="InvalidZsoException"/>; a bad .bin/.cue throws <see cref="PS2Kit.Core.Iso.InvalidIsoException"/>.
    /// </summary>
    public static Stream OpenIso(string path) => OpenIso(path, null);

    /// <param name="wrapZsoFile">Test seam: wraps the .zso file stream (to count the bytes read from it).</param>
    internal static Stream OpenIso(string path, Func<Stream, Stream>? wrapZsoFile)
    {
        if (OpticalDrives.IsDevicePath(path)) return OpticalDrives.Open(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".bin" or ".cue") return BinCueSource.Open(BinCueSource.Resolve(path));
        if (ext is not (".iso" or ".zso"))
            throw new NotSupportedException("Este tipo de arquivo ainda não pode ser lido como jogo.");

        if (ext == ".iso")
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, ZsoBufferSize, FileOptions.Asynchronous);
        try { return new ZsoReadStream(wrapZsoFile?.Invoke(file) ?? file, leaveOpen: false); }
        catch { file.Dispose(); throw; }
    }
}
