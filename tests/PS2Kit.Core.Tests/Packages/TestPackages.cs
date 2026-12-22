using System.IO.Compression;
using SharpCompress.Common;
using SharpCompress.Writers.SevenZip;

namespace PS2Kit.Core.Tests.Packages;

/// <summary>Writes .zip and .7z packages for tests, in the test's own folder.</summary>
internal static class TestPackages
{
    public static string Zip(string dir, string name, CompressionLevel level, params (string Entry, byte[] Data)[] entries)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, data) in entries)
        {
            using var s = zip.CreateEntry(entry, level).Open();
            s.Write(data);
        }
        return path;
    }

    /// <summary>A .7z made by SharpCompress's own writer (LZMA2).</summary>
    public static string SevenZip(string dir, string name, params (string Entry, byte[] Data)[] entries)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        using var file = File.Create(path);
        using (var w = new SevenZipWriter(file, new SevenZipWriterOptions(CompressionType.LZMA2)))
            foreach (var (entry, data) in entries)
                w.Write(entry, new MemoryStream(data), null);
        return path;
    }

    /// <summary>Sets bit 0 (encrypted) of the flags in every local and central header of a zip, by hand.</summary>
    /// <summary>
    /// Changes the entry count of the end-of-central-directory record: the archive still opens, and the list of entries
    /// fails with <see cref="InvalidDataException"/> only when it is read.
    /// </summary>
    public static void BreakZipEntryCount(string path)
    {
        var b = File.ReadAllBytes(path);
        for (int i = b.Length - 22; i >= 0; i--)
        {
            if (b[i] != 'P' || b[i + 1] != 'K' || b[i + 2] != 5 || b[i + 3] != 6) continue;
            b[i + 8] += 5;
            b[i + 10] += 5;
            File.WriteAllBytes(path, b);
            return;
        }
        throw new InvalidOperationException("no end of central directory");
    }

    public static void MarkZipEncrypted(string path)
    {
        var b = File.ReadAllBytes(path);
        for (int i = 0; i + 10 < b.Length; i++)
        {
            if (b[i] != 'P' || b[i + 1] != 'K') continue;
            if (b[i + 2] == 3 && b[i + 3] == 4) b[i + 6] |= 1;
            else if (b[i + 2] == 1 && b[i + 3] == 2) b[i + 8] |= 1;
        }
        File.WriteAllBytes(path, b);
    }
}
