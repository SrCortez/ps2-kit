using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Tests.TestIso;
using PS2Kit.Core.Ul;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Tests.Games;

public sealed class GameSourceTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-source-" + Guid.NewGuid().ToString("N"));
    private const long Gib = 1024L * 1024 * 1024;

    public GameSourceTests() => Directory.CreateDirectory(_tmp);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { /* best effort */ } }

    internal static string MakeIso(string dir, string code)
    {
        var cnf = Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\" + code + ";1\r\nVER = 1.00\r\n");
        return new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).AddRootFile(code, new byte[16]).Build(dir);
    }

    /// <summary>Writes the compressed form of <paramref name="isoPath"/> to <paramref name="zsoPath"/>.</summary>
    internal static async Task MakeZso(string isoPath, string zsoPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(zsoPath)!);
        await using var input = File.OpenRead(isoPath);
        await using var output = File.Create(zsoPath);
        await ZsoWriter.WriteAsync(input, output, 4_294_967_295L, null, CancellationToken.None);
    }

    private async Task<(string Iso, string Zso)> Pair(string code = "SLUS_203.12")
    {
        var iso = MakeIso(Path.Combine(_tmp, "src"), code);
        var zso = Path.Combine(_tmp, "z", "game.zso");
        await MakeZso(iso, zso);
        return (iso, zso);
    }

    [Fact]
    public void KindOf_by_extension()
    {
        Assert.Equal(SourceKind.Iso, GameSource.KindOf("a.ISO"));
        Assert.Equal(SourceKind.Zso, GameSource.KindOf("b.zso"));
        Assert.Equal(SourceKind.BinCue, GameSource.KindOf("c.cue"));
        Assert.Equal(SourceKind.BinCue, GameSource.KindOf("d.bin"));
    }

    [Fact]
    public void OpenIso_of_unknown_extension_is_not_supported() =>
        Assert.Throws<NotSupportedException>(() => GameSource.OpenIso(Path.Combine(_tmp, "x.txt")));

    [Fact]
    public async Task Inspect_reads_code_from_zso()
    {
        var (iso, zso) = await Pair();
        var a = DiscInspector.Inspect(iso);
        var b = DiscInspector.Inspect(zso);
        Assert.Equal(a.Code, b.Code);
        Assert.Equal(a.Media, b.Media);
        Assert.Equal(a.SizeBytes, b.SizeBytes);
        Assert.Equal(SourceKind.Zso, b.Source);
        Assert.Equal(SourceKind.Iso, a.Source);
        Assert.Equal(zso, b.IsoPath);
    }

    [Fact]
    public void Inspect_bad_zso_is_InvalidIso()
    {
        var p = Path.Combine(_tmp, "bad.zso");
        File.WriteAllBytes(p, new byte[5000]);
        Assert.Throws<InvalidIsoException>(() => DiscInspector.Inspect(p));
        File.Delete(p);   // proves the file was released
    }

    /// <summary>A .zso with a good header and index whose block 16 (the ISO's volume descriptor) is garbage.</summary>
    private async Task<string> DamagedZso()
    {
        var (_, zso) = await Pair();
        var bytes = File.ReadAllBytes(zso);
        uint a = BitConverter.ToUInt32(bytes, 24 + 4 * 16), b = BitConverter.ToUInt32(bytes, 24 + 4 * 17);
        Assert.Equal(0u, a & 0x80000000u);   // block 16 is stored compressed
        Assert.Equal(0, bytes[21]);          // align 0: positions are plain byte offsets
        for (uint i = a; i < b; i++) bytes[i] = 0xFF;
        var bad = Path.Combine(_tmp, "damaged", "game.zso");
        Directory.CreateDirectory(Path.GetDirectoryName(bad)!);
        File.WriteAllBytes(bad, bytes);
        return bad;
    }

    [Fact]
    public async Task Inspect_zso_with_damaged_block_is_InvalidIso()
    {
        var bad = await DamagedZso();
        Assert.Throws<InvalidIsoException>(() => DiscInspector.Inspect(bad));
        File.Delete(bad);   // released
    }

    [Fact]
    public async Task Scanner_lists_damaged_zso_without_code()
    {
        var bad = await DamagedZso();
        var root = Path.Combine(_tmp, "drive2");
        Directory.CreateDirectory(Path.Combine(root, "DVD"));
        File.Copy(bad, Path.Combine(root, "DVD", "Jogo.zso"));

        var game = Assert.Single(DriveScanner.Scan(root));
        Assert.Null(game.Code);
    }

    [Fact]
    public async Task Md5_of_damaged_zso_throws_InvalidZso()
    {
        var bad = await DamagedZso();
        await Assert.ThrowsAsync<InvalidZsoException>(() => GameHasher.Md5Async([bad], null, CancellationToken.None));
    }

    [Fact]
    public async Task Scanner_reads_code_of_free_named_zso()
    {
        var (_, zso) = await Pair();
        var root = Path.Combine(_tmp, "drive");
        Directory.CreateDirectory(Path.Combine(root, "DVD"));
        File.Copy(zso, Path.Combine(root, "DVD", "Jogo.zso"));

        var game = Assert.Single(DriveScanner.Scan(root));
        Assert.Equal("SLUS_203.12", game.Code!.Value.Value);
    }

    [Fact]
    public async Task Md5_of_zso_equals_md5_of_iso()
    {
        var (iso, zso) = await Pair();
        var expected = Convert.ToHexStringLower(MD5.HashData(File.ReadAllBytes(iso)));
        Assert.Equal(expected, await GameHasher.Md5Async([zso], null, CancellationToken.None));
        Assert.Equal(expected, await GameHasher.Md5Async([iso], null, CancellationToken.None));
    }

    [Fact]
    public async Task Copy_from_zso_writes_iso()
    {
        var (iso, zso) = await Pair();
        var disc = DiscInspector.Inspect(zso);
        var root = Path.Combine(_tmp, "stick");
        Directory.CreateDirectory(root);
        var target = new DriveTarget(root, TargetFileSystem.ExFat, 50 * Gib);

        var result = await new GameCopier().CopyAsync(disc, "Jogo", target, CopyMode.WholeIso, null, CancellationToken.None);

        Assert.EndsWith(".iso", result.FinalPath);
        Assert.Equal(File.ReadAllBytes(iso), File.ReadAllBytes(result.FinalPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(result.FinalPath)!, "*.part"));
    }

    [Fact]
    public async Task Split_from_zso_writes_ul_parts()
    {
        var (iso, zso) = await Pair();
        var disc = DiscInspector.Inspect(zso);
        var root = Path.Combine(_tmp, "stick-ul");
        Directory.CreateDirectory(root);

        var entry = await new UlSplitter().SplitAsync(disc, "Jogo", root, new Progress<CopyProgress>(), CancellationToken.None);

        var joined = new List<byte>();
        for (int i = 0; i < entry.Parts; i++) joined.AddRange(File.ReadAllBytes(Path.Combine(root, entry.PartFileName(i))));
        Assert.Equal(File.ReadAllBytes(iso), joined.ToArray());
    }
}
