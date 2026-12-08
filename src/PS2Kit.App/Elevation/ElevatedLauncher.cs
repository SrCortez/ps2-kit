using System.ComponentModel;
using System.Diagnostics;

namespace PS2Kit.App.Elevation;

/// <param name="Id">Null when Windows did not say.</param>
/// <param name="Exited">Its exit code, null when Windows did not say it. No task at all when its end cannot be watched.</param>
internal sealed record LaunchedWorker(int? Id, Task<int?>? Exited);

internal interface IWorkerLauncher
{
    /// <summary>Returns after the user answered the Windows prompt.</summary>
    /// <exception cref="Win32Exception">1223 = the user said no.</exception>
    LaunchedWorker Start(string exe, IReadOnlyList<string> args);
}

/// <summary>Starts the program with the Windows administrator prompt. Never used by tests.</summary>
internal sealed class ElevatedLauncher : IWorkerLauncher
{
    internal static ProcessStartInfo StartInfo(string exe, IReadOnlyList<string> args)
    {
        // "runas" only exists through the shell. The folder keeps the worker from holding the drive open by being in it.
        var info = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    public LaunchedWorker Start(string exe, IReadOnlyList<string> args)
    {
        // The process is already running: nothing below may turn into "it did not start".
        var process = Process.Start(StartInfo(exe, args));
        return process is null ? new LaunchedWorker(null, null) : Watch(process);
    }

    /// <summary>
    /// Takes the <paramref name="process"/> object over: it is released when the process ends and its code was read, or
    /// right here when its end cannot be watched. Releasing never ends the process, it only closes this program's handle.
    /// </summary>
    internal static LaunchedWorker Watch(Process process)
    {
        int? id = null;
        Task<int?>? exited = null;
        try
        {
            id = process.Id;
            exited = ExitCodeOf(process);
            if (exited.IsFaulted)
            {
                _ = exited.Exception;
                exited = null;
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // Windows gave no usable handle: the token and the pipe are enough.
        }
        finally
        {
            if (exited is null) process.Dispose();
        }
        return new LaunchedWorker(id, exited);
    }

    private static async Task<int?> ExitCodeOf(Process process)
    {
        using (process)
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            try
            {
                return process.ExitCode;
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                return null;
            }
        }
    }
}
