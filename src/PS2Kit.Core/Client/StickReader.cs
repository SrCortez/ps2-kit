using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Client;

/// <summary>Everything step 1 and 2 know about the stick.</summary>
public sealed record StickReading(StickFacts Stick, IReadOnlyList<InstalledGame> Games, IReadOnlyDictionary<string, int> Extents, ExamResult Exam,
    IReadOnlyDictionary<string, ArtUsage>? ArtUsageByCode = null)
{
    /// <summary>Art bytes and file count on the stick per game code (<c>GameCode.Value</c>).</summary>
    public IReadOnlyDictionary<string, ArtUsage> Art { get; init; } = ArtUsageByCode ?? new Dictionary<string, ArtUsage>();

    public long UsedBytes => Math.Max(0, Stick.TotalBytes - Stick.FreeBytes);

    /// <summary>File names of the PS1 discs on the stick (<c>POPS\*.VCD</c>); empty when there is no POPS folder.</summary>
    public IReadOnlyList<string> Ps1Vcds { get; init; } = [];

    /// <summary>A repair of ul.cfg stopped in the middle (<see cref="UlRepairUndo.HasInterrupted"/>): nothing may be updated before it is undone.</summary>
    public bool UlRepairInterrupted { get; init; }
}

public sealed record ArtUsage(long Bytes, int Files);

/// <summary>Reads the stick being updated. Writes nothing except the cleanup of leftover <c>.part</c> files.</summary>
public static class StickReader
{
    public static StickReading Read(string root, IVolumeReader volumes, ITitleLookup titles, Func<string, int> countExtents, CancellationToken ct)
    {
        var facts = volumes.Read(root);
        ct.ThrowIfCancellationRequested();
        var scan = DriveScanner.ScanWithCleanup(root);
        ct.ThrowIfCancellationRequested();
        var exam = StickExam.Examine(root, scan.Games, scan.OrphanUlParts, titles);

        var extents = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (facts.FileSystem is TargetFileSystem.Fat32 or TargetFileSystem.ExFat)
        {
            IReadOnlyList<UlEntry> ulEntries;
            try { ulEntries = UlCfgFile.Read(root); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ulEntries = []; }

            foreach (var g in scan.Games)
            {
                ct.ThrowIfCancellationRequested();
                var key = StickExam.KeyOf(g);
                int n = 0;
                if (g.Storage == GameStorage.Ul)
                {
                    foreach (var e in ulEntries.Where(e => g.Code is { } c && e.Code.Value == c.Value))
                        for (int i = 0; i < e.Parts; i++)
                            n = Math.Max(n, Count(countExtents, Path.Combine(root, e.PartFileName(i))));
                }
                else n = Count(countExtents, g.Path);
                // Two ul copies of one code share a key: keep the larger count.
                extents[key] = extents.TryGetValue(key, out var old) ? Math.Max(old, n) : n;
            }
        }
        return new StickReading(facts, scan.Games, extents, exam, ReadArtUsage(root)) { Ps1Vcds = ReadPs1Vcds(root), UlRepairInterrupted = UlRepairUndo.HasInterrupted(root) };
    }

    private static int Count(Func<string, int> countExtents, string path)
    {
        try { return Math.Max(0, countExtents(path)); }
        catch (Exception) { return 0; } // unknown
    }

    private static List<string> ReadPs1Vcds(string root)
    {
        var list = new List<string>();
        var dir = Path.Combine(root, "POPS");
        if (!Directory.Exists(dir)) return list;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir))
                if (Path.GetExtension(f).Equals(".vcd", StringComparison.OrdinalIgnoreCase)) list.Add(Path.GetFileName(f));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    private static Dictionary<string, ArtUsage> ReadArtUsage(string root)
    {
        var map = new Dictionary<string, ArtUsage>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(root, "ART");
        if (!Directory.Exists(dir)) return map;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var name = Path.GetFileName(f);
                int us = name.Length > 5 ? name.IndexOf('_', 5) : -1; // CODE is SLUS_203.12, the next "_" starts the art type
                if (us < 0 || !GameCode.TryParse(name[..us], out var code)) continue;
                long len;
                try { len = new FileInfo(f).Length; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                map[code.Value] = map.TryGetValue(code.Value, out var old) ? new ArtUsage(old.Bytes + len, old.Files + 1) : new ArtUsage(len, 1);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return map;
    }
}
