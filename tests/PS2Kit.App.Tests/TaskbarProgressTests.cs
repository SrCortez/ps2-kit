using PS2Kit.App.Tests.Fakes;
using System.Windows.Shell;
using PS2Kit.App.Progress;

namespace PS2Kit.App.Tests;

public sealed class FakeTaskbar : ITaskbarProgress
{
    public List<(TaskbarState State, double Value)> Calls { get; } = new();

    public void Set(TaskbarState state, double value01) => Calls.Add((state, value01));

    public void Clear() => Calls.Add((TaskbarState.None, 0));

    public TaskbarState Last => Calls.Count == 0 ? TaskbarState.None : Calls[^1].State;
}

/// <summary>What the taskbar button is told: begin, advance, end, cancel, error then clear, and who owns it.</summary>
public sealed class TaskbarProgressTests
{
    private readonly FakeTaskbar _taskbar = new();
    private TimeSpan _now = TimeSpan.Zero;
    private readonly List<TimeSpan> _waits = new();

    private OperationProgress Operation() =>
        new(_taskbar, () => _now, wait => { _waits.Add(wait); return Task.CompletedTask; });

    [Fact]
    public void Begin_advance_and_end_go_normal_then_clear()
    {
        var op = Operation();
        op.Report(0, 200);
        _now = TimeSpan.FromSeconds(1);
        op.Report(50, 200);
        op.Report(200, 200);
        op.Finish();

        Assert.Equal([(TaskbarState.Normal, 0.0), (TaskbarState.Normal, 0.25), (TaskbarState.Normal, 1.0), (TaskbarState.None, 0.0)],
            _taskbar.Calls);
    }

    [Fact]
    public void Work_with_no_measure_pulses()
    {
        var op = Operation();
        op.Indeterminate();
        Assert.Equal(TaskbarState.Indeterminate, _taskbar.Last);
        op.Finish();
        Assert.Equal(TaskbarState.None, _taskbar.Last);
    }

    [Fact]
    public void Cancelling_is_a_plain_finish()
    {
        var op = Operation();
        op.Report(10, 100);
        op.Finish();   // the screens call the same thing when the user cancels
        Assert.Equal(TaskbarState.None, _taskbar.Last);
        Assert.DoesNotContain(_taskbar.Calls, c => c.State == TaskbarState.Error);
    }

    [Fact]
    public async Task Error_shows_red_for_three_seconds_and_then_clears()
    {
        var op = Operation();
        op.Report(10, 100);
        await op.FailAsync();

        Assert.Equal([TimeSpan.FromSeconds(3)], _waits);
        Assert.Equal([TaskbarState.Normal, TaskbarState.Error, TaskbarState.None], _taskbar.Calls.Select(c => c.State).ToArray());
        Assert.Equal(1.0, _taskbar.Calls[1].Value);
    }

    [Fact]
    public void The_operation_that_began_last_owns_the_button()
    {
        var first = Operation();
        first.Report(10, 100);
        var second = Operation();
        second.Report(50, 100);

        first.Report(60, 100);   // ignored: the second began later
        first.Finish();          // must not wipe the second one's bar
        Assert.Equal((TaskbarState.Normal, 0.5), _taskbar.Calls[^1]);

        second.Finish();
        Assert.Equal(TaskbarState.None, _taskbar.Last);
    }

    [Fact]
    public async Task An_error_does_not_clear_a_newer_operation()
    {
        var first = Operation();
        first.Report(10, 100);
        var failing = first.FailAsync();
        var second = Operation();
        second.Report(30, 100);
        await failing;

        Assert.Equal((TaskbarState.Normal, 0.3), _taskbar.Calls[^1]);
    }

    [Fact]
    public void The_real_taskbar_maps_each_state_to_the_window_button() => Ui.Run(() =>
    {
        var info = new TaskbarItemInfo();
        var real = new TaskbarProgress(() => info);

        real.Set(TaskbarState.Normal, 0.4);
        Assert.Equal(TaskbarItemProgressState.Normal, info.ProgressState);
        Assert.Equal(0.4, info.ProgressValue);
        real.Set(TaskbarState.Indeterminate, 0);
        Assert.Equal(TaskbarItemProgressState.Indeterminate, info.ProgressState);
        real.Set(TaskbarState.Error, 1);
        Assert.Equal(TaskbarItemProgressState.Error, info.ProgressState);
        real.Set(TaskbarState.Paused, 0.5);
        Assert.Equal(TaskbarItemProgressState.Paused, info.ProgressState);
        real.Clear();
        Assert.Equal(TaskbarItemProgressState.None, info.ProgressState);
        Assert.Equal(0, info.ProgressValue);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_real_taskbar_without_a_window_does_nothing()
    {
        var real = new TaskbarProgress(() => null);
        real.Set(TaskbarState.Normal, 0.5);
        real.Clear();
    }

    // E-13: the window (Application.MainWindow) may only be read on the UI thread; a report from a worker thread must not read it there.
    [Fact]
    public void The_real_taskbar_reads_the_window_only_on_the_ui_thread() => Ui.Run(async () =>
    {
        var ui = Environment.CurrentManagedThreadId;
        var readOn = new List<int>();
        var info = new TaskbarItemInfo();
        var real = new TaskbarProgress(() => { lock (readOn) readOn.Add(Environment.CurrentManagedThreadId); return info; });

        await Task.Run(() => real.Set(TaskbarState.Normal, 0.7));
        await Waiting.Until(() => info.ProgressState == TaskbarItemProgressState.Normal);
        await Task.Run(real.Clear);
        await Waiting.Until(() => info.ProgressState == TaskbarItemProgressState.None);

        Assert.NotEmpty(readOn);
        Assert.All(readOn, id => Assert.Equal(ui, id));
    });
}
