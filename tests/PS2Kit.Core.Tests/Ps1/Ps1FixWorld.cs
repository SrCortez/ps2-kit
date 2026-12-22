using System.Diagnostics;
using System.Text;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

/// <summary>
/// A temp folder with a fake fix pack (made here, nothing of a real pack) and a fake stick with PS1 games, for the stage
/// 16 tests. Everything stays inside the temp folder.
/// </summary>
public sealed class Ps1FixWorld : IDisposable
{
    public string Temp { get; } = Path.Combine(Path.GetTempPath(), "ps2kit-ps1fix-" + Guid.NewGuid().ToString("N"));
    public string Pack => Path.Combine(Temp, "pacote");
    public string Root => Path.Combine(Temp, "pendrive");
    public string Pops => Path.Combine(Root, "POPS");

    public Ps1FixWorld()
    {
        Directory.CreateDirectory(Pack);
        Directory.CreateDirectory(Pops);
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Temp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Temp, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The bytes of a good fix file: its own name and number, then <paramref name="size"/> bytes in all.</summary>
    public static byte[] FixBytes(string name, int size = 64, byte fill = 0x5A)
    {
        var head = Encoding.ASCII.GetBytes(Path.GetFileNameWithoutExtension(name).ToUpperInvariant());
        var bytes = new byte[size];
        Array.Fill(bytes, fill);
        head.CopyTo(bytes, 0);
        return bytes;
    }

    /// <summary>Writes files in the pack: path inside the pack → bytes (null: a good fix file for its name).</summary>
    public string PackFile(string relative, byte[]? bytes = null)
    {
        var path = Path.Combine(Pack, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes ?? FixBytes(Path.GetFileName(relative)));
        return path;
    }

    public string PackText(string relative, string text) => PackFile(relative, Encoding.UTF8.GetBytes(text));

    /// <summary>A game on the stick, with its VCDs, folders and memory card, as the installer leaves them.</summary>
    public InstalledGame Game(string name, int discs = 1, string? code = null)
    {
        for (var n = 1; n <= discs; n++)
        {
            var stem = discs == 1 ? name : $"D{n}_{name}";
            File.WriteAllBytes(Path.Combine(Pops, stem + ".VCD"), Enumerable.Range(0, 300).Select(i => (byte)i).ToArray());
            Directory.CreateDirectory(Path.Combine(Pops, stem));
            File.WriteAllBytes(Path.Combine(Pops, stem, "SLOT0.VMC"), [1, 2, 3, 4]);
        }
        var game = Ps1OnStick.Scan(Root).Single(g => g.Title == name);
        return code is null ? game : game with { Code = GameCode.TryParse(code, out var c) ? c : throw new ArgumentException(code) };
    }

    public string Disc(string stem) => Path.Combine(Pops, stem);

    /// <summary>Every file and folder under <paramref name="folder"/>: path, bytes (or "dir") and the read-only mark.</summary>
    public static SortedDictionary<string, string> Tree(string folder)
    {
        var map = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories))
            map[Path.GetRelativePath(folder, d)] = "dir";
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            map[Path.GetRelativePath(folder, f)] = Convert.ToHexString(File.ReadAllBytes(f)) + "|" +
                                                   ((File.GetAttributes(f) & FileAttributes.ReadOnly) != 0 ? "ro" : "rw");
        return map;
    }

    public SortedDictionary<string, string> StickTree() => Tree(Root);

    public static void SameTree(SortedDictionary<string, string> before, SortedDictionary<string, string> after)
    {
        var missing = before.Keys.Except(after.Keys).ToList();
        var extra = after.Keys.Except(before.Keys).ToList();
        var changed = before.Keys.Intersect(after.Keys).Where(k => before[k] != after[k]).ToList();
        Assert.True(missing.Count == 0 && extra.Count == 0 && changed.Count == 0,
            $"faltam: {string.Join(", ", missing)}; sobram: {string.Join(", ", extra)}; mudaram: {string.Join(", ", changed)}");
    }

    /// <summary>The match of the one folder of the pack named <paramref name="name"/>, as the window would give it.</summary>
    public Ps1FixMatch Match(InstalledGame game, string name, Ps1FixTable? table = null)
    {
        var pack = new Ps1FixPackReader().Read(Pack);
        var all = Ps1FixMatcher.Match(pack, game.Code, game.Title, table ?? Ps1FixTable.Empty).All;
        return all.Single(m => m.Folder.Name == name);
    }

    /// <summary>A directory junction (no admin needed). False when Windows refused it.</summary>
    public static bool Junction(string link, string target)
    {
        var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        p.WaitForExit(10_000);
        return p.ExitCode == 0 && Directory.Exists(link);
    }

    /// <summary>Makes a folder tell upper from lower case (Windows 10+). False when this machine does not allow it.</summary>
    public static bool CaseSensitive(string folder)
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo("fsutil.exe", $"file setCaseSensitiveInfo \"{folder}\" enable")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            p.WaitForExit(10_000);
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
