using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Tests.Disks;

/// <summary>Only a fake underneath: no disk of this PC is listed.</summary>
public sealed class OneReadingCatalogTests
{
    private sealed class Fake(Func<IReadOnlyList<DiskInfo>> list) : IDiskCatalog
    {
        public int Reads;

        public IReadOnlyList<DiskInfo> List()
        {
            Interlocked.Increment(ref Reads);
            return list();
        }
    }

    [Fact]
    public async Task Reading_that_hangs_fails_in_time_and_is_never_repeated_meanwhile()
    {
        using var gate = new ManualResetEventSlim();
        var fake = new Fake(() => { gate.Wait(); return []; });
        var catalog = new OneReadingCatalog(fake, TimeSpan.FromMilliseconds(100));
        try
        {
            for (var i = 0; i < 4; i++)
                await Assert.ThrowsAsync<IOException>(() => Task.Run(catalog.List).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(1, fake.Reads);
        }
        finally { gate.Set(); }

        // Windows answered again: so does the list, with a new reading.
        IReadOnlyList<DiskInfo>? now = null;
        // The reading that hung ends on its own thread a moment after the gate opens: 50 tries with no pause lost that race
        // on a busy machine now and then. Tries for up to 10 s instead.
        SpinWait.SpinUntil(() =>
        {
            try { now = catalog.List(); return true; } catch (IOException) { return false; }
        }, TimeSpan.FromSeconds(10));
        Assert.NotNull(now);
        // At least one new reading: on a busy machine one of them may pass the 100 ms limit and be asked for again.
        Assert.True(fake.Reads >= 2, $"leituras: {fake.Reads}");
    }

    [Fact]
    public void Every_call_reads_again()
    {
        var fake = new Fake(() => []);
        var catalog = new OneReadingCatalog(fake, TimeSpan.FromSeconds(10));
        catalog.List();
        catalog.List();
        Assert.Equal(2, fake.Reads);
    }

    [Fact]
    public void Error_of_the_reading_comes_out_as_it_is_and_frees_the_turn()
    {
        var error = new IOException("O Windows não conseguiu listar os discos.");
        var catalog = new OneReadingCatalog(new Fake(() => throw error), TimeSpan.FromSeconds(10));
        Assert.Same(error, Assert.Throws<IOException>(catalog.List));
        Assert.Same(error, Assert.Throws<IOException>(catalog.List));
    }
}
