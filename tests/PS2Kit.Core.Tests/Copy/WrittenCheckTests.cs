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

    private sealed class Sync(List<CopyProgress> into) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) { lock (into) into.Add(value); }
    }
}
