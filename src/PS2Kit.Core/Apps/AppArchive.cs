using System.IO.Compression;
using SharpCompress.Archives.SevenZip;

namespace PS2Kit.Core.Apps;

/// <summary>Package that cannot be used (bad checksum, unexpected content, no internet): the message already says what to do.</summary>
public class AppDownloadException(string message) : Exception(message)
{
    /// <summary>The downloaded file did not match the size or checksum GitHub announced (it may have been uploaded again since the lookup).</summary>
    public bool ChecksumMismatch { get; init; }
}

/// <summary>One app whose tested build is no longer at its source: its name and the version that was tested.</summary>
public sealed record TestedGoneApp(string Title, string Version);

/// <summary>
/// The tested build of one or more apps is not at its address any more (other bytes there, or nothing) and this computer has no
/// copy of it. Nothing was written. The screen asks whether the newest build may be installed instead, for this one time.
/// Never thrown for network trouble: that stays a plain <see cref="AppDownloadException"/>.
/// </summary>
public sealed class TestedGoneException(string message, IReadOnlyList<TestedGoneApp> apps) : AppDownloadException(message)
{
    public IReadOnlyList<TestedGoneApp> Apps { get; } = apps;
}

/// <summary>Reads .zip and .7z packages. Only the names the recipe asks for come out, always written with that name (never the package path).</summary>
public static class AppArchive
{
    public const long MaxEntryBytes = 64L * 1024 * 1024;

    /// <summary>One file of the package: its last name and its whole path inside the package, with <c>/</c> (only ever compared, never a destination).</summary>
    private sealed record Item(string Name, string Path, long Size, Func<Stream> Open);

    /// <summary>
    /// Extracts each of <paramref name="names"/> into <paramref name="destFolder"/>, at the place the name says. A name without
    /// <c>/</c> is matched by file name, any case, in any folder of the package; one with a folder (<c>config/a.toml</c>) by the
    /// path, any case, which may sit inside one or more wrapping folders. The destination always comes from the name, checked by
    /// <see cref="AppNames.CheckRecipePath"/>, never from the package. On failure nothing that was written is left.
    /// </summary>
    public static void Extract(string archive, IReadOnlyList<string> names, string destFolder, string title, long maxBytes = MaxEntryBytes)
    {
        if (names.Any(n => AppNames.CheckRecipePath(n) is not null))
            throw new InvalidOperationException(TextFormat.With(Texts.AppArchive_Extract, title));

        using var reader = Open(archive);
        var picked = new List<(string Name, Item Item)>();
        foreach (var name in names)
        {
            var matches = reader.Items.Where(i => Matches(i, name)).ToList();
            if (matches.Count == 0)
                throw new AppDownloadException(TextFormat.With(Texts.AppArchive_Extract2, title, name));
            if (matches.Count > 1)
                throw new AppDownloadException(TextFormat.With(Texts.AppArchive_Extract3, title, name));
            if (matches[0].Size > maxBytes) throw TooBig(name, title);
            picked.Add((name, matches[0]));
        }

        Directory.CreateDirectory(destFolder);
        var written = new List<string>();
        var madeFolders = new List<string>();
        try
        {
            foreach (var (name, item) in picked)
            {
                var target = System.IO.Path.Combine(destFolder, name.Replace('/', System.IO.Path.DirectorySeparatorChar));
                var folder = System.IO.Path.GetDirectoryName(target)!;
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                    madeFolders.Add(folder);
                }
                CopyCapped(item, target, maxBytes, () => TooBig(name, title));
                written.Add(target);
            }
        }
        catch
        {
            foreach (var f in written) TryDelete(f);
            foreach (var d in madeFolders) TryDeleteEmptyFolder(d);
            throw;
        }
    }

    /// <summary>Without <c>/</c> in <paramref name="wanted"/>: the last name, as always. With it: the path, or the path inside other folders.</summary>
    private static bool Matches(Item item, string wanted) =>
        !wanted.Contains('/')
            ? item.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            : item.Path.Equals(wanted, StringComparison.OrdinalIgnoreCase)
              || item.Path.EndsWith("/" + wanted, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Extracts the one entry whose name ends in <paramref name="extension"/> (e.g. the .zip inside a .7z) as
    /// <c>interno&lt;extension&gt;</c> in <paramref name="destFolder"/> and returns its path.
    /// </summary>
    public static string ExtractSingle(string archive, string extension, string destFolder, string? title = null, long maxBytes = MaxEntryBytes)
    {
        title ??= Texts.AppArchive_DefaultTitle;
        using var reader = Open(archive);
        var matches = reader.Items.Where(i => i.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1)
            throw new AppDownloadException(TextFormat.With(Texts.AppArchive_ExtractSingle, title, extension));
        var item = matches[0];
        Directory.CreateDirectory(destFolder);
        // A fixed name, never the one that comes in the package: "D:algo.zip" or "CON.zip" there would leave the folder.
        var target = Path.Combine(destFolder, "interno" + extension);
        CopyCapped(item, target, maxBytes, () => TooBig(TextFormat.With(Texts.AppArchive_TheFile, extension), title));
        return target;
    }

    /// <summary>True when the file starts with 7F 45 4C 46 ("\x7FELF").</summary>
    public static bool IsElf(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            Span<byte> head = stackalloc byte[4];
            return f.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4 && head.SequenceEqual(new byte[] { 0x7F, 0x45, 0x4C, 0x46 });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static AppDownloadException TooBig(string name, string title) =>
        new(TextFormat.With(Texts.AppArchive_TooBig, name, title));

    private static void CopyCapped(Item item, string target, long maxBytes, Func<AppDownloadException> tooBig)
    {
        var part = target + ".part";
        try
        {
            using (var src = item.Open())
            using (var dst = File.Create(part))
            {
                var buffer = new byte[81920];
                long total = 0;
                int n;
                while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += n;
                    if (total > maxBytes) throw tooBig();
                    dst.Write(buffer, 0, n);
                }
            }
            File.Move(part, target, overwrite: true);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteEmptyFolder(string path)
    {
        try { if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private sealed class Reader(IReadOnlyList<Item> items, IDisposable owner) : IDisposable
    {
        public IReadOnlyList<Item> Items { get; } = items;
        public void Dispose() => owner.Dispose();
    }

    private static string LastName(string entry) => entry.Split('/', '\\')[^1];

    private static string Slashed(string entry) => entry.Replace('\\', '/');

    private static Reader Open(string archive)
    {
        IDisposable? opened = null;   // closed here when reading its list of entries fails
        try
        {
            if (archive.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
            {
                var sz = SevenZipArchive.OpenArchive(archive);
                opened = sz;
                var items = sz.Entries.Where(e => !e.IsDirectory && e.Key is not null)
                    .Select(e => new Item(LastName(e.Key!), Slashed(e.Key!), e.Size, () => e.OpenEntryStream()))
                    .Where(i => i.Name.Length > 0).ToList();
                opened = null;
                return new Reader(items, sz);
            }
            var zip = ZipFile.OpenRead(archive);
            opened = zip;
            var zitems = zip.Entries.Where(e => e.Length > 0 || !e.FullName.EndsWith('/'))
                .Select(e => new Item(LastName(e.FullName), Slashed(e.FullName), e.Length, () => e.Open()))
                .Where(i => i.Name.Length > 0).ToList();
            opened = null;
            return new Reader(zitems, zip);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or SharpCompress.Common.SharpCompressException)
        {
            throw new AppDownloadException(Texts.AppArchive_Open);
        }
        finally
        {
            opened?.Dispose();
        }
    }
}
