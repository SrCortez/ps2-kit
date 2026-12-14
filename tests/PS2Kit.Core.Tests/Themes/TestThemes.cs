using System.IO.Compression;
using System.Text;

namespace PS2Kit.Core.Tests.Themes;

/// <summary>Small OPL themes built on the spot: no theme of anybody is in the repository.</summary>
internal static class TestThemes
{
    public const string Config = "bg_color=#101010\nmain0:\n\ttype=Background\n";
    public static byte[] ConfigBytes => Encoding.UTF8.GetBytes(Config);

    public static string Folder(string parent, string name, params (string Path, int Bytes)[] files)
    {
        var dir = Path.Combine(parent, name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "conf_theme.cfg"), Config);
        foreach (var (path, bytes) in files)
        {
            var full = Path.Combine(dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, Enumerable.Range(0, bytes).Select(i => (byte)(i * 7)).ToArray());
        }
        return dir;
    }

    public static byte[] ZipBytes(params (string Entry, byte[] Data)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in entries)
            {
                using var s = zip.CreateEntry(name).Open();   // the raw name: "..\x" goes in as it is
                s.Write(data);
            }
        return ms.ToArray();
    }

    public static string Zip(string path, params (string Entry, byte[] Data)[] entries)
    {
        File.WriteAllBytes(path, ZipBytes(entries));
        return path;
    }
}

public abstract class ThemeTestBase : IDisposable
{
    protected string Temp { get; } = Directory.CreateTempSubdirectory("ps2kit-temas-").FullName;
    protected string Stick => Directory.CreateDirectory(Path.Combine(Temp, "pendrive")).FullName;
    protected string Pc => Directory.CreateDirectory(Path.Combine(Temp, "pc")).FullName;

    public void Dispose()
    {
        try { Directory.Delete(Temp, true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }
}
