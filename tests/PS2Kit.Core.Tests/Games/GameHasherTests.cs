using System.Security.Cryptography;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Games;

public sealed class GameHasherTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-hash-" + Guid.NewGuid().ToString("N"));
    public GameHasherTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Put(string name, byte[] data)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, data);
        return p;
    }

    [Fact]
    public async Task Single_file_md5()
    {
        var p = Put("a.iso", "abc"u8.ToArray());
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", await GameHasher.Md5Async([p], null, CancellationToken.None));
    }

    [Fact]
    public async Task Ul_parts_hash_like_the_whole_iso()
    {
        var data = new byte[3 * 1024 * 1024];
        new Random(7).NextBytes(data);
        var parts = new[]
        {
            Put("p0", data[..(1024 * 1024 + 5)]),
            Put("p1", data[(1024 * 1024 + 5)..(2 * 1024 * 1024 + 99)]),
            Put("p2", data[(2 * 1024 * 1024 + 99)..]),
        };
        var expected = Convert.ToHexStringLower(MD5.HashData(data));
        Assert.Equal(expected, await GameHasher.Md5Async(parts, null, CancellationToken.None));
    }

    [Fact]
    public async Task Cancel_stops()
    {
        var p = Put("a.iso", new byte[3 * 1024 * 1024]);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GameHasher.Md5Async([p], null, cts.Token));
    }

    [Fact]
    public async Task Progress_ends_at_one()
    {
        var p = Put("a.iso", new byte[3 * 1024 * 1024 + 17]);
        double last = -1;
        await GameHasher.Md5Async([p], new SyncProgress(v => last = v), CancellationToken.None);
        Assert.Equal(1.0, last);
    }

    [Fact]
    public void Files_of_an_iso_is_its_path()
    {
        var g = new InstalledGame(new GameCode("SLUS_200.00"), "t", GameStorage.IsoDvd, "a.iso", 1, []);
        Assert.Equal(["a.iso"], GameHasher.FilesOf(_dir, g));
    }

    [Fact]
    public void Files_of_ps1_is_not_supported()
    {
        var g = new InstalledGame(null, "t", GameStorage.Ps1, "x.vcd", 1, []);
        Assert.Throws<NotSupportedException>(() => GameHasher.FilesOf(_dir, g));
    }

    [Fact]
    public void Files_of_ul_lists_the_parts_in_order()
    {
        var code = new GameCode("SLUS_200.00");
        var entry = new UlEntry("Foo", code, 2, DiscMedia.DVD);
        UlCfgFile.Add(_dir, entry);
        Put(entry.PartFileName(0), [1]);
        Put(entry.PartFileName(1), [2]);
        var g = new InstalledGame(code, "Foo", GameStorage.Ul, "", 2, []);
        Assert.Equal([Path.Combine(_dir, entry.PartFileName(0)), Path.Combine(_dir, entry.PartFileName(1))],
            GameHasher.FilesOf(_dir, g));
    }

    private const string IncompleteText = "Faltam partes deste jogo no pendrive, então não dá para conferir. Copie o jogo de novo.";

    [Fact]
    public void Files_of_ul_with_a_missing_middle_part_is_refused()
    {
        var code = new GameCode("SLUS_200.00");
        var entry = new UlEntry("Foo", code, 3, DiscMedia.DVD);
        UlCfgFile.Add(_dir, entry);
        Put(entry.PartFileName(0), [1]);
        Put(entry.PartFileName(2), [3]);
        var g = new InstalledGame(code, "Foo", GameStorage.Ul, "", 2, []);
        var e = Assert.Throws<PS2Kit.Core.Client.StickEditException>(() => GameHasher.FilesOf(_dir, g));
        Assert.Equal(IncompleteText, e.Message);
    }

    [Fact]
    public void Files_of_ul_without_code_or_entry_is_refused()
    {
        var noCode = new InstalledGame(null, "Foo", GameStorage.Ul, "", 2, []);
        var e = Assert.Throws<PS2Kit.Core.Client.StickEditException>(() => GameHasher.FilesOf(_dir, noCode));
        Assert.Equal(IncompleteText, e.Message);
        var noEntry = new InstalledGame(new GameCode("SLUS_200.00"), "Foo", GameStorage.Ul, "", 2, []);
        Assert.Throws<PS2Kit.Core.Client.StickEditException>(() => GameHasher.FilesOf(_dir, noEntry));
    }

    [Fact]
    public async Task Empty_list_is_refused() =>
        await Assert.ThrowsAsync<ArgumentException>(() => GameHasher.Md5Async([], null, CancellationToken.None));

    private sealed class SyncProgress(Action<double> a) : IProgress<double>
    {
        public void Report(double value) => a(value);
    }
}
