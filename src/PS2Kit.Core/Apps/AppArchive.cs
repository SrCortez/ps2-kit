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

    private sealed record Item(string Name, long Size, Func<Stream> Open);

    /// <summary>Extracts each of <paramref name="names"/> (matched by file name, any case, any folder) into <paramref name="destFolder"/>.</summary>
    public static void Extract(string archive, IReadOnlyList<string> names, string destFolder, string title, long maxBytes = MaxEntryBytes)
    {
        using var reader = Open(archive);
        var picked = new List<(string Name, Item Item)>();
        foreach (var name in names)
        {
            var matches = reader.Items.Where(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
                throw new AppDownloadException($"O pacote do {title} não traz {name}. Tente de novo mais tarde.");
            if (matches.Count > 1)
                throw new AppDownloadException($"O pacote do {title} tem {name} repetido e não foi usado. Tente de novo mais tarde.");
            if (matches[0].Size > maxBytes) throw TooBig(name, title);
            picked.Add((name, matches[0]));
        }

        Directory.CreateDirectory(destFolder);
        var written = new List<string>();
        try
        {
            foreach (var (name, item) in picked)
            {
                var target = Path.Combine(destFolder, Path.GetFileName(name));
                CopyCapped(item, target, maxBytes, () => TooBig(name, title));
                written.Add(target);
            }
        }
        catch
        {
            foreach (var f in written) TryDelete(f);
            throw;
        }
    }

    /// <summary>
    /// Extracts the one entry whose name ends in <paramref name="extension"/> (e.g. the .zip inside a .7z) as
    /// <c>interno&lt;extension&gt;</c> in <paramref name="destFolder"/> and returns its path.
    /// </summary>
    public static string ExtractSingle(string archive, string extension, string destFolder, string? title = null, long maxBytes = MaxEntryBytes)
    {
        title ??= "programa";
        using var reader = Open(archive);
        var matches = reader.Items.Where(i => i.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1)
            throw new AppDownloadException($"O pacote do {title} não tem o arquivo {extension} esperado. Tente de novo mais tarde.");
        var item = matches[0];
        Directory.CreateDirectory(destFolder);
        // A fixed name, never the one that comes in the package: "D:algo.zip" or "CON.zip" there would leave the folder.
        var target = Path.Combine(destFolder, "interno" + extension);
        CopyCapped(item, target, maxBytes, () => TooBig("O arquivo " + extension, title));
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
        new($"{name} dentro do pacote do {title} passa de 64 MB e não foi usado. Tente de novo mais tarde.");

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

    private sealed class Reader(IReadOnlyList<Item> items, IDisposable owner) : IDisposable
    {
        public IReadOnlyList<Item> Items { get; } = items;
        public void Dispose() => owner.Dispose();
    }

    private static string LastName(string entry) => entry.Split('/', '\\')[^1];

    private static Reader Open(string archive)
    {
        try
        {
            if (archive.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
            {
                var sz = SevenZipArchive.OpenArchive(archive);
                var items = sz.Entries.Where(e => !e.IsDirectory && e.Key is not null)
                    .Select(e => new Item(LastName(e.Key!), e.Size, () => e.OpenEntryStream()))
                    .Where(i => i.Name.Length > 0).ToList();
                return new Reader(items, sz);
            }
            var zip = ZipFile.OpenRead(archive);
            var zitems = zip.Entries.Where(e => e.Length > 0 || !e.FullName.EndsWith('/'))
                .Select(e => new Item(LastName(e.FullName), e.Length, () => e.Open()))
                .Where(i => i.Name.Length > 0).ToList();
            return new Reader(zitems, zip);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or SharpCompress.Common.SharpCompressException)
        {
            throw new AppDownloadException("O pacote baixado está danificado e não foi usado. Tente de novo mais tarde.");
        }
    }
}
