using System.Runtime.CompilerServices;

namespace PS2Kit.App.Progress;

/// <summary>How the program's button on the Windows taskbar shows the work in progress.</summary>
public enum TaskbarState { None, Normal, Paused, Error, Indeterminate }

/// <summary>The taskbar button of the window. Fakeable in tests; the real one handles the screen thread by itself.</summary>
public interface ITaskbarProgress
{
    /// <summary>Shows <paramref name="state"/>; <paramref name="value01"/> (0..1) is the filled part for the states that have one.</summary>
    void Set(TaskbarState state, double value01);

    /// <summary>Back to a plain button.</summary>
    void Clear();
}

/// <summary>Taskbar that shows nothing (screens built without a window).</summary>
public sealed class NullTaskbarProgress : ITaskbarProgress
{
    public static readonly NullTaskbarProgress Instance = new();

    public void Set(TaskbarState state, double value01) { }

    public void Clear() { }
}

/// <summary>
/// One operation's hold on the taskbar. Only the operation that began last may draw: an older one that ends later must not
/// wipe the newer one's bar. An error stays on the button for 3 s and then the button is cleared (unless another operation took over).
/// </summary>
public sealed class TaskbarLease
{
    internal static readonly TimeSpan ErrorShown = TimeSpan.FromSeconds(3);

    // The last lease per taskbar: every screen shares the one taskbar button.
    private static readonly ConditionalWeakTable<ITaskbarProgress, Holder> Owners = new();

    private sealed class Holder { public TaskbarLease? Current; }

    private readonly ITaskbarProgress _taskbar;
    private readonly Func<TimeSpan, Task> _delay;

    private TaskbarLease(ITaskbarProgress taskbar, Func<TimeSpan, Task> delay)
    {
        _taskbar = taskbar;
        _delay = delay;
    }

    /// <summary>Takes the taskbar from whoever had it. <paramref name="delay"/> waits the 3 s of an error (a test hands over an instant one).</summary>
    public static TaskbarLease Begin(ITaskbarProgress taskbar, Func<TimeSpan, Task>? delay = null)
    {
        var lease = new TaskbarLease(taskbar, delay ?? Task.Delay);
        Owners.GetOrCreateValue(taskbar).Current = lease;
        return lease;
    }

    private bool IsOwner => Owners.TryGetValue(_taskbar, out var holder) && ReferenceEquals(holder.Current, this);

    /// <summary>Shows progress; ignored when another operation began after this one.</summary>
    public void Set(TaskbarState state, double value01)
    {
        if (IsOwner) _taskbar.Set(state, Math.Clamp(value01, 0, 1));
    }

    /// <summary>The operation ended (done or cancelled): clears the button if it still belongs to this operation.</summary>
    public void Clear()
    {
        if (!IsOwner) return;
        Owners.GetOrCreateValue(_taskbar).Current = null;
        _taskbar.Clear();
    }

    /// <summary>The operation ended in a failure: red for 3 s, then clear. Completes after the clearing.</summary>
    public async Task ErrorAsync()
    {
        if (!IsOwner) return;
        _taskbar.Set(TaskbarState.Error, 1);
        await _delay(ErrorShown).ConfigureAwait(true);
        Clear();
    }
}
