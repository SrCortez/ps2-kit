using System.Security.Cryptography;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Copy;

public sealed class SafeCopyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-safe-" + Guid.NewGuid().ToString("N"));
    private const long Mib = 1024L * 1024;
    private static readonly GameCode Ffx = new("SLUS_203.12");

    public SafeCopyTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private sealed class SyncProgress(Action<CopyProgress> a) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) => a(value);
    }

    private string Folder(string name)
    {
        var d = Path.Combine(_dir, name);
        Directory.CreateDirectory(d);
        return d;
    }

    private static string MakeFile(string path, long size, int seed)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>Source drive with a 3-part "ul" game of 2.5 MiB (parts of 1 MiB).</summary>
    private async Task<(string Root, UlEntry Entry)> UlSource()
    {
        var root = Folder("src-ul");
        var iso = MakeFile(Path.Combine(_dir, "game.iso"), 2 * Mib + Mib / 2, 11);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, new FileInfo(iso).Length, true, iso);
        var entry = await new UlSplitter(Mib).SplitAsync(disc, "Final Fantasy X", root,
            new SyncProgress(_ => { }), CancellationToken.None);
        return (root, entry);
    }

    private static List<string> PartSums(string root, UlEntry e) =>
        Enumerable.Range(0, e.Parts).Select(i => Sha(Path.Combine(root, e.PartFileName(i)))).ToList();

    [Fact]
    public async Task CopyBytes_returns_the_sha256_of_the_source()
    {
        var src = MakeFile(Path.Combine(_dir, "a.bin"), 3 * Mib + 123, 1);
        var dst = Path.Combine(_dir, "b.bin");
        var sha = await GameCopier.CopyBytesAsync(src, dst, new FileInfo(src).Length, null, "x", CancellationToken.None);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(src))), sha);
        Assert.Equal(File.ReadAllBytes(src), File.ReadAllBytes(dst));
    }

    [Fact]
    public async Task CopyBytes_throws_when_the_size_changed()
    {
        var src = MakeFile(Path.Combine(_dir, "a.bin"), Mib, 1);
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            GameCopier.CopyBytesAsync(src, Path.Combine(_dir, "b.bin"), Mib + 5, null, "x", CancellationToken.None));
    }

    [Fact]
    public async Task Iso_file_copy_keeps_the_exact_name()
    {
        var src = MakeFile(Path.Combine(_dir, "src", "whatever.iso"), Mib + 7, 2);
        var final = Path.Combine(Folder("drive"), "DVD", "Final Fantasy X.iso");

        var r = await GameCopier.CopyIsoFileAsync(src, final, TargetFileSystem.ExFat, Sha(src), null, CancellationToken.None);

        Assert.Equal(final, r.FinalPath);
        Assert.Null(r.Warning);
        Assert.True(File.Exists(final));
        Assert.False(File.Exists(final + ".part"));
        Assert.Equal(Sha(src), Sha(final));
    }

    [Fact]
    public async Task Iso_file_copy_with_wrong_checksum_leaves_nothing()
    {
        var src = MakeFile(Path.Combine(_dir, "src", "a.iso"), Mib, 3);
        var final = Path.Combine(Folder("drive"), "DVD", "Jogo.iso");

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
            GameCopier.CopyIsoFileAsync(src, final, TargetFileSystem.ExFat, new string('0', 64), null, CancellationToken.None));

        Assert.Contains("não confere", ex.Message);
        Assert.Contains(Path.GetDirectoryName(src)!, ex.Message);
        Assert.False(File.Exists(final));
        Assert.False(File.Exists(final + ".part"));
    }

    [Fact]
    public async Task Iso_file_copy_refuses_an_existing_destination()
    {
        var src = MakeFile(Path.Combine(_dir, "src", "a.iso"), Mib, 4);
        var final = Path.Combine(Folder("drive"), "Jogo.iso");
        File.WriteAllText(final, "keep");

        await Assert.ThrowsAsync<IOException>(() =>
            GameCopier.CopyIsoFileAsync(src, final, TargetFileSystem.ExFat, null, null, CancellationToken.None));

        Assert.Equal("keep", File.ReadAllText(final));
        Assert.False(File.Exists(final + ".part"));
    }

    [Fact]
    public async Task Ul_parts_become_final_only_after_the_last()
    {
        var (srcRoot, entry) = await UlSource();
        var drive = Folder("drive");
        Assert.True(entry.Parts >= 3);
        UlCfgFile.Add(drive, new UlEntry("Outro", new GameCode("SLES_500.01"), 1, DiscMedia.CD));
        var cfgBefore = File.ReadAllBytes(Path.Combine(drive, "ul.cfg"));
        using var cts = new CancellationTokenSource();
        var finalLooking = new List<string>();   // ul.* files (other than ul.cfg) without .part, seen mid-copy
        var reports = 0;
        var progress = new SyncProgress(p =>
        {
            reports++;
            finalLooking.AddRange(Directory.GetFiles(drive, "ul.*")
                .Select(f => Path.GetFileName(f))
                .Where(n => n != "ul.cfg" && !n.EndsWith(".part", StringComparison.OrdinalIgnoreCase)));
            if (p.BytesDone >= 2 * Mib) cts.Cancel();   // right after part 2 of 3
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            UlPartsCopier.CopyAsync(srcRoot, entry, "Novo Nome", drive, null, progress, cts.Token));

        Assert.True(reports >= 2);
        Assert.Empty(finalLooking);
        Assert.Equal(["ul.cfg"], Directory.GetFiles(drive).Select(f => Path.GetFileName(f)).ToArray());
        Assert.Equal(cfgBefore, File.ReadAllBytes(Path.Combine(drive, "ul.cfg")));
    }

    [Fact]
    public async Task Ul_parts_copy_adds_the_record_with_the_new_name()
    {
        var (srcRoot, entry) = await UlSource();
        var drive = Folder("drive");
        var other = new UlEntry("Outro", new GameCode("SLES_500.01"), 1, DiscMedia.CD);
        UlCfgFile.Add(drive, other);

        var r = await UlPartsCopier.CopyAsync(srcRoot, entry, "Novo Nome", drive, PartSums(srcRoot, entry), null, CancellationToken.None);

        Assert.Equal(Path.Combine(drive, "ul.cfg"), r.FinalPath);
        var renamed = new UlEntry("Novo Nome", entry.Code, entry.Parts, entry.Media);
        Assert.Equal([other, renamed], UlCfgFile.Read(drive));
        for (int i = 0; i < entry.Parts; i++)
        {
            var copied = Path.Combine(drive, renamed.PartFileName(i));
            Assert.Equal(File.ReadAllBytes(Path.Combine(srcRoot, entry.PartFileName(i))), File.ReadAllBytes(copied));
        }
        Assert.Empty(Directory.GetFiles(drive, "*.part"));
    }

    [Fact]
    public async Task Ul_parts_copy_with_wrong_checksum_leaves_nothing()
    {
        var (srcRoot, entry) = await UlSource();
        var drive = Folder("drive");
        var sums = PartSums(srcRoot, entry);
        sums[1] = new string('0', 64);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            UlPartsCopier.CopyAsync(srcRoot, entry, "Novo", drive, sums, null, CancellationToken.None));

        Assert.Empty(Directory.GetFiles(drive));
    }

    [Fact]
    public async Task Ul_parts_copy_refuses_a_code_already_in_ul_cfg()
    {
        var (srcRoot, entry) = await UlSource();
        var drive = Folder("drive");
        UlCfgFile.Add(drive, new UlEntry("Ja Tem", entry.Code, 1, DiscMedia.DVD));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UlPartsCopier.CopyAsync(srcRoot, entry, "Novo", drive, null, null, CancellationToken.None));

        Assert.Single(Directory.GetFiles(drive));   // only ul.cfg
    }

    [Fact]
    public async Task Ul_parts_copy_refuses_orphan_parts_of_the_same_code()
    {
        var (srcRoot, entry) = await UlSource();
        var drive = Folder("drive");
        var ghost = new UlEntry("Fantasma", entry.Code, 1, DiscMedia.DVD);
        File.WriteAllBytes(Path.Combine(drive, ghost.PartFileName(0)), [1, 2, 3]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UlPartsCopier.CopyAsync(srcRoot, entry, "Novo", drive, null, null, CancellationToken.None));

        Assert.Single(Directory.GetFiles(drive));   // the orphan is untouched
    }
}
