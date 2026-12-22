using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.Elevation;

/// <summary>What one request needs; made after the request was accepted, and never reused.</summary>
internal sealed record WorkerParts(IDiskCatalog Catalog, IDiskOps Ops, ProtectedPaths Paths, DiskLog Log);

/// <summary>
/// The elevated side: formats the one disk of the command line and leaves. It has no window and shows no message. The
/// pipe is its output, plus one "cancel"; nothing read from it can change the disk or the goal. See docs/formatacao.md.
/// </summary>
/// <param name="mutexPrefix">Name of the "one worker per disk" mutex, without the disk number.</param>
/// <param name="patience">
/// Limit of each wait: connecting, writing the token, and writing the last message. It does not mean the window accepted
/// the token: the work starts as soon as that message is written.
/// </param>
/// <param name="useLanguage">Takes the language of the request before any text is made. Null (tests): leaves the language as it is.</param>
internal sealed class FormatWorker(Func<WorkerParts> create, string mutexPrefix, TimeSpan? patience = null, Action<string>? useLanguage = null)
{
    public const string Argument = "--formatar";

    public const int ExitReady = 0;
    public const int ExitNotFormatted = 1;
    public const int ExitBadRequest = 2;
    public const int ExitNoWindow = 3;
    public const int ExitOtherWorker = 4;

    private const string DiskMutexPrefix = @"Global\PS2Kit.Formatar.Disco";

    private readonly TimeSpan _patience = patience ?? TimeSpan.FromSeconds(15);

    /// <summary>
    /// Only for tests, which wait for it instead of sleeping: called once, when the listener of the window ends, with
    /// true when what it heard was a cancel. Never set by the program.
    /// </summary>
    internal Action<bool>? Heard { get; init; }

    public static FormatWorker ForThisPc() =>
        new(() => new WorkerParts(new WmiDiskCatalog(), new WindowsDiskOps(), ProtectedPaths.Current(), DiskLog.Default()), DiskMutexPrefix,
            useLanguage: Language.Apply);

    /// <summary>Null when this is a normal start of the program, which ignores its arguments.</summary>
    public static int? ExitCodeFor(IReadOnlyList<string> args, Func<IReadOnlyList<string>, int> work, Action<Exception> onCrash)
    {
        if (!args.Contains(Argument)) return null;
        try
        {
            return work(args);
        }
        catch (Exception e)
        {
            // Last resort: without it Windows would show its own error window.
            try { onCrash(e); } catch (Exception) { }
            return ExitNotFormatted;
        }
    }

    public static void LogCrash(DiskLog log, IReadOnlyList<string> args, Exception error)
    {
        if (FormatRequest.TryParse(args.ElementAtOrDefault(1)) is { } request)
            log.Write(null, request.Disk, request.Profile, FormatStage.Checking,
                $"erro inesperado no processo elevado, etapa desconhecida: {error.GetType().Name} 0x{error.HResult:X8}: {error.Message}");
    }

