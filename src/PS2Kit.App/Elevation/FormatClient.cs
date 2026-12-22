using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.Elevation;

public abstract record FormatOutcome
{
    private FormatOutcome() { }

    /// <param name="Layout">What the elevated process read back from the disk; <c>Root</c> is the new volume (<c>G:\</c>).</param>
    /// <param name="LayoutId">Id of the table that was read back; null when unknown. See <see cref="DiskReadBack"/>.</param>
    public sealed record Ready(ActualLayout Layout, string? LayoutId) : FormatOutcome;

    /// <summary>The user said no to Windows: the elevated process never existed.</summary>
    public sealed record Declined : FormatOutcome;

    public sealed record Failed(DiskFailure Failure) : FormatOutcome;
}

public interface IFormatClient
{
    /// <summary>Formats one disk through the elevated process. Failures come as <see cref="FormatOutcome"/>.</summary>
    /// <param name="eraseApaMark">
    /// The <see cref="DiskFailure.ApaMark"/> of a refusal for the classic PS2 format, when the person checked the box to
    /// erase it; see <see cref="DiskFormatter.Run"/>.
    /// </param>
    /// <exception cref="OperationCanceledException">Cancelled in time: nothing was erased.</exception>
    Task<FormatOutcome> RunAsync(DiskIdentity disk, ProfileId profile, IProgress<FormatProgress> progress, CancellationToken ct, string? eraseApaMark = null);
}

/// <param name="Connect">From the "yes" of the user to the first valid contact.</param>
/// <param name="Hello">For a connected program to show the token.</param>
/// <param name="Exit">For a process that closed the pipe to end.</param>
internal sealed record FormatClientTimes(TimeSpan Connect, TimeSpan Hello, TimeSpan Exit)
{
    public static FormatClientTimes Default { get; } = new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
}

/// <summary>
/// The window side: refuses what it can before Windows asks anything, starts this same program elevated and listens to
/// it. It never kills that process and never claims "nothing was erased" on its behalf. See docs/formatacao.md.
/// </summary>
public sealed class FormatClient : IFormatClient
{
    private const int ErrorCancelled = 1223;

    private readonly IDiskCatalog _catalog;
    private readonly Func<ProtectedPaths> _paths;
    private readonly IWorkerLauncher _launcher;
    private readonly string? _exe;
    private readonly FormatClientTimes _times;
    private readonly string? _testRoot;
    private readonly PendingFeatures _pending;

    /// <summary>Workers of this session that ended without an answer, until the same disk is formatted well.</summary>
    private readonly List<(DiskIdentity Disk, LaunchedWorker Worker)> _vanished = [];

    /// <summary>Creates the pipe the elevated process will call. Replaced only by tests, to make it fail.</summary>
    internal Func<string, NamedPipeServerStream> OpenPipe { get; init; } = CreatePipe;

    public FormatClient(IDiskCatalog catalog)
        : this(catalog, ProtectedPaths.Current) { }

    /// <param name="paths">What must not be formatted, as the Formatar screen sees it (with the user's folders).</param>
    public FormatClient(IDiskCatalog catalog, Func<ProtectedPaths> paths)
        : this(catalog, paths, new ElevatedLauncher(), Environment.ProcessPath) { }

    /// <param name="pending">What this start of the program shows (<see cref="PendingFeatures.For"/>): the same the screens got.</param>
    public FormatClient(IDiskCatalog catalog, Func<ProtectedPaths> paths, PendingFeatures pending)
        : this(catalog, paths, new ElevatedLauncher(), Environment.ProcessPath, pending: pending) { }

