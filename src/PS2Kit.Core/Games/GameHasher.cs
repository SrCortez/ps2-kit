using System.Security.Cryptography;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Ul;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Games;

/// <summary>MD5 of a game, to compare with a game database (Redump) entry.</summary>
public static class GameHasher
{
    private const int BufferSize = 1024 * 1024;

    /// <summary>The files that make up the game, in order: the ISO, or the ul parts. PS1 is not supported.</summary>
    public static IReadOnlyList<string> FilesOf(string root, InstalledGame game)
    {
        switch (game.Storage)
        {
            case GameStorage.Ps1:
                throw new NotSupportedException(Texts.GameHasher_FilesOf);
            case GameStorage.Ul:
            {
                var incomplete = new StickEditException(Texts.GameHasher_FilesOf2);
                if (game.Code is not { } code) throw incomplete;
                var entry = UlCfgFile.Read(root).FirstOrDefault(e => e.Code.Value == code.Value) ?? throw incomplete;
                var parts = new List<string>();
                for (int i = 0; i < entry.Parts; i++)
                {
                    var part = Path.Combine(root, entry.PartFileName(i));
                    if (!File.Exists(part)) throw incomplete;
                    parts.Add(part);
                }
                return parts.Count > 0 ? parts : throw incomplete;
            }
            default:
                return [game.Path];
        }
    }

    /// <summary>A .zso or .cso is read as the ISO inside it; every other file is read as it is (ul parts included).</summary>
    private static Stream OpenForHash(string path, CancellationToken ct) =>
        GameSource.IsWrapped(GameSource.KindOf(path))
            ? GameSource.OpenIso(path, ct)
            : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);

    /// <summary>Size of the disc image of the game on the drive: the ISO inside a .zso, the sum of the ul parts.</summary>
    public static long IsoLength(string root, InstalledGame game) => FilesOf(root, game).Sum(IsoLength);

    /// <summary>Size of the disc image in a file: the ISO inside a .zso or .cso, the file length otherwise.</summary>
    public static long IsoLength(string path)
    {
        var kind = GameSource.KindOf(path);
        if (!GameSource.IsWrapped(kind)) return new FileInfo(path).Length;
        if (kind != SourceKind.Zso)
        {
            using var wrapped = GameSource.OpenIso(path);   // the length comes from the header; a bad file throws its own text
            return wrapped.Length;
        }
        // Only the 16-byte header is needed for the size; a bad file is reported when it is opened for reading.
        Span<byte> h = stackalloc byte[16];
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.None))
        {
            if (f.ReadAtLeast(h, h.Length, throwOnEndOfStream: false) == h.Length && h[..4].SequenceEqual(ZsoFormat.Magic))
                return (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(h[8..]);
        }
        using var s = GameSource.OpenIso(path);   // throws the right InvalidZsoException
        return s.Length;
    }

    /// <summary>MD5 of the files read one after the other as a single stream; lowercase hex. Progress is 0..1 by bytes.</summary>
    public static Task<string> Md5Async(IReadOnlyList<string> files, IProgress<double>? progress, CancellationToken ct)
    {
        if (files.Count == 0) throw new ArgumentException(Texts.GameHasher_Md5Async);
        return Task.Run(() =>
        {
            long total = 0;
            foreach (var f in files) total += IsoLength(f);

            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            var buffer = new byte[BufferSize];
            long done = 0;
            int lastPercent = -1;
            foreach (var f in files)
            {
                using var fs = OpenForHash(f, ct);
                int n;
                while ((n = fs.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    md5.AppendData(buffer, 0, n);
                    done += n;
                    var percent = total > 0 ? (int)(done * 100 / total) : 100;
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress?.Report(total > 0 ? (double)done / total : 1.0);
                    }
                }
            }
            ct.ThrowIfCancellationRequested();
            progress?.Report(1.0);
            return Convert.ToHexStringLower(md5.GetHashAndReset());
        }, ct);
    }
}
