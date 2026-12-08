using PS2Kit.App.Progress;

namespace PS2Kit.App.Tests;

/// <summary>The time left: nothing before 3 s, the right time at a steady speed, and the three ways the text is written.</summary>
public sealed class ProgressEtaTests
{
    private TimeSpan _now = TimeSpan.Zero;

    private ProgressEta Eta() => new(() => _now);

    private void Tick(ProgressEta eta, int seconds, long done, long total)
    {
        _now = TimeSpan.FromSeconds(seconds);
        eta.Report(done, total);
    }

    [Fact]
    public void Says_nothing_before_three_seconds_even_with_a_speed()
    {
        var eta = Eta();
        Tick(eta, 0, 0, 10_000);
        Tick(eta, 1, 1_000, 10_000);
        Tick(eta, 2, 2_000, 10_000);

        Assert.NotNull(eta.BytesPerSecond);
        Assert.Null(eta.Remaining);
    }

    [Fact]
    public void Steady_speed_gives_the_right_time_after_three_seconds()
    {
        var eta = Eta();
        for (var s = 0; s <= 3; s++) Tick(eta, s, s * 1_000, 10_000);

        Assert.Equal(1_000, eta.BytesPerSecond!.Value, 3);
        Assert.Equal(7, eta.Remaining!.Value.TotalSeconds, 3);
        Assert.Equal("cerca de 7 s", ProgressEta.Text(eta.Remaining));
    }

    [Fact]
    public void One_slow_second_does_not_swing_the_estimate_much()
    {
        var eta = Eta();
        for (var s = 0; s <= 4; s++) Tick(eta, s, s * 1_000, 100_000);
        var before = eta.Remaining!.Value.TotalSeconds;

        Tick(eta, 5, 4_100, 100_000);   // 100 B in the last second instead of 1000

        // A plain average of the last second would multiply the time by ten; the moving average keeps it near.
        Assert.InRange(eta.Remaining!.Value.TotalSeconds / before, 1.0, 1.5);
    }

    [Fact]
    public void Without_progress_there_is_no_speed_and_no_time()
    {
        var eta = Eta();
        Tick(eta, 0, 0, 10_000);
        Tick(eta, 5, 0, 10_000);

        Assert.Null(eta.BytesPerSecond);
        Assert.Null(eta.Remaining);
    }

    [Fact]
    public void Without_a_total_there_is_no_time()
    {
        var eta = Eta();
        for (var s = 0; s <= 4; s++) Tick(eta, s, s * 1_000, 0);
        Assert.Null(eta.Remaining);
    }

    [Theory]
    [InlineData(1, "cerca de 1 s")]
    [InlineData(45, "cerca de 45 s")]
    [InlineData(59, "cerca de 59 s")]
    [InlineData(60, "cerca de 1 min")]
    [InlineData(120, "cerca de 2 min")]
    [InlineData(59 * 60, "cerca de 59 min")]
    [InlineData(3600, "cerca de 1 h 0 min")]
    [InlineData(3600 + 5 * 60, "cerca de 1 h 5 min")]
    [InlineData(2 * 3600 + 30 * 60, "cerca de 2 h 30 min")]
    public void Text_has_three_ranges(int seconds, string expected) =>
        Assert.Equal(expected, ProgressEta.Text(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Unknown_time_is_empty_text() => Assert.Equal("", ProgressEta.Text(null));

    [Fact]
    public void Reports_that_arrive_in_a_burst_do_not_spike_the_speed()
    {
        var eta = Eta();
        for (var s = 0; s <= 4; s++) Tick(eta, s, s * 1_000, 100_000);

        // Five reports handled together on the screen thread, 1 ms apart: no sample may come out of them.
        for (var i = 1; i <= 5; i++)
        {
            _now = TimeSpan.FromSeconds(5) + TimeSpan.FromMilliseconds(i);
            eta.Report(5_000 + i * 20, 100_000);
        }
        Assert.InRange(eta.BytesPerSecond!.Value, 995, 1_005);

        Tick(eta, 6, 6_000, 100_000);
        Assert.InRange(eta.BytesPerSecond!.Value, 950, 1_050);
        Assert.NotNull(eta.Remaining);
    }

    [Fact]
    public void A_speed_that_is_still_changing_gives_no_time_until_it_settles()
    {
        var eta = Eta();
        long done = 0;
        Tick(eta, 0, done, 1_000_000);
        foreach (var (second, speed) in new[] { (1, 4_000), (2, 4_000), (3, 1_000), (4, 1_000), (5, 1_000) })
        {
            done += speed;
            Tick(eta, second, done, 1_000_000);   // the speed fell to a quarter at second 3
        }

        Assert.True(eta.BytesPerSecond > 0);
        Assert.Null(eta.Remaining);

        for (var s = 6; s <= 40; s++) { done += 1_000; Tick(eta, s, done, 1_000_000); }
        Assert.NotNull(eta.Remaining);
    }

    [Fact]
    public void The_speed_does_not_depend_on_how_often_reports_come()
    {
        var often = Eta();
        var rare = Eta();
        for (var ms = 0; ms <= 8_000; ms += 300)
        {
            _now = TimeSpan.FromMilliseconds(ms);
            often.Report(ms, 100_000);   // 1000 per second
        }
        _now = TimeSpan.Zero;
        rare.Report(0, 100_000);
        for (var s = 1; s <= 8; s++) { _now = TimeSpan.FromSeconds(s); rare.Report(s * 1_000, 100_000); }

        Assert.Equal(rare.BytesPerSecond!.Value, often.BytesPerSecond!.Value, 0);
    }
}