    /// <param name="testRoot">Only for tests whose "drive" is a folder: the one root accepted besides a drive letter.</param>
    /// <param name="pending">What is built but hidden (<see cref="PendingFeatures.InternalHdd"/>); the build's own when null.</param>
    internal FormatClient(
        IDiskCatalog catalog, Func<ProtectedPaths> paths, IWorkerLauncher launcher, string? exe, FormatClientTimes? times = null,
        string? testRoot = null, PendingFeatures? pending = null)
    {
        _pending = pending ?? PendingFeatures.Current;
        _testRoot = testRoot;
        _catalog = catalog;
        _paths = paths;
        _launcher = launcher;
        _exe = exe;
        _times = times ?? FormatClientTimes.Default;
    }

    public async Task<FormatOutcome> RunAsync(
        DiskIdentity disk, ProfileId profile, IProgress<FormatProgress> progress, CancellationToken ct, string? eraseApaMark = null)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(_exe) || Path.GetFileNameWithoutExtension(_exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            return NotStarted(Strings.Elevation_NoExeWhat, Strings.Elevation_NoExeDo, $"ProcessPath: {_exe ?? Strings.Elevation_Empty}");

        var (request, refusal) = await Task.Run(() => Prepare(disk, profile, eraseApaMark), CancellationToken.None).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (request is null) return refusal!;

        // Until the launcher is called there is no elevated process: whatever fails here, of any kind, is "it did not
        // start". Let out, it would reach the screen as "it may still be writing, wait 15 minutes".
        NamedPipeServerStream pipe;
        try
        {
            pipe = OpenPipe(request.Pipe);
        }
        catch (Exception e)
        {
            return NotStarted(Strings.Elevation_PrepareWhat, Strings.Elevation_PrepareDo, Technical(e));
        }

        using (pipe)
        using (var deadline = new CancellationTokenSource())
        {
            // Listening before the process exists: a worker that connects and dies at once is still heard.
            Task connection;
            try
            {
                connection = pipe.WaitForConnectionAsync(deadline.Token);
            }
            catch (Exception e)
            {
                return NotStarted(Strings.Elevation_PrepareWhat, Strings.Elevation_PrepareDo, Technical(e));
            }
            Forget(connection);

            LaunchedWorker worker;
            try
            {
                worker = await Task.Run(() =>
                {
                    // A file dialog may have left this process "inside" the drive, which keeps it open and blocks the lock.
                    Environment.CurrentDirectory = Environment.SystemDirectory;
                    return _launcher.Start(_exe, [FormatWorker.Argument, request.ToArgument()]);
                }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
            {
                return new FormatOutcome.Declined();
            }
            catch (Exception e)
            {
                return NotStarted(Strings.Elevation_StartWhat, Strings.Elevation_StartDo, Technical(e));
            }

            // From here on only the worker knows what happened to the drive. A cancel is sent to it, and the wait goes on.
            deadline.CancelAfter(_times.Connect);
            Forget(ShortenWhenDead(worker, deadline));
            if (!await AcceptWorkerAsync(pipe, connection, worker, request.Token, deadline.Token).ConfigureAwait(false))
                return await VanishedAsync(disk, worker, null, Strings.Elevation_NoConnect).ConfigureAwait(false);

            var outcome = await ListenAsync(pipe, disk, worker, progress, ct).ConfigureAwait(false);
            if (outcome is FormatOutcome.Ready) _vanished.RemoveAll(v => v.Disk.MayBeSameStick(disk));
            return outcome;
        }
    }

    /// <summary>The same refusals the worker will repeat, made here so that Windows never asks about a refused disk.</summary>
    private (FormatRequest? Request, FormatOutcome? Refusal) Prepare(DiskIdentity expected, ProfileId profile, string? eraseApaMark)
    {
        try
        {
            if (!Enum.IsDefined(profile))
                return (null, NotStarted(Strings.Elevation_RequestWhat, Strings.Elevation_RequestDo, $"ProfileId {(int)profile}"));
            // A goal still hidden is refused here, whoever asked (the Formatar screen, the stick update, a saved job): the
            // elevated process takes any goal it knows. Before any disk is read and before Windows asks anything.
            if (profile == ProfileId.Ps2HddExFat && !_pending.InternalHdd)
                return (null, NotStarted(Strings.Elevation_HiddenWhat, Strings.Elevation_HiddenDo, Strings.Elevation_HiddenDetails));
            var goal = FormatProfile.Of(profile);

            var same = _catalog.List().Where(d => d.Number == expected.Number).ToList();
            if (same.Count != 1 || same[0].Identity != expected)
                return (null, NotStarted(Strings.Elevation_SwappedWhat, Strings.Elevation_SwappedDo, string.Format(Format.Culture, Strings.Elevation_SameNumber, expected.Number, same.Count)));

            // With the size limit of the goal, as the worker will check it; the buses are the same for every goal.
            var paths = _paths();
            if (DiskPolicy.WhyNot(same[0], paths, goal) is { } refusal)
                return (null, NotStarted(refusal, Strings.Elevation_RefusedDo, "DiskPolicy"));

            // Read back with the worker's own rules: what it would not understand is refused before the prompt.
            var request = FormatRequest.Create(expected, profile, paths.AllRoots, eraseApaMark);
            return FormatRequest.TryParse(request.ToArgument())?.Disk == expected
                ? (request, null)
                : (null, NotStarted(Strings.Elevation_RequestWhat, Strings.Elevation_RequestDo, $"ProfileId {(int)profile}"));
        }
        catch (Exception e)
        {
            return (null, NotStarted(Strings.Elevation_CheckWhat, Strings.Elevation_CheckDo, Technical(e)));
        }
    }

    /// <summary>
    /// The current user, the Administrators group (the "yes" may be given with another account) and SYSTEM. Nobody else.
    /// </summary>
    private static NamedPipeServerStream CreatePipe(string name)
    {
        var security = new PipeSecurity();
        using var me = WindowsIdentity.GetCurrent();
        foreach (var sid in new[]
                 {
                     me.User!,
                     new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                     new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                 })
            security.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.ReadWrite, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64 * 1024, 4 * 1024, security);
    }

    /// <summary>False when nobody proved to be the worker in time. Anyone else is dropped and the wait goes on.</summary>
    private async Task<bool> AcceptWorkerAsync(
        NamedPipeServerStream pipe, Task connection, LaunchedWorker worker, string token, CancellationToken deadline)
    {
        while (true)
        {
            try
            {
                await connection.ConfigureAwait(false);
                if (IsFrom(pipe, worker) && await ShowsTokenAsync(pipe, token).ConfigureAwait(false)) return true;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or OperationCanceledException)
            {
                // Not the worker, or it left: the deadline decides.
            }
            if (deadline.IsCancellationRequested) return false;

            try
            {
                pipe.Disconnect();
            }
            catch (Exception e) when (e is IOException or InvalidOperationException)
            {
                // It had already left.
            }
            try
            {
                await Task.Delay(20, deadline).ConfigureAwait(false);
                connection = pipe.WaitForConnectionAsync(deadline);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException)
            {
                connection = Task.FromException(e);
            }
        }
    }

    /// <summary>When Windows does not tell one of the two ids, the token alone decides.</summary>
    private static bool IsFrom(NamedPipeServerStream pipe, LaunchedWorker worker) =>
        worker.Id is not { } expected || !GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id) || id == (uint)expected;