    public int Run(IReadOnlyList<string> args)
    {
        // Inherited from the window, it may be the drive itself, and a current directory is an open handle that blocks the lock.
        Environment.CurrentDirectory = Environment.SystemDirectory;
        if (args.Count != 2 || args[0] != Argument || FormatRequest.TryParse(args[1]) is not { } request) return ExitBadRequest;
        // This process may run under another account, with another language: it speaks the one of the window.
        useLanguage?.Invoke(request.Language);

        // Anonymous: whoever answers on that name must not be able to act as this administrator.
        using var pipe = new NamedPipeClientStream(
            ".", request.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        try
        {
            pipe.Connect(_patience);
            PipeMessages.WriteAsync(pipe, new PipeMessage.Hello(request.Token)).WaitAsync(_patience).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return ExitNoWindow;
        }

        var outbox = new Outbox(pipe);
        // Not disposed: the listener may still be using it when the process leaves.
        var cancel = new CancellationTokenSource();
        _ = ListenForCancel(pipe, cancel, Heard);

        var (last, code) = FormatAlone(request, outbox, cancel.Token);
        outbox.Finish(last, _patience);
        return code;
    }

    private (PipeMessage Last, int Code) FormatAlone(FormatRequest request, Outbox outbox, CancellationToken ct)
    {
        using var claim = DiskClaim.TryTake(mutexPrefix + request.Disk.Number, out var details);
        return claim is null
            ? (new PipeMessage.Failed(new(
                Strings.Elevation_OtherWorkerWhat, Strings.Elevation_OtherWorkerSafe, Strings.Elevation_OtherWorkerDo, details)), ExitOtherWorker)
            : Format(request, outbox, ct);
    }

    private (PipeMessage Last, int Code) Format(FormatRequest request, Outbox outbox, CancellationToken ct)
    {
        WorkerParts parts;
        try
        {
            parts = create();
        }
        catch (Exception e)
        {
            return (new PipeMessage.Failed(new(
                Strings.Elevation_PrepareWhat, Strings.Elevation_NotTouched, Strings.Elevation_PrepareDo,
                $"{e.GetType().Name} 0x{e.HResult:X8}: {e.Message}") { Untouched = true }), ExitNotFormatted);
        }

        // Added, never replaced: what this process could not resolve keeps refusing every disk.
        var paths = parts.Paths with
        {
            Roots = [.. parts.Paths.Roots.Union(request.ProtectedRoots, StringComparer.OrdinalIgnoreCase)],
        };
        var screen = new Screen(outbox, stage =>
            parts.Log.Write(null, request.Disk, request.Profile, stage, "a janela do PS2 Kit parou de responder; a formatação continua"));
        try
        {
            var read = new DiskFormatter(parts.Catalog, parts.Ops, paths, parts.Log).Run(request.Disk, request.Profile, screen, ct, request.EraseApaMark);
            // The check with the plan ignores the case of the letter; the window does not.
            return (new PipeMessage.Ready(read.Layout with { Root = Letter(read.Layout.Root) }, read.LayoutId), ExitReady);
        }
        catch (OperationCanceledException)
        {
            return (new PipeMessage.Cancelled(), ExitNotFormatted);
        }
        catch (DiskFormatException e)
        {
            return (new PipeMessage.Failed(e.Failure), ExitNotFormatted);
        }
    }

    private static string Letter(string root) => root is [var letter, ':', '\\'] ? char.ToUpperInvariant(letter) + @":\" : root;

    /// <summary>Only "cancel" counts. A closed pipe is not a cancel: a drive is never left halfway because a window vanished.</summary>
    private static async Task ListenForCancel(Stream pipe, CancellationTokenSource cancel, Action<bool>? heard)
    {
        var cancelled = false;
        try
        {
            if (await PipeMessages.ReadAsync(pipe, CancellationToken.None).ConfigureAwait(false) is PipeMessage.Cancel)
            {
                cancel.Cancel();
                cancelled = true;
            }
        }
        catch (Exception)
        {
            // Nothing else to hear.
        }
        heard?.Invoke(cancelled);
    }

    /// <summary>Runs on the thread of <see cref="DiskFormatter"/>, so the log never has two writers.</summary>
    private sealed class Screen(Outbox outbox, Action<FormatStage> onLost) : IProgress<FormatProgress>
    {
        private bool _lost;

        public void Report(FormatProgress value)
        {
            if (outbox.Broken && !_lost)
            {
                _lost = true;
                onLost(value.Stage);
            }
            outbox.Post(new PipeMessage.Progress(value));
        }
    }

    /// <summary>
    /// Sends from its own task: a window that stopped reading must not hold a drive that is being written. A waiting
    /// progress is replaced by a newer one of the same stage, so at most one per stage waits ahead of the result.
    /// </summary>
    private sealed class Outbox
    {
        private readonly List<(byte[] Bytes, FormatStage? Stage)> _queue = [];
        private readonly SemaphoreSlim _waiting = new(0);
        private readonly Stream _pipe;
        private readonly Task _sending;
        private volatile bool _broken;

        public Outbox(Stream pipe)
        {
            _pipe = pipe;
            _sending = Task.Run(Send);
        }

        public bool Broken => _broken;

        public void Post(PipeMessage message)
        {
            if (_broken) return;
            var stage = (message as PipeMessage.Progress)?.Value.Stage;
            var item = (PipeMessages.Encode(message), stage);
            lock (_queue)
            {
                if (stage is not null && _queue.Count > 0 && _queue[^1].Stage == stage)
                {
                    _queue[^1] = item;
                    return;
                }
                _queue.Add(item);
            }
            _waiting.Release();
        }

        /// <param name="last">The result: the only kind of message without a stage, and the one that ends the sending.</param>
        public void Finish(PipeMessage last, TimeSpan patience)
        {
            Post(last);
            _sending.Wait(patience);
        }

        private async Task Send()
        {
            try
            {
                while (true)
                {
                    await _waiting.WaitAsync().ConfigureAwait(false);
                    (byte[] Bytes, FormatStage? Stage) next;
                    lock (_queue)
                    {
                        next = _queue[0];
                        _queue.RemoveAt(0);
                    }
                    await _pipe.WriteAsync(next.Bytes).ConfigureAwait(false);
                    if (next.Stage is null) return;
                }
            }
            catch (Exception)
            {
                _broken = true;
            }
        }
    }

    /// <summary>
    /// One worker per disk number in the whole PC, whatever the account or session. Anything but a clear "it is yours" is
    /// a refusal. Must be disposed by the thread that took it.
    /// </summary>
    private sealed class DiskClaim(Mutex mutex) : IDisposable
    {
        public static DiskClaim? TryTake(string name, out string details)
        {
            Mutex? mutex = null;
            try
            {
                var rules = new MutexSecurity();
                using var me = WindowsIdentity.GetCurrent();
                foreach (var sid in new[]
                         {
                             me.User!,
                             new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                             new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                         })
                    rules.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));

                mutex = MutexAcl.Create(false, name, out _, rules);
                details = string.Format(PS2Kit.App.Format.Culture, Strings.Elevation_InUse, name);
                if (Take(mutex)) return new DiskClaim(mutex);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
            {
                details = $"{name}: {e.GetType().Name} 0x{e.HResult:X8}: {e.Message}";
            }
            mutex?.Dispose();
            return null;
        }

        private static bool Take(Mutex mutex)
        {
            try
            {
                return mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                return true; // its owner died: it is ours, and the whole sequence starts by checking the disk
            }
        }

        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}
