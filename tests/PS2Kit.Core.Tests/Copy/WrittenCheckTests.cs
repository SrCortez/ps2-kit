using System.Security.Cryptography;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Copy;

/// <summary>The read-back after a copy: what the drive kept must be what was sent.</summary>
public sealed class WrittenCheckTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ps2kit-written-").FullName;

    public void Dispose()
    {
        WrittenCheck.OpenForTest.Value = null;
        WrittenCheck.SkipForTest.Value = null;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Source(int size, int seed = 7)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        var path = Path.Combine(_dir, "source.bin");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>A drive that answers the read with one byte changed at <paramref name="at"/>.</summary>
    private static Func<string, Stream> Lying(long at) => path =>
    {
        var bytes = File.ReadAllBytes(path);
        if (at < bytes.Length) bytes[at] ^= 0xFF;
        return new MemoryStream(bytes);
    };

    [Fact]
    public async Task With_the_check_switched_off_nothing_is_read_back_and_a_lying_drive_goes_unnoticed()
    {
        var file = Source(4096);
        var sha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
        var opened = 0;
        WrittenCheck.OpenForTest.Value = path => { opened++; return Lying(10)(path); };

        WrittenCheck.SkipForTest.Value = true;
        await WrittenCheck.VerifyAsync(file, sha, null, CancellationToken.None);
        Assert.Equal(0, opened);

        WrittenCheck.SkipForTest.Value = false;
        await Assert.ThrowsAsync<WriteNotKeptException>(() => WrittenCheck.VerifyAsync(file, sha, null, CancellationToken.None));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4096)]
    [InlineData(5 * 1024 * 1024 + 123)]   // not a multiple of the sector, more than one buffer
    public async Task A_copy_the_drive_kept_passes_and_reports_the_check(int size)
    {
        var src = Source(size);
        var dst = Path.Combine(_dir, "copy.bin");
        var stages = new List<CopyProgress>();
        var sha = await GameCopier.CopyBytesAsync(src, dst, size, new Sync(stages), "Copiando", CancellationToken.None);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(src))), sha);
        Assert.Equal(File.ReadAllBytes(src), File.ReadAllBytes(dst));
        var last = stages[^1];
        Assert.Equal(Texts.WrittenCheck_Stage, last.Stage);
        Assert.Equal(size, last.BytesDone);
        Assert.Equal(size, last.BytesTotal);
    }

    [Fact]
    public async Task A_copy_the_drive_did_not_keep_is_refused()
    {
        var src = Source(300_000);
        var dst = Path.Combine(_dir, "copy.bin");
        WrittenCheck.OpenForTest.Value = Lying(123_456);
        var e = await Assert.ThrowsAsync<WriteNotKeptException>(() =>
            GameCopier.CopyBytesAsync(src, dst, 300_000, null, "Copiando", CancellationToken.None));
        Assert.Equal(WriteNotKeptException.Text, e.Message);
    }

    [Fact]
    public async Task Without_verify_the_copy_is_not_read_back()
    {
        var src = Source(10_000);
        var dst = Path.Combine(_dir, "copy.bin");
        WrittenCheck.OpenForTest.Value = _ => throw new InvalidOperationException("must not be read back");
        await GameCopier.CopyBytesAsync(src, dst, 10_000, null, "Copiando", CancellationToken.None, verify: false);
        Assert.True(File.Exists(dst));
    }

    [Fact]
    public async Task The_game_file_is_not_left_on_the_drive_when_the_check_fails()
    {
        var src = Source(200_000);
        var final = Path.Combine(_dir, "DVD", "game.iso");
        WrittenCheck.OpenForTest.Value = Lying(0);
        await Assert.ThrowsAsync<WriteNotKeptException>(() =>
            GameCopier.CopyIsoFileAsync(src, final, TargetFileSystem.ExFat, null, null, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "DVD")));
    }

    [Fact]
    public async Task A_game_in_parts_is_not_registered_when_one_part_was_not_kept()
    {
        const int mib = 1024 * 1024;
        var iso = Source(2 * mib + mib / 2);
        var root = Directory.CreateDirectory(Path.Combine(_dir, "stick")).FullName;
        var disc = new DiscInfo(new GameCode("SLUS_203.12"), DiscMedia.DVD, new FileInfo(iso).Length, true, iso);

        // Only the second part comes back wrong.
        WrittenCheck.OpenForTest.Value = path => path.EndsWith(".01.part", StringComparison.Ordinal)
            ? Lying(5)(path) : new MemoryStream(File.ReadAllBytes(path));
        await Assert.ThrowsAsync<WriteNotKeptException>(() =>
            new UlSplitter(mib).SplitAsync(disc, "Jogo", root, new Sync([]), CancellationToken.None));
        Assert.Empty(Directory.GetFileSystemEntries(root));

        WrittenCheck.OpenForTest.Value = null;
        var entry = await new UlSplitter(mib).SplitAsync(disc, "Jogo", root, new Sync([]), CancellationToken.None);
        Assert.Equal(3, entry.Parts);
        Assert.True(File.Exists(Path.Combine(root, "ul.cfg")));
    }

    [Fact]
    public async Task Verify_names_the_file_that_differs_among_several()
    {
        var a = Path.Combine(_dir, "a"); var b = Path.Combine(_dir, "b");
        File.WriteAllBytes(a, [1, 2, 3]); File.WriteAllBytes(b, [4, 5, 6]);
        string Sha(string p) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));
        await WrittenCheck.VerifyAsync([(a, Sha(a)), (b, Sha(b))], null, CancellationToken.None);
        await Assert.ThrowsAsync<WriteNotKeptException>(() =>
            WrittenCheck.VerifyAsync([(a, Sha(a)), (b, Sha(a))], null, CancellationToken.None));
    }

    [Fact]
    public async Task Verify_stops_when_cancelled()
    {
        var a = Path.Combine(_dir, "a");
        File.WriteAllBytes(a, new byte[100_000]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WrittenCheck.VerifyAsync(a, "00", null, cts.Token));
    }

    // ---- the small files and the PS1 games go through the same read-back ----

    private static byte[] Elf(string tag) => [0x7F, 0x45, 0x4C, 0x46, .. System.Text.Encoding.ASCII.GetBytes(tag)];

    private PS2Kit.Core.Apps.AppPackage Pack(string id, params (string Name, byte[] Data)[] files)
    {
        var map = new Dictionary<string, string>();
        foreach (var (n, d) in files)
        {
            var path = Path.Combine(_dir, id + "-" + n);
            File.WriteAllBytes(path, d);
            map[n] = path;
        }
        return new PS2Kit.Core.Apps.AppPackage(id, "v", null, map, false);
    }

    [Fact]
    public async Task An_app_the_drive_did_not_keep_is_not_installed()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "stick")).FullName;
        var recipe = PS2Kit.Core.Apps.AppRecipeSet.LoadDefault().Get("opl");
        var pkg = Pack("opl", recipe.Files.Select(n => (n, Elf("v1"))).ToArray());

        WrittenCheck.OpenForTest.Value = Lying(2);
        await Assert.ThrowsAsync<WriteNotKeptException>(() =>
            PS2Kit.Core.Apps.AppInstaller.InstallAsync(root, recipe, pkg, default));
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));

        WrittenCheck.OpenForTest.Value = null;
        var folder = await PS2Kit.Core.Apps.AppInstaller.InstallAsync(root, recipe, pkg, default);
        Assert.Equal(Elf("v1"), File.ReadAllBytes(Path.Combine(folder, "OPNPS2LD.ELF")));
    }

    [Fact]
    public async Task A_memory_card_kit_the_drive_did_not_keep_is_refused_and_leaves_nothing()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "stick")).FullName;
        var opl = Pack("opl", ("OPNPS2LD.ELF", Elf("o")));
        var wl = Pack("wlaunchelf", ("BOOT.ELF", Elf("w")));

        WrittenCheck.OpenForTest.Value = Lying(1);
        var e = await Assert.ThrowsAsync<PS2Kit.Core.Client.StickEditException>(() =>
            PS2Kit.Core.Apps.OplKit.WriteAsync(root, opl, wl, null, default, PS2Kit.Core.Apps.OplLanguage.Portuguese));
        Assert.Equal(WriteNotKeptException.Text, e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public async Task A_ps1_game_the_drive_did_not_keep_leaves_no_vcd()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "stick")).FullName;
        string Asset(string name)
        {
            var p = Path.Combine(_dir, name);
            File.WriteAllText(p, "conteudo de " + name);
            return p;
        }
        var assets = new PS2Kit.Core.Ps1.Ps1AssetSet(Asset("POPSTARTER.ELF"), Asset("POPS_IOX.PAK"), Asset("usbd.irx"), Asset("usbhdfsd.irx"));
        var vcd = Source(PS2Kit.Core.Ps1.VcdHeader.SectorSize * 40, seed: 3);
        var disc = new PS2Kit.Core.Ps1.Ps1Disc(1, PS2Kit.Core.Ps1.Ps1SourceKind.Vcd, vcd, new FileInfo(vcd).Length, DateTime.UtcNow);
        var game = new PS2Kit.Core.Ps1.Ps1Game(vcd, "Jogo", PS2Kit.Core.Ps1.Ps1Names.OplTitle("Jogo"), [disc], new GameCode("SLUS_007.94"), null);

        // Only the VCD comes back wrong.
        WrittenCheck.OpenForTest.Value = path => path.EndsWith(".VCD.part", StringComparison.OrdinalIgnoreCase)
            ? Lying(1000)(path) : new MemoryStream(File.ReadAllBytes(path));
        await Assert.ThrowsAsync<WriteNotKeptException>(() =>
            PS2Kit.Core.Ps1.Ps1Installer.InstallAsync(game, root, assets, _ => 1, null, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "POPS")));
        Assert.False(Directory.Exists(Path.Combine(root, "APPS")));

        WrittenCheck.OpenForTest.Value = null;
        await PS2Kit.Core.Ps1.Ps1Installer.InstallAsync(game, root, assets, _ => 1, null, CancellationToken.None);
        Assert.Equal(File.ReadAllBytes(vcd), File.ReadAllBytes(Directory.GetFiles(Path.Combine(root, "POPS"), "*.VCD").Single()));
    }

    private sealed class Sync(List<CopyProgress> into) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) { lock (into) into.Add(value); }
    }
}
