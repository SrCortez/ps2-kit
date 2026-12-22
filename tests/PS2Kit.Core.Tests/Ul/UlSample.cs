using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.TestIso;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

/// <summary>Tiny PS2 discs split in tiny parts, in a temporary folder. The minimal ISO has 262 sectors: 3 parts of 256 KiB.</summary>
public sealed class UlSample : IDisposable
{
    public const long Part = 256 * 1024;
    public static UlLimits Limits => new(Part);

    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "ps2kit-ulfix-" + Guid.NewGuid().ToString("N"));
    public string Root { get; }

    public UlSample()
    {
        Root = Path.Combine(Dir, "drive");
        Directory.CreateDirectory(Root);
    }

    public void Dispose()
    {
        try { Directory.Delete(Dir, true); } catch { /* best effort */ }
    }

    /// <summary>A PS2 disc whose SYSTEM.CNF boots <paramref name="code"/>; <paramref name="padBytes"/> makes it bigger.</summary>
    public string NewIso(string code, int padBytes = 0)
    {
        var cnf = Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\" + code + ";1\r\nVER = 1.00\r\n");
        var b = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).AddFile("", code, [1]);
        if (padBytes > 0) b.AddRootFile("PAD.BIN", new byte[padBytes]);
        return b.Build(Path.Combine(Dir, "src"));
    }

    /// <summary>Splits a new disc of <paramref name="code"/> into the drive under <paramref name="name"/> and adds its record.</summary>
    public async Task<UlEntry> PutAsync(string code, string name, int padBytes = 0, string? root = null)
    {
        var iso = NewIso(code, padBytes);
        var disc = DiscInspector.Inspect(iso);
        return await new UlSplitter(Part).SplitAsync(disc, name, root ?? Root, new Progress<CopyProgress>(), CancellationToken.None);
    }

    public string PartPath(UlEntry e, int i) => Path.Combine(Root, e.PartFileName(i));

    public string Cfg => Path.Combine(Root, UlCfgFile.FileName);

    /// <summary>Name, size and last write of every file under the root (relative path), to prove nothing changed.</summary>
    public SortedDictionary<string, (long, DateTime)> Snapshot(bool skipKitFolder = false)
    {
        var d = new SortedDictionary<string, (long, DateTime)>(StringComparer.Ordinal);
        foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(Root, f);
            if (skipKitFolder && rel.StartsWith("PS2KIT" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            var fi = new FileInfo(f);
            d[rel] = (fi.Length, fi.LastWriteTimeUtc);
        }
        return d;
    }

    /// <summary>Bytes of every file under the root (relative path), to prove a rollback put everything back.</summary>
    public SortedDictionary<string, string> Contents(bool skipKitFolder = true)
    {
        var d = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(Root, f);
            if (skipKitFolder && rel.StartsWith("PS2KIT" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            d[rel] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)));
        }
        return d;
    }

    /// <summary>A repair record in the state "gravando" (the program died while writing), keeping the ul.cfg of now.</summary>
    public string Interrupt(DateTime? whenLocal = null, IReadOnlyList<UlRename>? renames = null, byte[]? newCfg = null)
    {
        var when = whenLocal ?? DateTime.Now;
        var folder = UlRepairUndo.NewFolder(Root, when);
        Directory.CreateDirectory(folder);
        var had = File.Exists(Cfg);
        if (had) File.Copy(Cfg, Path.Combine(folder, UlCfgFile.FileName));
        UlRepairUndo.WriteRecord(folder, new UlRepairRecord(1, UlRepairRecord.Writing, when.ToUniversalTime(), had,
            had ? UlRepairUndo.Sha(File.ReadAllBytes(Cfg)) : null, UlRepairUndo.Sha(newCfg ?? [1, 2, 3]), renames ?? []));
        return folder;
    }

    /// <summary>A title database for tests.</summary>
    public sealed class Titles(params (string Code, string Title)[] items) : ITitleLookup
    {
        public string? Find(GameCode code) => items.FirstOrDefault(i => i.Code == code.Value).Title;
    }
}
