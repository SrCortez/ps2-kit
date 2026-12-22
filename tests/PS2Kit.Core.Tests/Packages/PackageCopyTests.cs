using System.IO.Compression;
using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Packages;
using PS2Kit.Core.Tests.TestIso;
using PS2Kit.Core.Ul;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Tests.Packages;

/// <summary>A game read from a package goes to the stick as ISO, ul parts or ZSO, and a bad package leaves nothing there.</summary>
public sealed class PackageCopyTests : IDisposable
{
    private const long Gib = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-pkgcopy-" + Guid.NewGuid().ToString("N"));

    public PackageCopyTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>A PS2 ISO of about 6 MB: a 5 MB data file makes the copy go past the 4 MB kept in memory.</summary>
    private byte[] Iso(out byte[] data)
    {
        data = new byte[5 * 1024 * 1024];
        new Random(11).NextBytes(data);
        var cnf = Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\SLUS_203.12;1\r\nVER = 1.00\r\n");
        return File.ReadAllBytes(new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).AddRootFile("SLUS_203.12", new byte[16])
            .AddRootFile("DATA.BIN", data).Build(Path.Combine(_dir, "iso")));
    }

    private string Package(string format, byte[] iso, CompressionLevel level = CompressionLevel.Fastest) => format == "zip"
        ? TestPackages.Zip(Path.Combine(_dir, "src"), "jogo.zip", level, ("jogo.iso", iso))
        : TestPackages.SevenZip(Path.Combine(_dir, "src"), "jogo.7z", ("jogo.iso", iso));

    private string Drive()
    {
        var d = Path.Combine(_dir, "drive");
        Directory.CreateDirectory(d);
        return d;
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public async Task Written_as_a_whole_iso(string format)
    {
        var iso = Iso(out _);
        var disc = DiscInspector.Inspect(Package(format, iso));
        var r = await new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(Drive(), TargetFileSystem.ExFat, 10 * Gib),
            CopyMode.WholeIso, null, CancellationToken.None);
        Assert.EndsWith(".iso", r.FinalPath);
        Assert.Equal(iso, File.ReadAllBytes(r.FinalPath));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public async Task Written_as_ul_parts(string format)
    {
        var iso = Iso(out _);
        var disc = DiscInspector.Inspect(Package(format, iso));
        var drive = Drive();
        await new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(drive, TargetFileSystem.Fat32, 10 * Gib),
            CopyMode.Ul, null, CancellationToken.None);
        var entry = Assert.Single(UlCfgFile.Read(drive));
        var joined = Enumerable.Range(0, entry.Parts).SelectMany(i => File.ReadAllBytes(Path.Combine(drive, entry.PartFileName(i)))).ToArray();
        Assert.Equal(iso, joined);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public async Task Written_as_zso(string format)
    {
        var iso = Iso(out _);
        var disc = DiscInspector.Inspect(Package(format, iso));
        var r = await new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(Drive(), TargetFileSystem.ExFat, 10 * Gib),
            CopyMode.Zso, null, CancellationToken.None);
        using var z = new ZsoReadStream(File.OpenRead(r.FinalPath), leaveOpen: false);
        var all = new byte[z.Length];
        z.ReadExactly(all);
        Assert.Equal(iso, all);
    }

    [Theory]
    [InlineData(CopyMode.WholeIso)]
    [InlineData(CopyMode.Ul)]
    [InlineData(CopyMode.Zso)]
    public async Task A_package_with_a_wrong_crc_leaves_nothing_on_the_stick(CopyMode mode)
    {
        var iso = Iso(out var data);
        var path = Package("zip", iso, CompressionLevel.NoCompression);
        var bytes = File.ReadAllBytes(path);
        int at = bytes.AsSpan().IndexOf(data.AsSpan(data.Length - 5000, 64));
        Assert.True(at > 0);
        bytes[at + 3] ^= 0x40;   // a byte near the end of the ISO
        File.WriteAllBytes(path, bytes);

        var disc = DiscInspector.Inspect(path);   // the start still reads fine
        var drive = Drive();
        var fs = mode == CopyMode.Ul ? TargetFileSystem.Fat32 : TargetFileSystem.ExFat;
        var e = await Assert.ThrowsAsync<PackageException>(() =>
            new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(drive, fs, 10 * Gib), mode, null, CancellationToken.None));
        Assert.Equal(PackageProblem.Damaged, e.Problem);

        Assert.DoesNotContain(Directory.EnumerateFiles(drive, "*", SearchOption.AllDirectories), f => !f.EndsWith("ul.cfg"));
        Assert.Empty(UlCfgFile.Read(drive));
        Assert.Empty(DriveScanner.Scan(drive));
    }

    [Fact]
    public async Task Md5_of_a_package_is_the_md5_of_the_iso()
    {
        var iso = Iso(out _);
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(iso));
        Assert.Equal(expected, await GameHasher.Md5Async([Package("7z", iso)], null, CancellationToken.None));
    }

    [Theory]
    [InlineData("zip", CopyMode.WholeIso, TargetFileSystem.ExFat)]
    [InlineData("7z", CopyMode.WholeIso, TargetFileSystem.ExFat)]
    [InlineData("7z", CopyMode.Ul, TargetFileSystem.Fat32)]
    public async Task Cancelling_in_the_middle_of_a_copy_from_a_package_stops_it(string format, CopyMode mode, TargetFileSystem fs)
    {
        // Cancelled by position: when the first chunk (4 MiB of a 6 MB ISO) has been written, not by a clock.
        var iso = Iso(out _);
        var path = Package(format, iso);
        var disc = DiscInspector.Inspect(path);
        var drive = Drive();
        using var cts = new CancellationTokenSource();
        long cancelledAt = -1;
        var progress = new SyncProgress(p =>
        {
            if (cancelledAt < 0 && p.BytesDone > 0) { cancelledAt = p.BytesDone; cts.Cancel(); }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(drive, fs, 10 * Gib), mode, progress, cts.Token));

        Assert.InRange(cancelledAt, 1, iso.Length - 1);   // it really stopped in the middle
        Assert.Empty(Directory.GetFiles(drive, "*", SearchOption.AllDirectories));
        File.Delete(path);   // the package was closed
    }

    private sealed class SyncProgress(Action<CopyProgress> report) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) => report(value);
    }
}
