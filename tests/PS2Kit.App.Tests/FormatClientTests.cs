using System.Buffers.Text;
using System.ComponentModel;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
using PS2Kit.App.Elevation;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.Tests;

/// <summary>Only fakes: no process is started, no disk is opened. The "drive" is a temporary folder.</summary>
public sealed class FormatClientTests : IDisposable
{
    private const string Exe = @"C:\PS2 Kit\PS2 Kit.exe";
    /// <summary>What the worker may say, because it saw the disk.</summary>
    private const string Intact = "Nada foi apagado";
    /// <summary>What the window may say without a worker: only about this attempt.</summary>
    private const string NotTouched = "Esta tentativa não mexeu no pendrive. O seu PC não foi afetado.";
    private const string Gone = "precisa ser formatado de novo";

    private readonly string _dir = Directory.CreateTempSubdirectory("ps2kit-elevado-").FullName;
    private readonly FakeCatalog _catalog = new(Usb());
    private readonly FakeOps _ops;
    private readonly DiskLog _log;
    private readonly Progress _progress = new();
    private readonly string _mutex = $@"Global\PS2Kit.Teste.{Guid.NewGuid():N}.Disco"; // never the real name
    private readonly string _startDirectory = Environment.CurrentDirectory;
    private ProtectedPaths _paths = new([@"C:\"]);

    public FormatClientTests()
    {
        _ops = new FakeOps(Directory.CreateDirectory(Path.Combine(_dir, "pendrive")).FullName + Path.DirectorySeparatorChar);
        _log = new DiskLog(Path.Combine(_dir, "discos.log"));
    }

    public void Dispose()
    {
        Environment.CurrentDirectory = _startDirectory;
        Directory.Delete(_dir, recursive: true);
    }

    private static DiskInfo Usb() =>
        new(4, "Cruzer Blade", "41 \"ç\" \\ 漢 '%TEMP%' --x", "ID-1", 7, 8_002_732_032, false, false, false, 512,
            [new VolumeInfo(@"G:\", "", "FAT32", 1, 1)])
        {
            VolumesComplete = true,
            LayoutId = "MBR:11112222",
        };

    /// <summary>What <see cref="FakeOps"/> reads back after formatting <see cref="Usb"/>: the window must get exactly this.</summary>
    private static ActualLayout Layout(string root) => new(true, 1, 0x07, false, 1_048_576, "exFAT", 32768, "PS2", root);

    private const string NewId = "MBR:AAAABBBB";

    private static PipeMessage.Ready Ready(string root) => new(Layout(root), NewId);

    private static FormatRequest Request(params string[] roots) =>
        FormatRequest.Create(Usb().Identity, ProfileId.Ps2ExFat, roots.Length == 0 ? [@"C:\"] : roots);

    // ---- Request on the command line

    [Fact]
    public void Request_survives_the_command_line()
    {
        var request = Request(@"C:\", @"\\?\Volume{0a}\");
        var back = FormatRequest.TryParse(request.ToArgument());
        Assert.NotNull(back);
        Assert.Equal(request.Disk, back.Disk);
        Assert.Equal((request.Profile, request.Pipe, request.Token, request.Version), (back.Profile, back.Pipe, back.Token, back.Version));
        Assert.Equal(request.ProtectedRoots, back.ProtectedRoots);
        Assert.Matches("^[A-Za-z0-9_-]+$", request.ToArgument());
    }

    [Theory]
    [InlineData("pt")]
    [InlineData("en")]
    [InlineData("es")]
    public void Format_request_carries_the_language(string language)
    {
        var back = FormatRequest.TryParse(FormatRequest.Create(Usb().Identity, ProfileId.Ps2ExFat, [@"C:\"], language: language).ToArgument());
        Assert.Equal(language, back?.Language);
        Assert.Equal(Language.Current, Request().Language);
    }

    [Fact]
    public void Worker_applies_the_language_of_the_request_before_any_message()
    {
        var heard = new List<string>();
        var request = FormatRequest.Create(Usb().Identity, ProfileId.Ps2ExFat, [@"C:\"], language: Language.English);
        // No window on the pipe: the worker leaves with "no window", after taking the language and before anything else.
        var worker = new FormatWorker(() => throw new InvalidOperationException("não devia criar nada"), _mutex, TimeSpan.FromSeconds(0.2),
            useLanguage: heard.Add);
        Assert.Equal(FormatWorker.ExitNoWindow, worker.Run([FormatWorker.Argument, request.ToArgument()]));
        Assert.Equal([Language.English], heard);
    }

    [Fact]
    public void Request_names_and_tokens_are_never_repeated()
    {
        var (a, b) = (Request(), Request());
        Assert.NotEqual(a.Pipe, b.Pipe);
        Assert.NotEqual(a.Token, b.Token);
        Assert.Equal(32, Base64Url.DecodeFromChars(a.Token).Length);
    }

    private static string Edited(Action<JsonObject> edit)
    {
        var json = JsonNode.Parse(Base64Url.DecodeFromChars(Request().ToArgument()))!.AsObject();
        edit(json);
        return Raw(json.ToJsonString());
    }

    private static string Raw(string json) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(json));

    public static TheoryData<string> BadArguments => new(Bad.Keys);

    private static readonly Dictionary<string, Func<string[]>> Bad = new()
    {
        ["no payload"] = () => ["--formatar"],
        ["extra argument"] = () => ["--formatar", Request().ToArgument(), "x"],
        ["other order"] = () => [Request().ToArgument(), "--formatar"],
        ["empty"] = () => ["--formatar", ""],
        ["not base64"] = () => ["--formatar", "***"],
        ["padding"] = () => ["--formatar", Request().ToArgument() + "="],
        ["not json"] = () => ["--formatar", Raw("oi")],
        ["null"] = () => ["--formatar", Raw("null")],
        ["two documents"] = () => ["--formatar", Raw("{}{}")],
        ["too long"] = () => ["--formatar", new string('A', FormatRequest.MaxArgumentLength + 1)],
        ["unknown field"] = () => ["--formatar", Edited(j => j["AllowVirtual"] = true)],
        ["unknown disk field"] = () => ["--formatar", Edited(j => j["Disk"]!["Bus"] = 7)],
        ["repeated field"] = () => ["--formatar", Raw("{\"Version\":1," + Encoding.UTF8.GetString(Base64Url.DecodeFromChars(Request().ToArgument()))[1..])],
        ["other case"] = () => ["--formatar", Edited(j => { j.Remove("Profile"); j["profile"] = 0; })],
        ["no version"] = () => ["--formatar", Edited(j => j.Remove("Version"))],
        ["other version"] = () => ["--formatar", Edited(j => j["Version"] = 4)],
        ["version 2"] = () => ["--formatar", Edited(j => { j["Version"] = 2; j.Remove("Language"); })],
        ["no language"] = () => ["--formatar", Edited(j => j.Remove("Language"))],
        ["null language"] = () => ["--formatar", Edited(j => j["Language"] = null)],
        ["other language"] = () => ["--formatar", Edited(j => j["Language"] = "fr")],
        ["empty language"] = () => ["--formatar", Edited(j => j["Language"] = "")],
        ["language with a blank"] = () => ["--formatar", Edited(j => j["Language"] = "EN ")],
        ["language in upper case"] = () => ["--formatar", Edited(j => j["Language"] = "EN")],
        ["version 1"] = () => ["--formatar", Edited(j => { j["Version"] = 1; j.Remove("EraseApaMark"); })],
        ["version 1 with erase apa"] = () => ["--formatar", Edited(j => j["Version"] = 1)],
        ["no erase apa mark"] = () => ["--formatar", Edited(j => j.Remove("EraseApaMark"))],
        ["old erase apa flag"] = () => ["--formatar", Edited(j => { j.Remove("EraseApaMark"); j["EraseApa"] = true; })],
        ["erase apa mark as bool"] = () => ["--formatar", Edited(j => j["EraseApaMark"] = true)],
        ["erase apa mark in lower case"] = () => ["--formatar", Edited(j => j["EraseApaMark"] = new string('a', 64))],
        ["erase apa mark short"] = () => ["--formatar", Edited(j => j["EraseApaMark"] = new string('A', 63))],
        ["erase apa mark with line break"] = () => ["--formatar", Edited(j => j["EraseApaMark"] = new string('A', 64) + "\n")],
        ["erase apa mark not hex"] = () => ["--formatar", Edited(j => j["EraseApaMark"] = new string('G', 64))],
        ["no disk"] = () => ["--formatar", Edited(j => j["Disk"] = null)],
        ["no number"] = () => ["--formatar", Edited(j => j["Disk"]!.AsObject().Remove("Number"))],
        ["no serial"] = () => ["--formatar", Edited(j => j["Disk"]!.AsObject().Remove("Serial"))],
        ["no unique id"] = () => ["--formatar", Edited(j => j["Disk"]!.AsObject().Remove("UniqueId"))],
        ["no size"] = () => ["--formatar", Edited(j => j["Disk"]!.AsObject().Remove("SizeBytes"))],
        ["no layout"] = () => ["--formatar", Edited(j => j["Disk"]!.AsObject().Remove("LayoutId"))],
        ["negative number"] = () => ["--formatar", Edited(j => j["Disk"]!["Number"] = -1)],
        ["zero size"] = () => ["--formatar", Edited(j => j["Disk"]!["SizeBytes"] = 0)],
        ["long serial"] = () => ["--formatar", Edited(j => j["Disk"]!["Serial"] = new string('x', 1025))],
        ["no profile"] = () => ["--formatar", Edited(j => j.Remove("Profile"))],
        ["unknown profile"] = () => ["--formatar", Edited(j => j["Profile"] = 4)],
        ["profile as text"] = () => ["--formatar", Edited(j => j["Profile"] = "Ps2ExFat")],
        ["no pipe"] = () => ["--formatar", Edited(j => j.Remove("Pipe"))],
        ["other pipe"] = () => ["--formatar", Edited(j => j["Pipe"] = "spoolss")],
        ["remote pipe"] = () => ["--formatar", Edited(j => j["Pipe"] = @"..\" + (string)j["Pipe"]!)],
        ["pipe with line break"] = () => ["--formatar", Edited(j => j["Pipe"] = (string)j["Pipe"]! + "\n")],
        ["no token"] = () => ["--formatar", Edited(j => j.Remove("Token"))],
        ["short token"] = () => ["--formatar", Edited(j => j["Token"] = "abc")],
        ["no roots"] = () => ["--formatar", Edited(j => j.Remove("ProtectedRoots"))],
        ["empty roots"] = () => ["--formatar", Edited(j => j["ProtectedRoots"] = new JsonArray())],
        ["null root"] = () => ["--formatar", Edited(j => j["ProtectedRoots"] = new JsonArray(null, "C:\\"))],
    };

    [Theory, MemberData(nameof(BadArguments))]
    public void Malformed_request_exits_with_2_and_touches_nothing(string which)
    {
        var worker = new FormatWorker(() => throw new InvalidOperationException("não devia criar nada"), _mutex);
        Assert.Equal(2, worker.Run(Bad[which]()));
        Assert.Equal(0, _catalog.Reads);
        Assert.Empty(_ops.Calls);
    }

    // ---- Messages

    [Fact]
    public async Task Every_message_comes_back_equal()
    {
        List<PipeMessage> all =
        [
            new PipeMessage.Hello("token"), Ready(@"G:\"), new PipeMessage.Ready(Layout(@"Z:\"), null), new PipeMessage.Cancelled(), new PipeMessage.Cancel(),
            new PipeMessage.Failed(new DiskFailure("o quê \"ç\"", "a salvo", "faça\r\nisto", "0x80070005 漢")),
            new PipeMessage.Failed(new DiskFailure("a", "b", "c", "d") { Untouched = true }),
            .. Enum.GetValues<FormatStage>().Select(s => new PipeMessage.Progress(new FormatProgress(s, 12.345 + (int)s, "Conferindo ção"))),
        ];
        using var stream = new MemoryStream();
        foreach (var message in all) await PipeMessages.WriteAsync(stream, message);
        stream.Position = 0;
        foreach (var message in all) Assert.Equal(message, await PipeMessages.ReadAsync(stream, default));
        await Assert.ThrowsAnyAsync<IOException>(() => PipeMessages.ReadAsync(stream, default));
    }

    [Fact]
    public async Task Huge_error_text_is_cut_instead_of_losing_the_message()
    {
        var long1 = new string('ç', 200_000);
        using var stream = new MemoryStream(PipeMessages.Encode(new PipeMessage.Failed(new DiskFailure(long1, long1, long1, long1) { Untouched = true })));
        var back = Assert.IsType<PipeMessage.Failed>(await PipeMessages.ReadAsync(stream, default));
        Assert.StartsWith("ççç", back.Failure.Details);
        Assert.True(back.Failure.Untouched);
    }

    [Theory]
    [InlineData("{\"Version\":1,\"Message\":{\"$type\":\"cancel\"}}")] // the version before stage 11
    [InlineData("{\"Version\":3,\"Message\":{\"$type\":\"cancel\"}}")]
    [InlineData("{\"Version\":2,\"Message\":{\"$type\":\"outra\"}}")]
    [InlineData("{\"Version\":2,\"Message\":{}}")]
    [InlineData("{\"Version\":2,\"Message\":null}")]
    [InlineData("{\"Version\":2}")]
    [InlineData("{\"Version\":2,\"Message\":{\"$type\":\"cancel\",\"Disk\":0}}")]
    [InlineData("{\"Version\":2,\"Message\":{\"$type\":\"ready\"}}")]
    [InlineData("{\"Version\":2,\"Message\":{\"$type\":\"progress\",\"Value\":{\"Stage\":99,\"Percent\":1,\"Text\":\"\"}}}")]
    [InlineData("{\"Version\":2,\"Message\":{\"$type\":\"progress\",\"Value\":{\"Stage\":1,\"Percent\":101,\"Text\":\"\"}}}")]
    [InlineData("oi")]
    public async Task Invalid_message_is_refused(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        using var stream = new MemoryStream([.. BitConverter.GetBytes(body.Length), .. body]);
        await Assert.ThrowsAsync<InvalidDataException>(() => PipeMessages.ReadAsync(stream, default));
    }

    [Theory]
    [InlineData("", 32768, NewId)]
    [InlineData("G:", 32768, NewId)]
    [InlineData("g:\\", 32768, NewId)]
    [InlineData("G:\\\n", 32768, NewId)]
    [InlineData("G:\\PS2\\", 32768, NewId)]
    [InlineData("1:\\", 32768, NewId)]
    [InlineData("\\\\servidor\\x\\", 32768, NewId)]
    [InlineData("G:\\", 0, NewId)]
    [InlineData("G:\\", -1, NewId)]
    [InlineData("G:\\", 32768, "")]
    [InlineData("G:\\", 32768, "MBR:123")]
    [InlineData("G:\\", 32768, "MBR:aaaabbbb")]
    [InlineData("G:\\", 32768, "MBR:AAAABBBB\n")]
    [InlineData("G:\\", 32768, "GPT:{0A1B2C3D-0000-0000-0000-100000000000}")] // a GPT id with an MBR layout
    public async Task Result_with_impossible_values_is_refused(string root, int cluster, string id)
    {
        using var stream = new MemoryStream(PipeMessages.Encode(new PipeMessage.Ready(Layout(root) with { ClusterBytes = cluster }, id)));
        await Assert.ThrowsAsync<InvalidDataException>(() => PipeMessages.ReadAsync(stream, default));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(PipeMessages.MaxBytes + 1)]
    public async Task Message_length_is_limited(int length)
    {
        using var stream = new MemoryStream(BitConverter.GetBytes(length));
        await Assert.ThrowsAsync<InvalidDataException>(() => PipeMessages.ReadAsync(stream, default));
    }

    // ---- Start of the program

    [Theory]
    [InlineData(true, "--formatar")]
    [InlineData(true, "--formatar", "x")]
    [InlineData(true, "x", "--formatar")]
    [InlineData(false)]
    [InlineData(false, "--outra")]
    [InlineData(false, "formatar")]
    [InlineData(false, "--FORMATAR")]
    public void Only_the_exact_argument_makes_it_a_worker(bool worker, params string[] args)
    {
        var calls = 0;
        var code = FormatWorker.ExitCodeFor(args, a => { calls++; Assert.Equal(args, a); return 7; }, _ => Assert.Fail());
        Assert.Equal(worker ? 7 : null, code);
        Assert.Equal(worker ? 1 : 0, calls);
    }

    // ---- Both sides together, through a real pipe

    private WorkerParts Parts() => new(_catalog, _ops, _paths, _log);

    /// <summary>What the worker's listener got from the window when it ended: true for a cancel.</summary>
    private readonly TaskCompletionSource<bool> _heard = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Long limits on purpose. Worker and window send and read from the thread pool, which here is shared with every other
    /// test: on a busy machine (the build server) a turn took more than 3 s, the result was never sent and a good formatting
    /// looked like a worker that vanished. The program has no such rival: its elevated process has its own pool. A test
    /// that needs a limit to run out asks for a short one.
    /// </summary>
    private FormatWorker Worker(double patience = 60) => new(Parts, _mutex, TimeSpan.FromSeconds(patience)) { Heard = cancel => _heard.TrySetResult(cancel) };

    /// <summary>
    /// Holds a step of the fake formatting until the worker's listener ended, and tells whether it was by a cancel. This
    /// is a signal, not a sleep: the limit is only reached when something is broken, and then the test fails here.
    /// </summary>
    private bool ListenerHeardCancel()
    {
        Assert.True(_heard.Task.Wait(TimeSpan.FromSeconds(60)), "O ouvinte do processo que formata não terminou.");
        return _heard.Task.Result;
    }

    private static readonly PendingFeatures HddOn = new(MemoryCardWrites: false, InternalHdd: true);

    private FormatClient Client(
        IWorkerLauncher launcher, string? exe = Exe, ProtectedPaths? paths = null, double connect = 60, double hello = 60, PendingFeatures? pending = null) =>
        new(_catalog, () => paths ?? new ProtectedPaths([@"C:\"]), launcher, exe,
            new FormatClientTimes(TimeSpan.FromSeconds(connect), TimeSpan.FromSeconds(hello), TimeSpan.FromSeconds(0.5)), _ops.Root, pending);

    private Task<FormatOutcome> Format(IWorkerLauncher launcher, CancellationToken ct = default, double connect = 60, double hello = 60) =>
        Client(launcher, connect: connect, hello: hello).RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, ct);

    private static DiskFailure Failure(FormatOutcome outcome)
    {
        var failure = Assert.IsType<FormatOutcome.Failed>(outcome).Failure;
        Assert.All([failure.What, failure.Safe, failure.Do, failure.Details], t => Assert.False(string.IsNullOrWhiteSpace(t)));
        Assert.Equal(failure.Safe.Contains(Intact) || failure.Safe.StartsWith(NotTouched), failure.Untouched); // the mark for code never says more than the text
        return failure;
    }

    [Fact]
    public async Task Formats_and_reports_every_stage()
    {
        var launcher = new FakeLauncher(args => Worker().Run(args));
        Assert.Equal(new FormatOutcome.Ready(Layout(_ops.Root), NewId), await Format(launcher));
        Assert.Equal(Enum.GetValues<FormatStage>(), _progress.Seen.Select(p => p.Stage).Distinct());
        Assert.Contains(_progress.Seen, p => p is { Stage: FormatStage.Formatting, Percent: 47.5, Text: "Formatando" });
        Assert.Equal(Exe, launcher.Exe);
        Assert.Equal(Usb().Identity, _ops.Disk!.Identity);
        Assert.Equal(0, await launcher.ExitCode);
    }

    [Fact]
    public async Task Worker_failure_arrives_whole()
    {
        _ops.OnLock = () => throw new VolumeInUseException("english");
        var failure = Failure(await Format(new FakeLauncher(args => Worker().Run(args))));
        Assert.Contains("em uso por outro programa", failure.What);
        Assert.Contains(Intact, failure.Safe);
        Assert.Contains("english", failure.Details);
    }

    [Fact]
    public async Task Worker_that_cannot_prepare_says_it_did_not_touch_the_disk()
    {
        var launcher = new FakeLauncher(args => new FormatWorker(() => throw new IOException("english"), _mutex).Run(args));
        var failure = Failure(await Format(launcher));
        Assert.Equal(NotTouched, failure.Safe);
        Assert.DoesNotContain("english", failure.What + failure.Safe + failure.Do);
        Assert.Contains("english", failure.Details);
        Assert.Equal(1, await launcher.ExitCode);
    }

    [Fact]
    public async Task Disk_swapped_during_the_prompt_is_refused_by_the_worker()
    {
        var launcher = new FakeLauncher(args =>
        {
            _catalog.Disks = [Usb() with { LayoutId = "MBR:99999999" }];
            return Worker().Run(args);
        });
        Assert.Contains(Intact, Failure(await Format(launcher)).Safe);
        Assert.Empty(_ops.Calls);
    }

    [Fact]
    public async Task Cancel_before_the_table_stops_without_erasing()
    {
        using var cts = new CancellationTokenSource();
        _ops.OnLock = () =>
        {
            cts.Cancel();
            Assert.True(ListenerHeardCancel()); // the cancel crossed the pipe before the lock was given
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Format(new FakeLauncher(args => Worker().Run(args)), cts.Token));
        Assert.Equal(["trava", "destrava"], _ops.Calls);
    }

    [Fact]
    public async Task Cancel_after_the_table_is_ignored_and_the_truth_is_told()
    {
        using var cts = new CancellationTokenSource();
        _ops.OnFormat = _ =>
        {
            cts.Cancel();
            Assert.True(ListenerHeardCancel()); // it did arrive, and the formatting goes on all the same
        };
        Assert.IsType<FormatOutcome.Ready>(await Format(new FakeLauncher(args => Worker().Run(args)), cts.Token));
        Assert.Equal(["trava", "lê início", "tabela", "destrava", "formata", "confere"], _ops.Calls);
    }

    // ---- What stops before Windows asks anything

    [Fact]
    public async Task Cancelled_before_starting_starts_nothing()
    {
        var launcher = new FakeLauncher(_ => 0);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Format(launcher, new CancellationToken(true)));
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public async Task Cancelled_while_checking_starts_nothing()
    {
        using var cts = new CancellationTokenSource();
        _catalog.OnList = cts.Cancel;
        var launcher = new FakeLauncher(_ => 0);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Format(launcher, cts.Token));
        Assert.Equal(0, launcher.Starts);
    }

    [Theory]
    [InlineData("internal")]
    [InlineData("virtual")]
    [InlineData("missing")]
    [InlineData("swapped")]
    [InlineData("twice")]
    [InlineData("protected")]
    [InlineData("unresolved")]
    [InlineData("unreadable")]
    [InlineData("profile")]
    [InlineData("long serial")]
    [InlineData("no exe")]
    [InlineData("dotnet")]
    public async Task Refusal_starts_nothing(string why)
    {
        var launcher = new FakeLauncher(_ => 0);
        var disk = Usb();
        var exe = Exe;
        var profile = ProfileId.Ps2ExFat;
        var paths = new ProtectedPaths([@"C:\"]);
        switch (why)
        {
            case "internal": _catalog.Disks = [Usb() with { BusType = 17 }]; break;
            case "virtual": _catalog.Disks = [Usb() with { BusType = 15 }]; break;
            case "missing": _catalog.Disks = []; break;
            case "swapped": _catalog.Disks = [Usb() with { Serial = "OUTRO" }]; break;
            case "twice": _catalog.Disks = [Usb(), Usb()]; break;
            case "protected": paths = new ProtectedPaths([@"C:\", @"G:\"]); break;
            case "unresolved": paths = paths with { Unresolved = @"\\rede\pasta" }; break;
            case "unreadable": _catalog.OnList = () => throw new IOException("english"); break;
            case "profile": profile = (ProfileId)9; break;
            case "long serial": disk = Usb() with { Serial = new string('9', 2000) }; _catalog.Disks = [disk]; break;
            case "no exe": exe = null; break;
            case "dotnet": exe = @"C:\Program Files\dotnet\DOTNET.exe"; break;
        }
        var failure = Failure(await Client(launcher, exe, paths).RunAsync(disk.Identity, profile, _progress, default));
        Assert.Equal(NotTouched, failure.Safe);
        Assert.DoesNotContain("english", failure.What + failure.Safe + failure.Do);
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public void Crashed_worker_exits_with_1_even_when_the_log_fails()
    {
        Exception? seen = null;
        var error = new InvalidOperationException("x");
        Assert.Equal(1, FormatWorker.ExitCodeFor(["--formatar"], _ => throw error, e => seen = e));
        Assert.Same(error, seen);
        Assert.Equal(1, FormatWorker.ExitCodeFor(["--formatar"], _ => throw error, _ => throw new IOException("log")));
    }

    [Fact]
    public void Crash_goes_to_the_log_of_the_requested_disk()
    {
        FormatWorker.LogCrash(_log, ["--formatar", Request().ToArgument()], new IOException("english"));
        Assert.Contains("erro inesperado", File.ReadAllText(_log.FilePath));
        Assert.Contains("english", File.ReadAllText(_log.FilePath));
        FormatWorker.LogCrash(_log, ["--formatar"], new IOException("sem pedido"));
        Assert.Single(File.ReadAllLines(_log.FilePath));
    }

    // ---- The current directory is an open handle on its volume

    [Fact]
    public void Launcher_starts_the_worker_in_the_windows_folder()
    {
        var info = ElevatedLauncher.StartInfo(Exe, ["--formatar", "abc"]);
        Assert.Equal((Environment.SystemDirectory, "runas", true, Exe), (info.WorkingDirectory, info.Verb, info.UseShellExecute, info.FileName));
        Assert.Equal(["--formatar", "abc"], info.ArgumentList);
    }

    [Fact]
    public async Task Window_leaves_the_drive_before_starting_the_worker()
    {
        Environment.CurrentDirectory = _ops.Root;
        string? during = null;
        await Format(new FakeLauncher(_ => 2) { OnStart = () => during = Environment.CurrentDirectory });
        Assert.Equal(Environment.SystemDirectory, during);
    }

    [Fact]
    public void Worker_leaves_the_drive_first()
    {
        Environment.CurrentDirectory = _ops.Root;
        Worker().Run(["--formatar", "x"]);
        Assert.Equal(Environment.SystemDirectory, Environment.CurrentDirectory);
    }

    [Fact]
    public async Task Saying_no_to_windows_is_not_an_error()
    {
        Assert.IsType<FormatOutcome.Declined>(await Format(new FakeLauncher(new Win32Exception(1223))));
    }

    [Fact]
    public async Task Other_start_errors_are_explained()
    {
        var failure = Failure(await Format(new FakeLauncher(new Win32Exception(2, "english"))));
        Assert.Equal(NotTouched, failure.Safe);
        Assert.DoesNotContain("english", failure.What + failure.Safe + failure.Do);
        Assert.Contains("english", failure.Details);
    }

    [Fact]
    public async Task Any_failure_before_the_elevated_process_exists_means_it_did_not_start()
    {
        // Not one of the errors a pipe usually gives: it used to reach the screen as "wait 15 minutes".
        var launcher = new FakeLauncher(_ => { Assert.Fail("O Windows não pode ser chamado."); return 0; });
        var client = new FormatClient(_catalog, () => new ProtectedPaths([@"C:\"]), launcher, Exe)
        {
            OpenPipe = _ => throw new InvalidOperationException("english"),
        };

        var failure = Failure(await client.RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default));

        Assert.Equal(0, launcher.Starts);
        Assert.Equal(NotTouched, failure.Safe);
        Assert.True(failure.Untouched);
        Assert.DoesNotContain("15 minutos", failure.What + failure.Safe + failure.Do);
        Assert.DoesNotContain("english", failure.What + failure.Safe + failure.Do);
        Assert.Contains("english", failure.Details);
    }

    // ---- A worker that vanishes

    /// <summary>A worker that sends exactly these messages and dies.</summary>
    private static int Say(IReadOnlyList<string> args, params PipeMessage[] messages)
    {
        var request = FormatRequest.TryParse(args[1])!;
        using var pipe = new NamedPipeClientStream(".", request.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        pipe.Connect(3000);
        foreach (var message in (PipeMessage[])[new PipeMessage.Hello(request.Token), .. messages])
            pipe.Write(PipeMessages.Encode(message));
        return 1;
    }

    private static PipeMessage.Progress At(FormatStage stage) => new(new FormatProgress(stage, 5, "x"));

    [Theory]
    [InlineData(null)]
    [InlineData(FormatStage.Checking)]
    [InlineData(FormatStage.Locking)]
    public async Task Death_before_the_table_claims_neither_thing(FormatStage? last)
    {
        var failure = Failure(await Format(new FakeLauncher(args => last is { } s ? Say(args, At(s)) : Say(args))));
        Assert.DoesNotContain(Intact, failure.Safe);
        Assert.DoesNotContain(Gone, failure.Safe);
        Assert.Contains("não dá para ter certeza", failure.Safe);
        Assert.Contains("antes de usar", failure.Do);
    }

    [Theory]
    [InlineData(FormatStage.Partitioning)]
    [InlineData(FormatStage.Formatting)]
    [InlineData(FormatStage.Folders)]
    [InlineData(FormatStage.Verifying)]
    [InlineData(FormatStage.Done)]
    public async Task Death_after_the_table_asks_to_format_again(FormatStage last)
    {
        var failure = Failure(await Format(new FakeLauncher(args => Say(args, At(FormatStage.Locking), At(last)))));
        Assert.Contains(Gone, failure.Safe);
        Assert.DoesNotContain(Intact, failure.Safe);
        Assert.Contains("formate", failure.Do);
    }

    [Fact]
    public async Task Pipe_closed_by_a_worker_still_alive_warns_not_to_unplug()
    {
        var end = new ManualResetEventSlim();
        try
        {
            var failure = Failure(await Format(new FakeLauncher(args =>
            {
                Say(args, At(FormatStage.Formatting));
                end.Wait();
                return 0;
            })));
            Assert.Contains("ainda pode estar gravando", failure.Do);
        }
        finally
        {
            end.Set();
        }
    }

    /// <summary>One window, several attempts, as in the program.</summary>
    private sealed class Launchers(params FakeLauncher[] all) : IWorkerLauncher
    {
        private int _next;
        public LaunchedWorker Start(string exe, IReadOnlyList<string> args) => all[_next++].Start(exe, args);
    }

    public static TheoryData<string> NotStartedAgain => ["check", "swapped", "refused", "start"];

    [Theory]
    [MemberData(nameof(NotStartedAgain))]
    public async Task Attempt_after_a_vanished_one_never_speaks_for_the_previous(string why)
    {
        var end = new ManualResetEventSlim();
        try
        {
            var client = Client(new Launchers(
                new FakeLauncher(args => { Say(args, At(FormatStage.Formatting)); end.Wait(); return 0; }),
                new FakeLauncher(new Win32Exception(2, "english"))));
            Task<FormatOutcome> Try() => client.RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default);
            Assert.False(Failure(await Try()).Untouched);

            if (why == "check") _catalog.OnList = () => throw new IOException("english");
            if (why == "swapped") _catalog.Disks = [];
            if (why == "refused") _catalog.Disks = [Usb() with { IsReadOnly = true }];
            var failure = Failure(await Try());
            Assert.True(failure.Untouched); // it speaks of this attempt only
            Assert.StartsWith(NotTouched, failure.Safe);
            Assert.Contains("anterior", failure.Safe);
            Assert.Contains("ainda pode estar gravando", failure.Safe);
            Assert.DoesNotContain("Nada foi apagado", failure.What + failure.Safe + failure.Do);
            // The usual advice starts with "disconnect", which must wait.
            Assert.StartsWith("Primeiro espere 15 minutos sem desconectar", failure.Do);
        }
        finally { end.Set(); }
    }

    [Fact]
    public async Task Vanished_worker_that_surely_ended_is_not_said_to_be_writing()
    {
        var client = Client(new Launchers(
            new FakeLauncher(args => Say(args, At(FormatStage.Formatting))),
            new FakeLauncher(new Win32Exception(2, "english"))));
        await client.RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default);
        var failure = Failure(await client.RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default));
        Assert.StartsWith(NotTouched, failure.Safe);
        Assert.Contains("anterior", failure.Safe);
        Assert.Contains("pode ter mexido", failure.Safe);
        Assert.DoesNotContain("gravando", failure.Safe + failure.Do);
    }

    [Fact]
    public async Task Good_formatting_of_the_same_disk_ends_the_warning()
    {
        var client = Client(new Launchers(
            new FakeLauncher(args => Say(args, At(FormatStage.Formatting))),
            new FakeLauncher(args => Worker().Run(args)),
            new FakeLauncher(new Win32Exception(2, "english"))));
        Task<FormatOutcome> Try() => client.RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default);
        await Try();
        Assert.IsType<FormatOutcome.Ready>(await Try());
        Assert.Equal(NotTouched, Failure(await Try()).Safe);
    }

    [Fact]
    public async Task Invalid_message_after_the_token_is_treated_as_a_broken_worker()
    {
        var failure = Failure(await Format(new FakeLauncher(args => Say(args, At(FormatStage.Formatting), new PipeMessage.Cancel()))));
        Assert.Contains(Gone, failure.Safe);
    }

    [Fact]
    public async Task Worker_that_dies_before_connecting_fails_without_waiting_the_whole_time()
    {
        var failure = Failure(await Format(new FakeLauncher(_ => 2)).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.DoesNotContain(Intact, failure.Safe);
        Assert.Contains("não dá para ter certeza", failure.Safe);
        Assert.Contains("código 2", failure.Details);
    }

    [Fact]
    public async Task Worker_that_never_connects_times_out_and_is_left_alone()
    {
        var end = new ManualResetEventSlim();
        try
        {
            var launcher = new FakeLauncher(_ => { end.Wait(); return 0; });
            var failure = Failure(await Format(launcher, connect: 0.5));
            Assert.DoesNotContain(Intact, failure.Safe);
            Assert.Contains("ainda pode estar gravando", failure.Do);
            Assert.False(launcher.ExitCode.IsCompleted);
        }
        finally
        {
            end.Set();
        }
    }

    // ---- Who may talk

    [Fact]
    public async Task Other_process_is_dropped_even_with_the_token()
    {
        var launcher = new FakeLauncher(args => Say(args, Ready(@"X:\"))) { Id = Environment.ProcessId + 1 };
        Assert.Contains("não dá para ter certeza", Failure(await Format(launcher, connect: 1)).Safe);
    }

    [Fact]
    public async Task Without_a_process_id_the_token_decides()
    {
        var launcher = new FakeLauncher(args =>
        {
            var name = FormatRequest.TryParse(args[1])!.Pipe;
            using (var stranger = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                stranger.Connect(3000);
                // In one write: the window hangs up as soon as it reads the wrong token, and a second write could find the pipe closed.
                stranger.Write([.. PipeMessages.Encode(new PipeMessage.Hello(Request().Token)), .. PipeMessages.Encode(Ready(@"X:\"))]);
                // The window hangs up on it.
                Assert.Equal(0, stranger.Read(new byte[1]));
            }
            using (var silent = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                silent.Connect(3000);
                Assert.Equal(0, silent.Read(new byte[1]));
            }
            return Worker().Run(args);
        }) { Id = null };
        // The silent program is only dropped when the time for the token runs out, so this test has to wait for it.
        Assert.Equal(new FormatOutcome.Ready(Layout(_ops.Root), NewId), await Format(launcher, hello: 5));
    }

    [Fact]
    public async Task Pipe_is_open_only_to_the_user_administrators_and_system()
    {
        string[] allowed = [];
        await Format(new FakeLauncher(args =>
        {
            using var pipe = new NamedPipeClientStream(".", FormatRequest.TryParse(args[1])!.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            pipe.Connect(3000);
            allowed = [.. pipe.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<PipeAccessRule>().Select(r => r.IdentityReference.Value).Order()];
            return 0;
        }));
        using var me = WindowsIdentity.GetCurrent();
        Assert.Equal(new[] { me.User!.Value, "S-1-5-32-544", "S-1-5-18" }.Order(), allowed);
    }

    // ---- The worker alone

    [Fact]
    public async Task Broken_pipe_does_not_stop_the_formatting()
    {
        var request = Request();
        var window = new NamedPipeServerStream(request.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _ops.OnFormat = report =>
        {
            window.Dispose();
            // The worker only notices at its next write, in its own time: keeps reporting until the log says it did.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!(File.Exists(_log.FilePath) && File.ReadAllText(_log.FilePath).Contains("parou de responder")) && clock.Elapsed < TimeSpan.FromSeconds(60))
            {
                report(0.5);
                Thread.Sleep(20);
            }
        };
        var run = Task.Run(() => Worker().Run(["--formatar", request.ToArgument()]));
        await window.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(new PipeMessage.Hello(request.Token), await PipeMessages.ReadAsync(window, default));
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(90)));
        Assert.Equal(["trava", "lê início", "tabela", "destrava", "formata", "confere"], _ops.Calls);
        var log = File.ReadAllText(_log.FilePath);
        Assert.Contains("a janela do PS2 Kit parou de responder", log);
        Assert.Contains("pronto em", log);
    }

    [Fact]
    public async Task Window_closed_before_the_table_is_not_a_cancel()
    {
        var request = Request();
        var window = new NamedPipeServerStream(request.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _ops.OnLock = () =>
        {
            window.Dispose();
            Assert.False(ListenerHeardCancel()); // the listener noticed the window left; a cancel would still count here
        };
        var run = Task.Run(() => Worker().Run(["--formatar", request.ToArgument()]));
        await window.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(new PipeMessage.Hello(request.Token), await PipeMessages.ReadAsync(window, default));
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(90)));
        Assert.Equal(["trava", "lê início", "tabela", "destrava", "formata", "confere"], _ops.Calls);
    }

    [Fact]
    public async Task Slow_window_gets_every_stage_in_order_but_only_the_newest_percent()
    {
        var request = Request();
        using var window = new NamedPipeServerStream(request.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var flooded = new TaskCompletionSource();
        _ops.OnFormat = report =>
        {
            for (var i = 0; i <= 5000; i++) report(i / 5000.0);
            flooded.SetResult();
        };
        var run = Task.Run(() => Worker().Run(["--formatar", request.ToArgument()]));
        await window.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(60));
        await PipeMessages.ReadAsync(window, default);
        await flooded.Task.WaitAsync(TimeSpan.FromSeconds(20));

        List<FormatProgress> seen = [];
        PipeMessage last;
        while ((last = await PipeMessages.ReadAsync(window, default, _ops.Root)) is PipeMessage.Progress p) seen.Add(p.Value);
        Assert.Equal(Ready(_ops.Root), last);
        Assert.Equal(Enum.GetValues<FormatStage>(), seen.Select(p => p.Stage).Distinct());
        Assert.InRange(seen.Count(p => p.Stage == FormatStage.Formatting), 1, 3);
        Assert.Equal(85, seen.Last(p => p.Stage == FormatStage.Formatting).Percent);
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(90)));
    }

    // ---- Two workers

    [Fact]
    public async Task Second_worker_for_the_same_disk_touches_nothing()
    {
        FormatOutcome? second = null;
        FakeLauncher? other = null;
        _ops.OnLock = () =>
        {
            _ops.OnLock = null;
            other = new FakeLauncher(args => new FormatWorker(() => throw new InvalidOperationException("não devia criar nada"), _mutex).Run(args));
            second = Format(other).GetAwaiter().GetResult();
        };
        Assert.IsType<FormatOutcome.Ready>(await Format(new FakeLauncher(args => Worker().Run(args))));
        var failure = Failure(second!);
        Assert.Contains("Outra formatação", failure.What);
        Assert.Contains("Esta tentativa não mexeu no disco", failure.Safe);
        Assert.DoesNotContain(Intact, failure.Safe); // the other one may be erasing it
        Assert.Equal(4, await other!.ExitCode);
        Assert.Equal(["trava", "lê início", "tabela", "destrava", "formata", "confere"], _ops.Calls);

        // Released at the end: the next one is accepted.
        Assert.IsType<FormatOutcome.Ready>(await Format(new FakeLauncher(args => Worker().Run(args))));
    }

    [Fact]
    public async Task Mutex_left_by_a_dead_worker_is_taken_over()
    {
        using var left = new Mutex(false, _mutex + "4");
        var dead = new Thread(() => left.WaitOne());
        dead.Start();
        dead.Join();
        Assert.IsType<FormatOutcome.Ready>(await Format(new FakeLauncher(args => Worker().Run(args))));
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("other kind")]
    public async Task Mutex_that_cannot_be_opened_refuses(string why)
    {
        var nobody = new MutexSecurity();
        nobody.SetSecurityDescriptorSddlForm("D:P"); // an empty list of rules: no one else may open it
        using WaitHandle owner = why == "denied"
            ? MutexAcl.Create(false, _mutex + "4", out _, nobody)
            : new EventWaitHandle(false, EventResetMode.ManualReset, _mutex + "4");
        var launcher = new FakeLauncher(args => Worker().Run(args));
        Assert.Contains("Outra formatação", Failure(await Format(launcher)).What);
        Assert.Equal(4, await launcher.ExitCode);
        Assert.Empty(_ops.Calls);
    }

    [Fact]
    public async Task Window_that_stops_reading_does_not_stop_the_formatting()
    {
        var request = Request();
        using var window = new NamedPipeServerStream(request.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _ops.OnFormat = report => { for (var i = 0; i < 5000; i++) report(i / 5000.0); };
        // Short patience: nobody reads, so the worker leaves only when the time to deliver the result runs out.
        var run = Task.Run(() => Worker(patience: 5).Run(["--formatar", request.ToArgument()]));
        await window.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(60));
        await PipeMessages.ReadAsync(window, default);
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(90)));
        Assert.Contains("confere", _ops.Calls);
    }

    [Fact]
    public async Task Anything_but_cancel_from_the_window_is_ignored()
    {
        var request = Request();
        using var window = new NamedPipeServerStream(request.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _ops.OnLock = () => Assert.False(ListenerHeardCancel()); // the message below was read while a cancel would still count
        var run = Task.Run(() => Worker().Run(["--formatar", request.ToArgument()]));
        await window.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(new PipeMessage.Hello(request.Token), await PipeMessages.ReadAsync(window, default));
        await PipeMessages.WriteAsync(window, Ready(@"C:\"));
        PipeMessage last;
        do last = await PipeMessages.ReadAsync(window, default, _ops.Root);
        while (last is PipeMessage.Progress);
        Assert.Equal(Ready(_ops.Root), last);
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(90)));
    }

    [Fact]
    public void Worker_without_a_window_touches_nothing()
    {
        var worker = new FormatWorker(() => throw new InvalidOperationException(), _mutex, TimeSpan.FromSeconds(0.3));
        Assert.Equal(3, worker.Run(["--formatar", Request().ToArgument()]));
    }

    [Theory]
    [InlineData(@"C:\", @"G:\")]
    [InlineData(@"G:\", @"C:\")]
    public async Task Protected_places_of_both_processes_count(string own, string sent)
    {
        _paths = new ProtectedPaths([own]);
        var launcher = new FakeLauncher(args =>
        {
            var request = FormatRequest.TryParse(args[1])!;
            return Worker().Run([args[0], (request with { ProtectedRoots = [sent] }).ToArgument()]);
        });
        Assert.Contains("guarda o próprio PS2 Kit", Failure(await Format(launcher)).What);
        Assert.Empty(_ops.Calls);
    }

    [Fact]
    public async Task Unresolved_place_of_the_worker_still_refuses()
    {
        _paths = new ProtectedPaths([@"C:\"]) { Unresolved = "x" };
        Assert.Contains(Intact, Failure(await Format(new FakeLauncher(args => Worker().Run(args)))).Safe);
        Assert.Empty(_ops.Calls);
    }

    [Fact]
    public async Task Disk_of_the_games_folder_or_of_a_backup_is_refused_before_windows_asks()
    {
        var launcher = new FakeLauncher(_ => { Assert.Fail("O Windows não pode ser chamado."); return 0; });
        var paths = new ProtectedPaths([@"C:\"]) { UserRoots = [@"G:\"] };
        var failure = Failure(await Client(launcher, paths: paths).RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default));
        Assert.Equal(DiskPolicy.UserData, failure.What);
        Assert.True(failure.Untouched);
        Assert.Empty(_ops.Calls);
    }

    [Fact]
    public async Task Window_sends_the_users_places_too_and_the_worker_refuses_by_them()
    {
        // The window lets it through (as if the folder had been chosen in between); the elevated process still knows.
        var launcher = new FakeLauncher(args =>
        {
            var request = FormatRequest.TryParse(args[1])!;
            return Worker().Run([args[0], (request with { ProtectedRoots = new ProtectedPaths([@"C:\"]) { UserRoots = [@"G:\"] }.AllRoots }).ToArgument()]);
        });
        Assert.Contains(Intact, Failure(await Format(launcher)).Safe);
        Assert.Empty(_ops.Calls);

        FormatRequest? sent = null;
        var other = new FakeLauncher(args => { sent = FormatRequest.TryParse(args[1]); return 0; });
        await Client(other, paths: new ProtectedPaths([@"C:\"]) { UserRoots = [@"E:\", @"C:\"] })
            .RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default);
        Assert.Equal([@"C:\", @"E:\"], sent!.ProtectedRoots);
    }

    [Fact]
    public async Task Window_sends_its_protected_places()
    {
        FormatRequest? request = null;
        var launcher = new FakeLauncher(args => { request = FormatRequest.TryParse(args[1]); return 0; });
        await Client(launcher, paths: new ProtectedPaths([@"C:\", @"E:\"])).RunAsync(Usb().Identity, ProfileId.Ps3Fat32, _progress, default);
        Assert.Equal([@"C:\", @"E:\"], request!.ProtectedRoots);
        Assert.Equal((Usb().Identity, ProfileId.Ps3Fat32), (request.Disk, request.Profile));
    }

    // ---- Fakes

    private sealed class Progress : IProgress<FormatProgress>
    {
        public List<FormatProgress> Seen { get; } = [];
        public void Report(FormatProgress value)
        {
            Seen.Add(value);
            throw new InvalidOperationException("a screen that fails must not lose the result");
        }
    }

    private sealed class FakeCatalog(params DiskInfo[] disks) : IDiskCatalog
    {
        public DiskInfo[] Disks { get; set; } = disks;
        public Action? OnList { get; set; }
        public int Reads { get; private set; }
        public IReadOnlyList<DiskInfo> List()
        {
            Reads++;
            OnList?.Invoke();
            return Disks;
        }
    }

    private sealed class FakeLauncher : IWorkerLauncher
    {
        private readonly Func<IReadOnlyList<string>, int>? _work;
        private readonly Exception? _error;

        public FakeLauncher(Func<IReadOnlyList<string>, int> work) => _work = work;
        public FakeLauncher(Exception error) => _error = error;

        public int Starts { get; private set; }
        public string? Exe { get; private set; }
        public int? Id { get; init; } = Environment.ProcessId;
        public Task<int> ExitCode { get; private set; } = Task.FromResult(-1);

        public Action? OnStart { get; init; }

        public LaunchedWorker Start(string exe, IReadOnlyList<string> args)
        {
            Starts++;
            OnStart?.Invoke();
            Exe = exe;
            if (_error is not null) throw _error;
            ExitCode = Task.Factory.StartNew(() => _work!(args), TaskCreationOptions.LongRunning);
            return new LaunchedWorker(Id, Code());

            async Task<int?> Code() => await ExitCode;
        }
    }

    private sealed class FakeOps(string root) : IDiskOps
    {
        private FormatPlan? _plan;

        public string Root { get; } = root;
        public List<string> Calls { get; } = [];
        public DiskInfo? Disk { get; private set; }
        public bool? FormatForced => null;
        /// <summary>Block 0 of the fake disk: empty, or with the mark of the classic PS2 format.</summary>
        public byte[] Start { get; set; } = new byte[512];
        public bool Apa { set => Start = value ? ApaStart : new byte[512]; }
        public Action? OnLock { get; set; }
        public Action<Action<double>>? OnFormat { get; set; }

        public IDisposable LockVolumes(DiskInfo d)
        {
            Calls.Add("trava");
            OnLock?.Invoke();
            return new Unlock(Calls);
        }

        public byte[] ReadFirstSector(DiskInfo d)
        {
            Calls.Add("lê início");
            return Start;
        }

        public void WriteSinglePartition(DiskInfo d, FormatPlan p, IProgress<double>? progress)
        {
            Calls.Add("tabela");
            (Disk, _plan) = (d, p);
        }

        public string FormatVolume(DiskInfo d, FormatPlan p, IProgress<double>? progress, CancellationToken ct)
        {
            Calls.Add("formata");
            progress!.Report(0.5);
            OnFormat?.Invoke(progress.Report);
            return Root;
        }

        public DiskReadBack ReadBack(int diskNumber)
        {
            Calls.Add("confere");
            var p = _plan!;
            return p.UseGpt
                ? new(new(false, 1, 0, false, p.OffsetBytes, p.Profile.FileSystem, p.ClusterBytes, p.Profile.Label, Root, BasicData), GptId)
                : new(new(true, 1, p.Profile.MbrType, false, p.OffsetBytes, p.Profile.FileSystem, p.ClusterBytes, p.Profile.Label, Root), NewId);
        }

        private sealed class Unlock(List<string> calls) : IDisposable
        {
            public void Dispose() => calls.Add("destrava");
        }
    }

    // ---- Stage 11: HD interno do PS2 (GPT id, partition type, APA)

    /// <summary>The GPT type "basic data" (DiskNative is internal to the core).</summary>
    private static readonly Guid BasicData = new("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7");
    private static readonly string ApaMark = new('C', 64);

    /// <summary>Block 0 of a disk in the classic PS2 format: "APA" and a zero byte from byte 4.</summary>
    private static readonly byte[] ApaStart = [0x12, 0x34, 0, 0, (byte)'A', (byte)'P', (byte)'A', 0, .. new byte[504]];

    private const string GptId = "GPT:{0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0}";
    private const long TiB = 1_099_511_627_776;

    [Fact]
    public void Request_carries_the_mark_of_the_block_0_for_any_goal()
    {
        foreach (var goal in Enum.GetValues<ProfileId>())
        {
            var back = FormatRequest.TryParse(FormatRequest.Create(Usb().Identity, goal, [@"C:\"], ApaMark).ToArgument());
            Assert.NotNull(back);
            Assert.Equal(ApaMark, back.EraseApaMark);
        }
        Assert.Null(FormatRequest.TryParse(FormatRequest.Create(Usb().Identity, ProfileId.Ps2ExFat, [@"C:\"]).ToArgument())!.EraseApaMark);
        Assert.Null(FormatRequest.TryParse(FormatRequest.Create(Usb().Identity, ProfileId.Ps2ExFat, [@"C:\"], ApaMark.ToLowerInvariant()).ToArgument()));
    }

    [Fact]
    public void Request_of_version_1_is_refused()
    {
        Assert.Equal(3, FormatRequest.CurrentVersion);
        Assert.Equal(2, PipeMessages.Version);
        Assert.Null(FormatRequest.TryParse(Edited(j => { j["Version"] = 1; j.Remove("EraseApaMark"); })));
    }

    [Theory]
    [InlineData("MBR:AAAABBBB", true)]
    [InlineData(GptId, true)]
    [InlineData(null, true)]
    [InlineData("GPT:{0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0}", false)]   // lower case: never what the worker writes
    [InlineData("GPT:0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0", false)]     // no braces
    [InlineData("GPT:{0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0}\n", false)]
    [InlineData("GPT:{0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F}", false)]    // one digit short
    [InlineData("GPT:{}", false)]
    [InlineData("MBR:AAAABBB", false)]
    public async Task Ready_message_accepts_the_gpt_id_and_refuses_a_malformed_one(string? id, bool ok)
    {
        var layout = id is not null && id.StartsWith("GPT") ? Layout(@"G:\") with { IsMbr = false, MbrType = 0, PartitionType = BasicData } : Layout(@"G:\");
        using var stream = new MemoryStream(PipeMessages.Encode(new PipeMessage.Ready(layout, id)));
        if (ok) Assert.IsType<PipeMessage.Ready>(await PipeMessages.ReadAsync(stream, default));
        else await Assert.ThrowsAsync<InvalidDataException>(() => PipeMessages.ReadAsync(stream, default));
    }

    [Fact]
    public async Task Layout_with_partition_type_and_failure_kind_survive_the_pipe()
    {
        var gpt = new ActualLayout(false, 1, 0, false, 1_048_576, "exFAT", 131072, "PS2", @"G:\", BasicData);
        var apa = new DiskFailure("a", "b", "c", "d") { Untouched = true, Kind = FailureKind.ApaFound, ApaMark = ApaMark };
        using var stream = new MemoryStream();
        await PipeMessages.WriteAsync(stream, new PipeMessage.Ready(gpt, GptId));
        await PipeMessages.WriteAsync(stream, new PipeMessage.Failed(apa));
        stream.Position = 0;
        Assert.Equal(new PipeMessage.Ready(gpt, GptId), await PipeMessages.ReadAsync(stream, default));
        var back = Assert.IsType<PipeMessage.Failed>(await PipeMessages.ReadAsync(stream, default));
        Assert.Equal(apa, back.Failure);
        Assert.Equal(FailureKind.ApaFound, back.Failure.Kind);
    }

    [Fact]
    public async Task Client_uses_the_limit_of_the_goal_before_asking_windows()
    {
        var big = Usb() with { SizeBytes = 3 * TiB };
        _catalog.Disks = [big];

        var refused = new FakeLauncher(args => Worker().Run(args));
        var failure = Failure(await Client(refused, pending: HddOn).RunAsync(big.Identity, ProfileId.Ps2ExFat, _progress, default));
        Assert.Equal(DiskPolicy.Over2Tb, failure.What);
        Assert.Equal(0, refused.Starts);

        var asked = new FakeLauncher(args => Worker().Run(args));
        var ready = Assert.IsType<FormatOutcome.Ready>(await Client(asked, pending: HddOn).RunAsync(big.Identity, ProfileId.Ps2HddExFat, _progress, default));
        Assert.Equal(1, asked.Starts);
        Assert.Equal(GptId, ready.LayoutId);
        Assert.Equal(BasicData, ready.Layout.PartitionType);
        Assert.Equal(["trava", "lê início", "tabela", "destrava", "formata", "confere"], _ops.Calls);
    }

    [Theory]
    [InlineData(ProfileId.Ps2ExFat)]
    [InlineData(ProfileId.Ps2HddExFat)]
    public async Task Apa_found_by_the_worker_reaches_the_window_with_its_mark_and_that_mark_goes_on(ProfileId goal)
    {
        _ops.Apa = true;
        var failure = Failure(await Client(new FakeLauncher(args => Worker().Run(args)), pending: HddOn)
            .RunAsync(Usb().Identity, goal, _progress, default));
        Assert.Equal(FailureKind.ApaFound, failure.Kind);
        Assert.Equal(ApaHeader.Mark(ApaStart), failure.ApaMark);
        Assert.True(failure.Untouched);
        Assert.DoesNotContain("tabela", _ops.Calls);

        // Another disk with the same identity in its place: the mark of the first does not erase it.
        _ops.Calls.Clear();
        _ops.Start = (byte[])ApaStart.Clone();
        _ops.Start[300] = 7;
        var again = Failure(await Client(new FakeLauncher(args => Worker().Run(args)), pending: HddOn)
            .RunAsync(Usb().Identity, goal, _progress, default, failure.ApaMark));
        Assert.Equal(FailureKind.ApaFound, again.Kind);
        Assert.Equal(ApaHeader.Mark(_ops.Start), again.ApaMark);
        Assert.DoesNotContain("tabela", _ops.Calls);

        _ops.Calls.Clear();
        Assert.IsType<FormatOutcome.Ready>(await Client(new FakeLauncher(args => Worker().Run(args)), pending: HddOn)
            .RunAsync(Usb().Identity, goal, _progress, default, again.ApaMark));
        Assert.Contains("tabela", _ops.Calls);
    }

    [Fact]
    public async Task Malformed_mark_never_reaches_windows()
    {
        var launcher = new FakeLauncher(args => Worker().Run(args));
        var failure = Failure(await Client(launcher, pending: HddOn).RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default, "abc"));
        Assert.Equal(0, launcher.Starts);
        Assert.Equal(NotTouched, failure.Safe);
    }

    [Fact]
    public async Task Failed_message_carries_a_mark_only_with_the_classic_format()
    {
        foreach (var bad in (DiskFailure[])
            [
                new("a", "b", "c", "d") { Kind = FailureKind.ApaFound },                                   // no mark
                new("a", "b", "c", "d") { Kind = FailureKind.ApaFound, ApaMark = ApaMark.ToLowerInvariant() },
                new("a", "b", "c", "d") { Kind = FailureKind.ApaFound, ApaMark = ApaMark[1..] },
                new("a", "b", "c", "d") { Kind = FailureKind.Other, ApaMark = ApaMark },                  // a mark without APA
                new("a", "b", "c", "d") { Kind = (FailureKind)9 },
            ])
        {
            using var stream = new MemoryStream(PipeMessages.Encode(new PipeMessage.Failed(bad)));
            await Assert.ThrowsAsync<InvalidDataException>(() => PipeMessages.ReadAsync(stream, default));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Hidden_hdd_goal_is_refused_before_windows_asks_anything(bool withMark)
    {
        var launcher = new FakeLauncher(args => Worker().Run(args));
        var hidden = new PendingFeatures(MemoryCardWrites: true, InternalHdd: false);
        var failure = Failure(await Client(launcher, pending: hidden).RunAsync(Usb().Identity, ProfileId.Ps2HddExFat, _progress, default, withMark ? ApaMark : null));
        Assert.Equal(0, launcher.Starts);
        Assert.Equal(0, _catalog.Reads);
        Assert.Equal(NotTouched, failure.Safe);
        Assert.Empty(_ops.Calls);

        // The other goals do not depend on the option.
        Assert.IsType<FormatOutcome.Ready>(await Client(launcher, pending: hidden).RunAsync(Usb().Identity, ProfileId.Ps2ExFat, _progress, default));
    }

    [Fact]
    public async Task Unknown_goal_is_refused_before_windows_asks_anything()
    {
        var launcher = new FakeLauncher(args => Worker().Run(args));
        var failure = Failure(await Client(launcher, pending: HddOn).RunAsync(Usb().Identity, (ProfileId)99, _progress, default));
        Assert.Equal(0, launcher.Starts);
        Assert.Equal(NotTouched, failure.Safe);
    }

    [Fact]
    public async Task Ready_layout_must_match_the_kind_of_its_id()
    {
        var mbr = Layout(@"G:\");
        var gpt = mbr with { IsMbr = false, MbrType = 0, PartitionType = BasicData };
        foreach (var (layout, id) in ((ActualLayout, string?)[])
            [(gpt, NewId), (mbr with { PartitionType = BasicData }, NewId), (gpt with { PartitionType = null }, GptId),
             (gpt with { PartitionType = Guid.NewGuid() }, GptId), (gpt with { IsMbr = true }, GptId), (gpt, null)])
        {
            using var stream = new MemoryStream(PipeMessages.Encode(new PipeMessage.Ready(layout, id)));
            await Assert.ThrowsAsync<InvalidDataException>(() => PipeMessages.ReadAsync(stream, default));
        }
        foreach (var (layout, id) in ((ActualLayout, string?)[])[(mbr, NewId), (mbr, null), (gpt, GptId)])
        {
            using var stream = new MemoryStream(PipeMessages.Encode(new PipeMessage.Ready(layout, id)));
            Assert.IsType<PipeMessage.Ready>(await PipeMessages.ReadAsync(stream, default));
        }
    }

    [Theory]
    [InlineData(nameof(Strings.Elevation_VanishedUnsure))]
    [InlineData(nameof(Strings.Elevation_VanishedGone))]
    [InlineData(nameof(Strings.Elevation_VanishedUnsureDo))]
    [InlineData(nameof(Strings.Elevation_VanishedGoneDo))]
    [InlineData(nameof(Strings.Elevation_StillRunning))]
    [InlineData(nameof(Strings.Elevation_OtherWorkerWhat))]
    [InlineData(nameof(Strings.Elevation_OtherWorkerSafe))]
    [InlineData(nameof(Strings.Elevation_OtherWorkerDo))]
    public void Texts_of_a_disk_that_may_have_been_written_say_disk(string name)
    {
        var text = Strings.ResourceManager.GetString(name, System.Globalization.CultureInfo.InvariantCulture)!;
        Assert.DoesNotContain("pendrive", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("disco", text);
    }
}
