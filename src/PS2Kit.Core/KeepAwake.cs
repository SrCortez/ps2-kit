using System.Runtime.InteropServices;

namespace PS2Kit.Core;

/// <summary>
/// Keeps the PC from going to sleep by itself while long work runs (the screen may still turn off). Windows ties the
/// request to the thread that made it, so it must be started and disposed by the thread that does the work.
/// </summary>
internal sealed class KeepAwake : IDisposable
{
    private const uint Continuous = 0x80000000;     // ES_CONTINUOUS
    private const uint SystemRequired = 0x00000001; // ES_SYSTEM_REQUIRED

    private KeepAwake() => SetThreadExecutionState(Continuous | SystemRequired);

    public static IDisposable Start() => new KeepAwake();

    public void Dispose() => SetThreadExecutionState(Continuous);

    /// <summary>A refusal (0) is ignored: the work goes on, only without this protection.</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint SetThreadExecutionState(uint flags);
}