    private async Task<bool> ShowsTokenAsync(NamedPipeServerStream pipe, string token)
    {
        using var limit = new CancellationTokenSource(_times.Hello);
        return await PipeMessages.ReadAsync(pipe, limit.Token).ConfigureAwait(false) is PipeMessage.Hello hello
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(hello.Token), Encoding.UTF8.GetBytes(token));
    }

    private async Task<FormatOutcome> ListenAsync(
        NamedPipeServerStream pipe, DiskIdentity disk, LaunchedWorker worker, IProgress<FormatProgress> progress, CancellationToken ct)
    {
        FormatStage? last = null;
        using var cancel = ct.UnsafeRegister(_ => Forget(PipeMessages.WriteAsync(pipe, new PipeMessage.Cancel())), null);
        try
        {
            while (true)
            {
                switch (await PipeMessages.ReadAsync(pipe, CancellationToken.None, _testRoot).ConfigureAwait(false))
                {
                    case PipeMessage.Progress { Value: var value }:
                        if (last is null || value.Stage > last) last = value.Stage;
                        try
                        {
                            progress.Report(value);
                        }
                        catch (Exception)
                        {
                            // A screen that fails must not lose the result.
                        }
                        break;
                    case PipeMessage.Ready { Layout: var layout, LayoutId: var id }:
                        return new FormatOutcome.Ready(layout, id);
                    case PipeMessage.Failed { Failure: var failure }:
                        return new FormatOutcome.Failed(failure);
                    case PipeMessage.Cancelled:
                        throw new OperationCanceledException(ct);
                    case var other:
                        throw new InvalidDataException(string.Format(Format.Culture, Strings.Elevation_OutOfTurn, other.GetType().Name));
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException)
        {
            return await VanishedAsync(disk, worker, last, string.Format(Format.Culture, Strings.Elevation_LastStage, last?.ToString() ?? Strings.Elevation_NoStage, Technical(e))).ConfigureAwait(false);
        }
    }

    /// <summary>No final message came. Says only what is known, and whether the process may still be writing.</summary>
    private async Task<FormatOutcome> VanishedAsync(DiskIdentity disk, LaunchedWorker worker, FormatStage? last, string details)
    {
        _vanished.Add((disk, worker));
        var ended = worker.Exited is { } exited
            && await Task.WhenAny(exited, Task.Delay(_times.Exit)).ConfigureAwait(false) == exited && exited.IsCompletedSuccessfully;
        var gone = last >= FormatStage.Partitioning;
        var todo = gone ? Strings.Elevation_VanishedGoneDo : Strings.Elevation_VanishedUnsureDo;
        return new FormatOutcome.Failed(new(
            Strings.Elevation_VanishedWhat,
            gone ? Strings.Elevation_VanishedGone : Strings.Elevation_VanishedUnsure,
            ended ? todo : Strings.Elevation_StillRunning + char.ToLower(todo[0], Format.Culture) + todo[1..],
            details + (ended ? string.Format(Format.Culture, Strings.Elevation_ExitCode, worker.Exited!.Result?.ToString() ?? Strings.Elevation_Unknown) : Strings.Elevation_MayBeOpen)));
    }

    /// <summary>A dead worker will not connect: what it already sent gets one more second, instead of the whole wait.</summary>
    private static async Task ShortenWhenDead(LaunchedWorker worker, CancellationTokenSource deadline)
    {
        if (worker.Exited is null) return;
        await worker.Exited.ConfigureAwait(false);
        deadline.CancelAfter(TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// Only for failures before the elevated process exists. It is certain that <b>this attempt</b> touched nothing, and
    /// that is all it says: an earlier one that vanished may have, and may still be writing.
    /// </summary>
    private FormatOutcome.Failed NotStarted(string what, string todo, string details)
    {
        var safe = Strings.Elevation_NotTouched;
        if (_vanished.Any(v => v.Worker.Exited is not { IsCompletedSuccessfully: true }))
        {
            safe += " " + Strings.Elevation_PreviousWriting;
            todo = Strings.Elevation_PreviousWritingDo + char.ToLower(todo[0], Format.Culture) + todo[1..];
        }
        else if (_vanished.Count > 0)
        {
            safe += " " + Strings.Elevation_PreviousEnded;
        }
        return new(new DiskFailure(what, safe, todo, details) { Untouched = true });
    }

    private static string Technical(Exception e) => $"{e.GetType().Name} 0x{e.HResult:X8}: {e.Message}";

    /// <summary>Observes the error, or the program would show it later as an unexpected one.</summary>
    private static void Forget(Task task) =>
        task.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafeHandle pipe, out uint clientProcessId);
}
