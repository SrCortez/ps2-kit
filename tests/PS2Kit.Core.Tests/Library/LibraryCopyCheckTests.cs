using PS2Kit.Core.Library;

namespace PS2Kit.Core.Tests.Library;

/// <summary>"Conferir as cópias do acervo": sums kept outside the library, read once while the file stays the same.</summary>
public sealed class LibraryCopyCheckTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-copies-" + Guid.NewGuid().ToString("N"));
    private string Acervo => Path.Combine(_tmp, "acervo");
    private string Store => Path.Combine(_tmp, "dados", "conferencia-acervo.json");
    private readonly List<string> _read = new();

    public LibraryCopyCheckTests() => Directory.CreateDirectory(Acervo);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private LibraryCopyCheck Check() => new(Store, (files, _, ct) =>
    {
        ct.ThrowIfCancellationRequested();
        lock (_read) _read.Add(files[0]);
        return Task.FromResult(new string('a', 31) + (char)('0' + _read.Count % 10));
    });

    private LibraryGame Put(string name, int bytes = 2048)
    {
        var path = Path.Combine(Acervo, name + ".iso");
        File.WriteAllBytes(path, new byte[bytes]);
        var f = new FileInfo(path);
        return new LibraryGame(path, name, f.Length, f.LastWriteTimeUtc, null, null, null);
    }

    [Fact]
    public async Task A_game_is_read_once_and_its_sum_is_kept_outside_the_library()
    {
        var a = Put("a");
        var b = Put("b");

        var first = await Check().RunAsync([a, b], null, CancellationToken.None);
        Assert.Equal(2, first.ReadNow);
        Assert.Equal(2, first.Sums.Count);
        Assert.True(File.Exists(Store));
        Assert.Equal(["a.iso", "b.iso"], Directory.GetFiles(Acervo).Select(Path.GetFileName).Order());

        var second = await Check().RunAsync([a, b], null, CancellationToken.None);
        Assert.Equal(0, second.ReadNow);
        Assert.Equal(2, second.Sums.Count);
        Assert.Equal(2, _read.Count);
        Assert.Equal(2, Check().Known([a, b]).Count);
    }

    [Fact]
    public async Task A_changed_file_is_read_again()
    {
        var a = Put("a");
        await Check().RunAsync([a], null, CancellationToken.None);

        var changed = Put("a", 4096);
        Assert.Empty(Check().Known([changed]));
        var again = await Check().RunAsync([changed], null, CancellationToken.None);
        Assert.Equal(1, again.ReadNow);
        Assert.Equal(4096, Assert.Single(again.Sums).SizeBytes);
    }

    [Fact]
    public async Task A_missing_game_is_a_failure_and_the_round_goes_on()
    {
        var gone = Put("sumiu");
        File.Delete(gone.Path);
        var b = Put("b");

        var report = await Check().RunAsync([gone, b], null, CancellationToken.None);
        Assert.Equal("sumiu", Assert.Single(report.Failures).Name);
        Assert.Single(report.Sums);
        Assert.False(report.Cancelled);
    }

    [Fact]
    public async Task A_cancelled_round_keeps_what_was_read()
    {
        var a = Put("a");
        var b = Put("b");
        using var cts = new CancellationTokenSource();
        var check = new LibraryCopyCheck(Store, (files, _, ct) =>
        {
            if (files[0] == b.Path) { cts.Cancel(); ct.ThrowIfCancellationRequested(); }
            return Task.FromResult(new string('b', 32));
        });

        var report = await check.RunAsync([a, b], null, cts.Token);
        Assert.True(report.Cancelled);
        Assert.Equal(a.Path, Assert.Single(report.Sums).Path);
        Assert.Single(Check().Known([a, b]));
    }

    [Fact]
    public async Task A_damaged_store_only_means_reading_again()
    {
        var a = Put("a");
        Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
        File.WriteAllText(Store, "{ isto não é json");

        Assert.Empty(Check().Known([a]));
        var report = await Check().RunAsync([a], null, CancellationToken.None);
        Assert.Equal(1, report.ReadNow);
    }

    [Fact]
    public async Task A_game_the_index_could_not_read_is_left_out()
    {
        var bad = Put("ruim") with { Problem = "Não é um disco de PS2." };
        var report = await Check().RunAsync([bad], null, CancellationToken.None);
        Assert.Empty(report.Sums);
        Assert.Empty(report.Failures);
        Assert.Empty(_read);
    }
}
