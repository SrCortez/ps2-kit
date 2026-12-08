using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>The rule of the repetition tests, without any disk.</summary>
public sealed class RefusalRoundsTests
{
    private readonly List<int> _attempts = [];
    private readonly List<string> _log = [];
    private IReadOnlyList<string> _changed = [];
    private int _remembered;

    private static DiskFormatException Refusal(params string[] programs) =>
        new(new DiskFailure("em uso", "Nada foi apagado", "feche", "Locking: x") { Untouched = true }, new VolumeInUseException("x") { Programs = programs });

    /// <summary>Attempt number n (from 1) fails with what <paramref name="failure"/> returns for it.</summary>
    private void Run(Func<int, Exception?> failure) =>
        RefusalRounds.Run(10, 5,
            round =>
            {
                _attempts.Add(round);
                if (failure(_attempts.Count) is { } e) throw e;
            },
            () =>
            {
                _remembered++;
                return () => _changed;
            },
            _log.Add, () => { });

    [Fact]
    public void Ten_successes_show_zero_refusals()
    {
        Run(_ => null);
        Assert.Equal(Enumerable.Range(1, 10), _attempts);
        Assert.Contains(_log, l => l.StartsWith(RefusalRounds.Marker + " 0 ", StringComparison.Ordinal));
    }

    [Fact]
    public void Refused_rounds_are_tried_again_until_there_are_ten_successes()
    {
        Run(n => n is 2 or 3 or 7 ? Refusal("Monitor") : n is 8 ? Refusal("Outro", "Monitor") : n is 9 ? Refusal() : null);
        Assert.Equal([1, 2, 2, 2, 3, 4, 5, 5, 5, 5, 6, 7, 8, 9, 10], _attempts);
        Assert.Equal(_attempts.Count, _remembered);
        var summary = Assert.Single(_log, l => l.StartsWith(RefusalRounds.Marker, StringComparison.Ordinal));
        Assert.StartsWith(RefusalRounds.Marker + " 5 ", summary);
        Assert.Contains("Monitor, Outro", summary);
    }

    [Fact]
    public void Sixth_refusal_fails_and_the_count_is_still_shown()
    {
        Assert.Throws<InvalidOperationException>(() => Run(_ => Refusal("Monitor")));
        Assert.Equal(6, _attempts.Count);
        Assert.Contains(_log, l => l.StartsWith(RefusalRounds.Marker + " 6 ", StringComparison.Ordinal));
    }

    [Fact]
    public void Refusal_over_a_disk_that_changed_fails_at_once()
    {
        _changed = ["tabela de partições"];
        var e = Assert.Throws<InvalidOperationException>(() => Run(_ => Refusal()));
        Assert.Contains("tabela de partições", e.Message);
        Assert.Single(_attempts);
    }

    public static TheoryData<Exception> OtherFailures => new()
    {
        new IOException("x"),
        // After erasing: not untouched.
        new DiskFormatException(new DiskFailure("a", "b", "c", "Formatting: x"), new VolumeInUseException("x")),
        // Untouched, but for another reason.
        new DiskFormatException(new DiskFailure("a", "b", "c", "Locking: x") { Untouched = true }, new DiskUntouchedException("x")),
        new DiskFormatException(new DiskFailure("a", "b", "c", "Checking: x") { Untouched = true }, new VolumeInUseException("x")),
    };

    [Theory]
    [MemberData(nameof(OtherFailures), DisableDiscoveryEnumeration = true)]
    public void Any_other_failure_is_never_tried_again(Exception failure)
    {
        Assert.False(RefusalRounds.IsRefusalAtLock(failure));
        Assert.Same(failure, Assert.ThrowsAny<Exception>(() => Run(_ => failure)));
        Assert.Single(_attempts);
        Assert.Contains(_log, l => l.StartsWith(RefusalRounds.Marker, StringComparison.Ordinal));
    }
}
