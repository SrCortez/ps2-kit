using System.Diagnostics;
using PS2Kit.App.Elevation;

namespace PS2Kit.App.Tests;

/// <summary>
/// Only what happens to the <see cref="Process"/> object after the start. Nothing is elevated here and no disk is
/// touched: the one real process is the Windows command prompt told to end at once.
/// </summary>
public sealed class ElevatedLauncherTests
{
    private sealed class Spy : Process
    {
        public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Released.TrySetResult();
        }
    }

    [Fact]
    public void Process_that_cannot_be_watched_is_released_at_once()
    {
        var process = new Spy(); // never started: Windows "gave no usable handle"
        var worker = ElevatedLauncher.Watch(process);
        Assert.Equal((null, null), (worker.Id, worker.Exited));
        Assert.True(process.Released.Task.IsCompleted);
    }

    [Fact]
    public async Task Process_is_released_after_its_exit_code_is_read()
    {
        var process = new Spy
        {
            StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/c", "exit 3"])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Environment.SystemDirectory,
            },
        };
        Assert.True(process.Start());
        var id = process.Id;

        var worker = ElevatedLauncher.Watch(process);

        Assert.Equal(id, worker.Id);
        Assert.Equal(3, await worker.Exited!.WaitAsync(TimeSpan.FromSeconds(60)));
        // Released by the same task that read the code, so there is nothing to wait for but a scheduling turn.
        await process.Released.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }
}
