using PS2Kit.Core.Capacity;

namespace PS2Kit.Core.Tests.Capacity;

public sealed class CapacityTesterTests
{
    private const long Mib = 1024 * 1024;
    private const long FileBytes = 10 * Mib;   // not a multiple of the fake's 8 MiB, on purpose

    private sealed class SyncProgress(Action<CapacityProgress> a) : IProgress<CapacityProgress>
    {
        public void Report(CapacityProgress value) => a(value);
    }

    private static CapacityTester Tester(ITestStore s, long margin = 0) => new(s, FileBytes, margin);

    private static IOException Win32(int code) => new($"erro {code}", unchecked((int)0x80070000) | code);

    private static Task<CapacityResult> Run(ITestStore s) => Tester(s).RunAsync(null, default);

    [Theory]
    [InlineData(BeyondEnd.Wrap)]
    [InlineData(BeyondEnd.Drop)]
    [InlineData(BeyondEnd.Stale)]
    public async Task Counterfeit_8_of_64_is_caught_and_measured(BeyondEnd beyondEnd)
    {
        var store = new FakeTestStore(64 * Mib, 8 * Mib, beyondEnd);
        Assert.Equal(new CapacityResult(false, 8 * Mib, 64 * Mib, false), await Run(store));
        Assert.Equal(0, store.FileCount);
    }

    [Fact]
    public async Task Good_drive_is_genuine_and_left_empty()
    {
        var store = new FakeTestStore(64 * Mib, 64 * Mib);
        Assert.Equal(new CapacityResult(true, 64 * Mib, 64 * Mib, false), await Run(store));
        Assert.Equal(7, store.Creates);
        Assert.Equal(0, store.FileCount);
    }

