using System.Diagnostics;

namespace PS2Kit.App.Progress;

/// <summary>
/// What a screen keeps for one long operation: the time estimate and its hold on the taskbar. A new one is made for every
/// operation, so the estimate starts over. The screen copies <see cref="RemainingText"/> and <see cref="BytesPerSecond"/> to its bound properties.
/// </summary>
public sealed class OperationProgress
{
    private readonly ProgressEta _eta;
    private readonly TaskbarLease _lease;

    public OperationProgress(ITaskbarProgress taskbar, Func<TimeSpan>? clock = null, Func<TimeSpan, Task>? delay = null)
    {
        var watch = Stopwatch.StartNew();
        _eta = new ProgressEta(clock ?? (() => watch.Elapsed));
        _lease = TaskbarLease.Begin(taskbar, delay);
    }

    /// <summary>Work with no measure: the taskbar pulses.</summary>
    public void Indeterminate() => _lease.Set(TaskbarState.Indeterminate, 0);

    /// <summary>Says how far the work is (any unit: bytes, games, percent) and moves the taskbar.</summary>
    public void Report(long done, long total)
    {
        if (total <= 0) { _lease.Set(TaskbarState.Indeterminate, 0); return; }
        _eta.Report(done, total);
        _lease.Set(TaskbarState.Normal, (double)done / total);
    }

    public TimeSpan? Remaining => _eta.Remaining;

    public double? BytesPerSecond => _eta.BytesPerSecond;

    /// <summary>"Falta cerca de 2 min", or null while the time is not known.</summary>
    public string? RemainingText => Remaining is { } r ? string.Format(Format.Culture, Strings.Progress_Remaining, ProgressEta.Text(r)) : null;

    /// <summary>Done, cancelled or stopped by the user: the button goes back to plain.</summary>
    public void Finish() => _lease.Clear();

    /// <summary>The operation failed in a way the user was told about: red for 3 s, then plain.</summary>
    public Task FailAsync() => _lease.ErrorAsync();
}
