using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Games;
using PS2Kit.Core.Tests.Packages;
using PS2Kit.Core.Tests.TestIso;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Copy;

/// <summary>
/// The source was swapped between reading the list and copying (a bigger ISO under the same name): the copy is refused
/// before anything is written, in every mode, so a cut copy is never registered as complete.
/// </summary>
public sealed class SourceChangedTests : IDisposable
{
    private const long Gib = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-srcchanged-" + Guid.NewGuid().ToString("N"));

    public SourceChangedTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private byte[] Iso(int dataMb, string name)
    {
        var data = new byte[dataMb * 1024 * 1024];
        new Random(dataMb).NextBytes(data);
        var cnf = Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\SLUS_203.12;1\r\nVER = 1.00\r\n");
        return File.ReadAllBytes(new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).AddRootFile("SLUS_203.12", new byte[16])
            .AddRootFile("DATA.BIN", data).Build(Path.Combine(_dir, name)));
    }

    private string Drive(string name)
    {
        var d = Path.Combine(_dir, "drive-" + name);
        Directory.CreateDirectory(d);
        return d;
    }

    private static async Task Refused(DiscInfo disc, CopyMode mode, string drive, TargetFileSystem fs)
    {
        var e = await Assert.ThrowsAsync<SourceChangedException>(() =>
            new GameCopier().CopyAsync(disc, "Jogo", new DriveTarget(drive, fs, 10 * Gib), mode, null, CancellationToken.None));
        Assert.Equal(SourceChangedException.Text, e.Message);
        Assert.Empty(Directory.GetFiles(drive, "*", SearchOption.AllDirectories)); // no part, no ul.cfg
    }

    [Theory]
    [InlineData(CopyMode.WholeIso, TargetFileSystem.ExFat)]
    [InlineData(CopyMode.Ul, TargetFileSystem.Fat32)]
    [InlineData(CopyMode.Zso, TargetFileSystem.ExFat)]
    public async Task A_loose_iso_that_grew_is_refused(CopyMode mode, TargetFileSystem fs)
    {
        var path = Path.Combine(_dir, "solta.iso");
        File.WriteAllBytes(path, Iso(1, "a"));
        var disc = DiscInspector.Inspect(path);
        File.WriteAllBytes(path, Iso(3, "b"));   // same name, bigger ISO
        await Refused(disc, mode, Drive("iso-" + mode), fs);
    }

    [Theory]
    [InlineData(CopyMode.WholeIso, TargetFileSystem.ExFat)]
    [InlineData(CopyMode.Ul, TargetFileSystem.Fat32)]
    [InlineData(CopyMode.Zso, TargetFileSystem.ExFat)]
    public async Task A_package_swapped_for_a_bigger_iso_is_refused(CopyMode mode, TargetFileSystem fs)
    {
        var src = Path.Combine(_dir, "src");
        var zip = TestPackages.Zip(src, "jogo.zip", System.IO.Compression.CompressionLevel.Fastest, ("jogo.iso", Iso(1, "a")));
        var disc = DiscInspector.Inspect(zip);
        File.Delete(zip);
        TestPackages.Zip(src, "jogo.zip", System.IO.Compression.CompressionLevel.Fastest, ("jogo.iso", Iso(3, "b")));
        await Refused(disc, mode, Drive("zip-" + mode), fs);
    }

    [Fact]
    public async Task A_zso_swapped_for_a_bigger_one_is_refused_even_when_copied_as_it_is()
    {
        var a = Path.Combine(_dir, "a.iso");
        File.WriteAllBytes(a, Iso(1, "a"));
        var b = Path.Combine(_dir, "b.iso");
        File.WriteAllBytes(b, Iso(3, "b"));
        var zso = Path.Combine(_dir, "jogo.zso");
        await GameSourceTests.MakeZso(a, zso);
        var disc = DiscInspector.Inspect(zso);
        File.Delete(zso);
        await GameSourceTests.MakeZso(b, zso);
        await Refused(disc, CopyMode.Zso, Drive("zso"), TargetFileSystem.ExFat);
    }

    [Fact]
    public async Task An_unchanged_source_still_copies()
    {
        var path = Path.Combine(_dir, "igual.iso");
        File.WriteAllBytes(path, Iso(1, "a"));
        var disc = DiscInspector.Inspect(path);
        var drive = Drive("igual");
        await new UlSplitter().SplitAsync(disc, "Jogo", drive, new Progress<CopyProgress>(), CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(drive, "ul.cfg")));
    }
}