    [Fact]
    public async Task Everything_is_written_before_the_first_read()
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        bool read = false, wroteAfterRead = false;
        store.OnRead = _ => read = true;
        store.OnWrite = _ => wroteAfterRead |= read;
        Assert.True((await Run(store)).Genuine);
        Assert.True(read);
        Assert.False(wroteAfterRead);
    }

    [Fact]
    public async Task One_wrong_bit_fails_its_block()
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        bool done = false;
        store.OnRead = _ => { if (!done) store.Corrupt(13 * Mib + 777); done = true; };
        Assert.Equal(new CapacityResult(false, 23 * Mib, 24 * Mib, false), await Run(store));
    }

    [Fact]
    public async Task Data_left_by_an_earlier_run_is_not_accepted()
    {
        var store = new FakeTestStore(8 * Mib, 8 * Mib);
        Assert.True((await Run(store)).Genuine);
        store.IgnoreWrites = true;   // the medium keeps the valid data of the first run
        Assert.Equal(new CapacityResult(false, 0, 8 * Mib, false), await Run(store));
    }

    [Fact]
    public void Pattern_differs_by_run_by_block_and_every_512_bytes()
    {
        var seen = new HashSet<string>();
        var block = new byte[TestPattern.BlockBytes];
        foreach (var (seed, index) in new[] { (1UL, 0L), (1UL, 1L), (1UL, 65536L), (2UL, 0L) })
        {
            TestPattern.Fill(block, seed, index);
            for (int i = 0; i < block.Length; i += 512)
                Assert.True(seen.Add(Convert.ToHexString(block, i, 512)));
        }
        var again = new byte[TestPattern.BlockBytes];
        TestPattern.Fill(again, 2, 0);
        Assert.True(block.AsSpan().SequenceEqual(again));
    }

    [Fact]
    public async Task User_files_refuse_before_anything_is_written_or_deleted()
    {
        var store = new FakeTestStore(8 * Mib, 8 * Mib) { HasUserFiles = true };
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(store));
        Assert.Contains("O que fazer", e.Message);
        Assert.Equal((0, 0), (store.Creates, store.Deletes));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel_leaves_nothing_behind(bool writing)
    {
        using var cts = new CancellationTokenSource();
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        Action<long> cancel = at => { if (at >= 12 * Mib) cts.Cancel(); };
        if (writing) store.OnWrite = cancel; else store.OnRead = cancel;
        var r = await Tester(store).RunAsync(null, cts.Token);
        Assert.True(r.Cancelled);
        Assert.False(r.Genuine);
        Assert.Equal(writing ? WriteStop.Cancelled : WriteStop.Completed, r.WriteStop);
        Assert.Equal(0, store.FileCount);
        Assert.True(store.Creates > 0);
    }

    [Fact]
    public async Task Cancelled_before_starting_touches_nothing()
    {
        var store = new FakeTestStore(8 * Mib, 8 * Mib);
        var r = await Tester(store).RunAsync(null, new CancellationToken(true));
        Assert.Equal(new CapacityResult(false, 0, 0, true) { WriteStop = WriteStop.Cancelled }, r);
        Assert.Equal((0, 0), (store.Creates, store.Deletes));
    }

    [Fact]
    public async Task Margin_is_left_free_and_too_little_space_is_refused()
    {
        var store = new FakeTestStore(40 * Mib, 40 * Mib);
        Assert.Equal(24 * Mib, (await Tester(store, 16 * Mib).RunAsync(null, default)).TestedBytes);

        var small = new FakeTestStore(16 * Mib, 16 * Mib);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new CapacityTester(small).RunAsync(null, default));
        Assert.Equal(0, small.Creates);
    }

    [Theory]
    [InlineData(112)]
    [InlineData(39)]
    public async Task Disk_full_near_the_end_is_the_end_of_writing(int code)
    {
        var store = new FakeTestStore(40 * Mib, 40 * Mib);
        store.OnWrite = at => { if (at >= 38 * Mib) throw Win32(code); };
        Assert.Equal(new CapacityResult(true, 38 * Mib, 38 * Mib, false) { WriteStop = WriteStop.DiskFull }, await Run(store));
    }

    [Fact]
    public async Task Disk_full_too_early_is_reported_without_a_verdict()
    {
        var store = new FakeTestStore(40 * Mib, 40 * Mib);
        store.OnWrite = at => { if (at >= 37 * Mib) throw Win32(112); };
        await AssertNoVerdict(store);
    }

    [Fact]
    public async Task Media_error_while_writing_still_measures_what_was_written()
    {
        var store = new FakeTestStore(64 * Mib, 64 * Mib);
        store.OnWrite = at => { if (at >= 8 * Mib) throw Win32(1117); };
        Assert.Equal(new CapacityResult(false, 8 * Mib, 9 * Mib, false) { WriteStop = WriteStop.WriteError }, await Run(store));
    }

    [Fact]
    public async Task Read_errors_are_bad_blocks_and_do_not_abort()
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        store.OnRead = at => { if (at / Mib is 3 or 15) throw Win32(23); };
        Assert.Equal(new CapacityResult(false, 22 * Mib, 24 * Mib, false), await Run(store));
    }

    [Fact]
    public async Task A_file_that_does_not_open_counts_as_bad_and_the_others_are_read()
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        int n = 0;
        store.OnOpen = _ => { if (n++ == 1) throw Win32(1392); };
        Assert.Equal(new CapacityResult(false, 14 * Mib, 24 * Mib, false), await Run(store));
    }

    [Fact]
    public async Task Long_run_of_read_errors_stops_early()
    {
        var store = new FakeTestStore(64 * Mib, 64 * Mib);
        store.OnRead = at => { if (at >= 8 * Mib) throw Win32(1117); };
        Assert.Equal(new CapacityResult(false, 8 * Mib, 64 * Mib, false), await Run(store));
        Assert.Equal(8 + CapacityTester.MaxConsecutiveReadErrors, store.Reads);
    }

    [Theory]
    [InlineData(true, 1167)]
    [InlineData(false, 1167)]
    [InlineData(false, 433)]
    [InlineData(true, 19)]      // write protected: says nothing about the capacity
    [InlineData(false, 32)]     // file held by another program: same
    public async Task Drive_gone_or_outside_interference_has_no_verdict(bool writing, int code)
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        Action<long> fail = at => { if (at >= 12 * Mib) throw Win32(code); };
        if (writing) store.OnWrite = fail; else store.OnRead = fail;
        await AssertNoVerdict(store);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Drive_gone_behind_a_generic_error_has_no_verdict(bool writing)
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        Action<long> fail = at => { if (at >= 12 * Mib) { store.Gone = true; throw Win32(1117); } };
        if (writing) store.OnWrite = fail; else store.OnRead = fail;
        // The files stayed on the drive that was taken away, and that has to be said.
        Assert.NotNull(CapacityTester.GetCleanupError(await AssertNoVerdict(store, filesLeft: true)));
    }

    [Fact]
    public async Task Counterfeit_with_little_free_space_is_refused_instead_of_passing()
    {
        // Announces 64, holds 8, has 5 free: what fits in the 5 would come back perfect.
        await AssertRefused(new FakeTestStore(5 * Mib, 8 * Mib) { TotalBytes = 64 * Mib });
    }

    [Fact]
    public async Task Free_space_boundary_is_95_percent()
    {
        await AssertRefused(new FakeTestStore(303 * Mib, 8 * Mib) { TotalBytes = 320 * Mib });
        var enough = new FakeTestStore(304 * Mib, 8 * Mib) { TotalBytes = 320 * Mib };
        Assert.Equal(304 * Mib, (await Run(enough)).TestedBytes);
    }

    [Fact]
    public async Task Small_drive_has_an_allowance_but_at_least_half_is_always_tested()
    {
        // Default margin, 64 MiB drive whose file system took 16: accepted. One MiB less: refused.
        var ok = new FakeTestStore(48 * Mib, 48 * Mib) { TotalBytes = 64 * Mib };
        Assert.Equal(new CapacityResult(true, 32 * Mib, 32 * Mib, false), await new CapacityTester(ok).RunAsync(null, default));
        await AssertRefused(new FakeTestStore(47 * Mib, 47 * Mib) { TotalBytes = 64 * Mib }, 16 * Mib);
        // Empty, but the margin would leave only 8 of 24 tested.
        await AssertRefused(new FakeTestStore(24 * Mib, 24 * Mib), 16 * Mib);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Unknown_total_size_is_refused(long total) =>
        await AssertRefused(new FakeTestStore(64 * Mib, 64 * Mib) { TotalBytes = total });

    [Fact]
    public async Task Unknown_volume_serial_is_refused() =>
        await AssertRefused(new FakeTestStore(64 * Mib, 64 * Mib) { VolumeSerial = null });

    /// <summary>Margin 0 by default, so that a small fake is never refused just because of the margin.</summary>
    private static async Task AssertRefused(FakeTestStore store, long margin = 0)
    {
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Tester(store, margin).RunAsync(null, default));
        Assert.Contains("O que fazer", e.Message);
        Assert.Equal(0, store.Creates);
    }

    [Fact]
    public async Task Disk_full_that_leaves_less_than_the_minimum_has_no_verdict()
    {
        var store = new FakeTestStore(304 * Mib, 8 * Mib) { TotalBytes = 320 * Mib };
        store.OnWrite = at => { if (at >= 290 * Mib) throw Win32(112); };   // over 95% of the plan, under the minimum
        await AssertNoVerdict(store);
    }

    [Fact]
    public async Task Last_file_is_flushed_before_reading_when_the_disk_fills_up()
    {
        var store = new FakeTestStore(40 * Mib, 40 * Mib);
        bool full = false, flushed = false, readBefore = false;
        store.OnWrite = at => { if (at >= 38 * Mib) { full = true; throw Win32(112); } };
        store.OnFlush = () => flushed |= full;
        store.OnRead = _ => readBefore |= !flushed;
        Assert.True((await Run(store)).Genuine);
        Assert.True(flushed);
        Assert.False(readBefore);
    }

    [Theory]
    [InlineData(1117)]
    [InlineData(112)]
    public async Task Failed_flush_after_disk_full_is_a_write_error(int code)
    {
        var store = new FakeTestStore(40 * Mib, 40 * Mib);
        bool full = false;
        store.OnWrite = at => { if (at >= 38 * Mib) { full = true; throw Win32(112); } };
        store.OnFlush = () => { if (full) throw Win32(code); };
        var r = await Run(store);
        Assert.False(r.Genuine);
        Assert.Equal(WriteStop.WriteError, r.WriteStop);
    }

    [Theory]
    [InlineData(1005)]
    [InlineData(1006)]
    public async Task Volume_no_longer_recognised_has_its_own_text(int code)
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib) { OnRead = _ => throw Win32(code) };
        Assert.Contains("o Windows deixou de reconhecer o pendrive", (await AssertNoVerdict(store)).Message);
    }

    [Fact]
    public async Task Files_that_appear_before_the_first_write_are_also_refused()
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        store.OnDelete = () => store.HasUserFiles = true;
        await AssertRefused(store);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_drive_on_the_same_letter_has_no_verdict_and_is_not_touched(bool writing)
    {
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        Action<long> swap = at => { if (at == 9 * Mib) store.VolumeSerial = 7; };   // last block of the first file
        if (writing) store.OnWrite = swap; else store.OnRead = swap;
        store.OnOpen = name => { if (store.VolumeSerial == 7) throw new FileNotFoundException(name); };
        var e = await AssertNoVerdict(store, filesLeft: true);
        Assert.Contains("trocado", e.Message);
        Assert.NotNull(CapacityTester.GetCleanupError(e));
        Assert.Equal(1, store.Deletes);                  // only the one at the start
        Assert.Equal(writing ? 1 : 3, store.Creates);
    }

    private static async Task<IOException> AssertNoVerdict(FakeTestStore store, bool filesLeft = false)
    {
        var e = await Assert.ThrowsAsync<IOException>(() => Run(store));
        Assert.Contains("sem veredito", e.Message);
        Assert.DoesNotContain("falsificado", e.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(e.InnerException);
        Assert.Equal(filesLeft, store.FileCount > 0);
        return e;
    }

    [Fact]
    public async Task Cleanup_failure_is_surfaced_without_hiding_result_or_error()
    {
        var store = new FakeTestStore(8 * Mib, 8 * Mib) { DeleteError = new IOException("preso") };
        var r = await Run(store);
        Assert.True(r.Genuine);
        Assert.Contains("preso", r.CleanupError);

        store = new FakeTestStore(8 * Mib, 8 * Mib) { DeleteError = new IOException("preso") };
        store.OnRead = _ => throw Win32(1167);
        var e = await Assert.ThrowsAsync<IOException>(() => Run(store));
        Assert.Contains("sem veredito", e.Message);
        Assert.Contains("preso", CapacityTester.GetCleanupError(e));
    }

    [Fact]
    public async Task Unexpected_error_also_cleans_up_and_keeps_its_type()
    {
        var store = new FakeTestStore(8 * Mib, 8 * Mib);
        store.OnRead = _ => throw new FormatException("bug");
        await Assert.ThrowsAsync<FormatException>(() => Run(store));
        Assert.Equal(0, store.FileCount);
    }

    public static TheoryData<string> Endings => ["good", "cancelled", "no verdict", "refused", "unexpected", "cleanup"];

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task Pc_is_kept_awake_by_the_working_thread_until_the_end(string ending)
    {
        using var cts = new CancellationTokenSource();
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        int held = 0, workThread = 0;
        List<int> threads = [];
        store.OnRead = _ => workThread = Environment.CurrentManagedThreadId;
        store.OnDelete = () => Assert.True(store.HasUserFiles || held == 1); // the cleanup is also covered
        switch (ending)
        {
            case "cancelled": store.OnWrite = _ => cts.Cancel(); break;
            case "no verdict": store.OnWrite = _ => throw Win32(1167); break;
            case "refused": store.HasUserFiles = true; break;
            case "unexpected": store.OnWrite = _ => throw new InvalidCastException(); break;
            case "cleanup": store.DeleteError = new IOException("x"); break;
        }
        var tester = new CapacityTester(store, FileBytes, 0, () =>
        {
            held++;
            threads.Add(Environment.CurrentManagedThreadId);
            return new Ended(() =>
            {
                held--;
                threads.Add(Environment.CurrentManagedThreadId);
            });
        });
        var error = await Record.ExceptionAsync(() => tester.RunAsync(null, cts.Token));
        Assert.Equal(ending is "no verdict" or "refused" or "unexpected", error is not null);
        Assert.Equal(0, held);
        Assert.Equal(2, threads.Count);
        Assert.Equal(threads[0], threads[1]);
        if (ending is "good" or "cleanup") Assert.Equal(workThread, threads[0]);
    }

    private sealed class Ended(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    [Fact]
    public async Task Progress_goes_through_the_three_stages_and_reaches_the_total()
    {
        var seen = new List<CapacityProgress>();
        var store = new FakeTestStore(24 * Mib, 24 * Mib);
        await Tester(store).RunAsync(new SyncProgress(seen.Add), default);
        Assert.Equal([CapacityStage.Writing, CapacityStage.Reading, CapacityStage.Cleaning],
            seen.Select(p => p.Stage).Distinct());
        foreach (var stage in seen.GroupBy(p => p.Stage))
            Assert.Equal((24 * Mib, 24 * Mib), (stage.Last().BytesDone, stage.Last().BytesTotal));
    }
}
