using System.Security.Cryptography;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Cso;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Tests.Games;
using PS2Kit.Core.Ul;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Tests.Cso;

/// <summary>A .cso is one more source of a game: read as the ISO inside it, never copied as it is.</summary>
public sealed class CsoAsGameTests : IDisposable
{
    private const long Gib = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-cso-" + Guid.NewGuid().ToString("N"));

    public CsoAsGameTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>A PS2 ISO (with a big random file, so the copy has several buffers) and the same ISO as .cso.</summary>
    private (string Iso, string Cso) Pair(string code = "SLUS_203.12")
    {
        var iso = GameSourceTests.MakeIso(Path.Combine(_dir, "src"), code);
        var cso = Path.Combine(_dir, "src", "jogo.cso");
        File.WriteAllBytes(cso, TestCso.Make(File.ReadAllBytes(iso), rawBlocks: i => i % 5 == 0));
        return (iso, cso);
    }

    internal static string WriteCso(string isoPath, string csoPath)
    {
        File.WriteAllBytes(csoPath, TestCso.Make(File.ReadAllBytes(isoPath), blockSize: 4096));
        return csoPath;
    }

    [Fact]
    public void Cso_is_its_own_kind()
    {
        Assert.Equal(SourceKind.Cso, GameSource.KindOf("a.CSO"));
        Assert.Contains(".cso", GameSource.Extensions);
    }

    [Fact]
    public void Cso_opens_as_the_iso()
    {
        var (iso, cso) = Pair();
        using var s = GameSource.OpenIso(cso);
        var all = new byte[s.Length];
        s.ReadExactly(all);
        Assert.Equal(File.ReadAllBytes(iso), all);
    }

    [Fact]
    public void Only_iso_bin_cue_and_discs_are_not_wrapped()
    {
        Assert.False(GameSource.IsWrapped(SourceKind.Iso));
        Assert.False(GameSource.IsWrapped(SourceKind.BinCue));
        Assert.False(GameSource.IsWrapped(SourceKind.OpticalDrive));
        Assert.True(GameSource.IsWrapped(SourceKind.Zso));
        Assert.True(GameSource.IsWrapped(SourceKind.Cso));
    }

    [Fact]
    public void Reads_the_code_of_a_cso()
    {
        var (iso, cso) = Pair();
        var a = DiscInspector.Inspect(iso);
        var b = DiscInspector.Inspect(cso);
        Assert.Equal(a.Code, b.Code);
        Assert.Equal(a.SizeBytes, b.SizeBytes);
        Assert.Equal(SourceKind.Cso, b.Source);
        Assert.Equal(cso, b.IsoPath);
    }

    [Fact]
    public void A_damaged_cso_says_what_to_do()
    {
        var p = Path.Combine(_dir, "ruim.cso");
        File.WriteAllBytes(p, "CISO"u8.ToArray().Concat(new byte[5000]).ToArray());
        var e = Assert.Throws<InvalidIsoException>(() => DiscInspector.Inspect(p));
        Assert.Equal(InvalidCsoException.DamagedText, e.Message);
        Assert.IsType<InvalidCsoException>(e.InnerException);
        File.Delete(p);   // the file was released
    }

    [Fact]
    public void A_cso_with_a_broken_block_says_what_to_do()
    {
        var (_, cso) = Pair();
        var bytes = File.ReadAllBytes(cso);
        // Block 16 holds the volume descriptor: garble its compressed data.
        uint e16 = BitConverter.ToUInt32(bytes, 24 + 16 * 4) & 0x7FFFFFFF;
        for (int i = 0; i < 20; i++) bytes[e16 + i] = 0xFF;
        File.WriteAllBytes(cso, bytes);
        var e = Assert.Throws<InvalidIsoException>(() => DiscInspector.Inspect(cso));
        Assert.Equal(InvalidCsoException.DamagedText, e.Message);
    }

    [Fact]
    public async Task Md5_of_a_cso_is_the_md5_of_the_iso()
    {
        var (iso, cso) = Pair();
        var expected = Convert.ToHexStringLower(MD5.HashData(File.ReadAllBytes(iso)));
        Assert.Equal(expected, await GameHasher.Md5Async([cso], null, CancellationToken.None));
    }

    [Fact]
    public void IsoLength_of_a_cso_is_the_iso_size()
    {
        var (iso, cso) = Pair();
        Assert.Equal(new FileInfo(iso).Length, GameHasher.IsoLength(cso));
        Assert.NotEqual(new FileInfo(cso).Length, GameHasher.IsoLength(cso));
    }

    private string Drive()
    {
        var d = Path.Combine(_dir, "drive");
        Directory.CreateDirectory(d);
        return d;
    }

    private static void NoCsoOnTheStick(string drive)
    {
        foreach (var f in Directory.EnumerateFiles(drive, "*", SearchOption.AllDirectories))
        {
            using var s = File.OpenRead(f);
            var head = new byte[4];
            int n = s.ReadAtLeast(head, 4, throwOnEndOfStream: false);
            Assert.False(n == 4 && head.AsSpan().SequenceEqual("CISO"u8), f);
            Assert.False(f.EndsWith(".cso", StringComparison.OrdinalIgnoreCase), f);
        }
    }

    [Fact]
    public async Task Cso_is_written_as_iso()
    {
        var (iso, cso) = Pair();
        var disc = DiscInspector.Inspect(cso);
        var drive = Drive();
        var r = await new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(drive, TargetFileSystem.ExFat, 10 * Gib),
            CopyMode.WholeIso, null, CancellationToken.None);
        Assert.EndsWith(".iso", r.FinalPath);
        Assert.Equal(File.ReadAllBytes(iso), File.ReadAllBytes(r.FinalPath));
        NoCsoOnTheStick(drive);
    }

    [Fact]
    public async Task Cso_is_written_as_ul_parts()
    {
        var (iso, cso) = Pair();
        var disc = DiscInspector.Inspect(cso);
        var drive = Drive();
        await new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(drive, TargetFileSystem.Fat32, 10 * Gib),
            CopyMode.Ul, null, CancellationToken.None);
        var entry = Assert.Single(UlCfgFile.Read(drive));
        var joined = Enumerable.Range(0, entry.Parts).SelectMany(i => File.ReadAllBytes(Path.Combine(drive, entry.PartFileName(i)))).ToArray();
        Assert.Equal(File.ReadAllBytes(iso), joined);
        NoCsoOnTheStick(drive);
    }

    [Fact]
    public async Task Cso_is_written_as_zso()
    {
        var (iso, cso) = Pair();
        var disc = DiscInspector.Inspect(cso);
        var drive = Drive();
        var r = await new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(drive, TargetFileSystem.ExFat, 10 * Gib),
            CopyMode.Zso, null, CancellationToken.None);
        Assert.EndsWith(".zso", r.FinalPath);
        using var z = new ZsoReadStream(File.OpenRead(r.FinalPath), leaveOpen: false);
        var all = new byte[z.Length];
        z.ReadExactly(all);
        Assert.Equal(File.ReadAllBytes(iso), all);
        NoCsoOnTheStick(drive);
    }
}
