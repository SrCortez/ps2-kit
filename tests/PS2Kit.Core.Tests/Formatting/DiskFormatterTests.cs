using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>Only fakes: no disk is opened here. The "drive" is a temporary folder.</summary>
public sealed class DiskFormatterTests : IDisposable
{
    private const string Serial = "4150344C3631350F";
    private const string Intact = "Nada foi apagado";
    private const string Gone = "precisa ser formatado de novo";
    private const string PcSafe = "PC não foi afetado";

    private readonly string _dir = Directory.CreateTempSubdirectory("ps2kit-formatador-").FullName;
    private readonly List<string> _calls = [];
    private readonly FakeCatalog _catalog;
    private readonly FakeOps _ops;
    private readonly DiskLog _log;

    public DiskFormatterTests()
    {
        Directory.CreateDirectory(Root);
        _catalog = new FakeCatalog(_calls, Usb());
        _ops = new FakeOps(_calls, Root);
        _log = new DiskLog(Path.Combine(_dir, "log", "discos.log"));
    }

    private string Root => Path.Combine(_dir, "pendrive") + Path.DirectorySeparatorChar;
    private string LogText => File.ReadAllText(_log.FilePath);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static DiskInfo Usb() =>
        new(4, "Cruzer Blade", Serial, "ID-1", 7, 8_002_732_032, false, false, false, 512, [])
        {
            VolumesComplete = true,
            LayoutId = "MBR:11112222",
        };

    private DiskFormatter Formatter(DiskLog? log = null, bool allowVirtual = false) =>
        new(_catalog, _ops, new ProtectedPaths([]), log ?? _log, allowVirtual, _ => _calls.Add("espera"));

    private string Run(ProfileId profile = ProfileId.Ps2ExFat, IProgress<FormatProgress>? progress = null, CancellationToken ct = default) =>
        Formatter().Run(Usb().Identity, profile, progress, ct).Layout.Root;

    private DiskFailure Fails(ProfileId profile = ProfileId.Ps2ExFat)
    {
        var failure = Assert.Throws<DiskFormatException>(() => Run(profile)).Failure;
        Assert.All([failure.What, failure.Safe, failure.Do, failure.Details], t => Assert.False(string.IsNullOrWhiteSpace(t)));
        Assert.Contains(PcSafe, failure.Safe);
        Assert.DoesNotContain("english", failure.What + failure.Safe + failure.Do);
        Assert.DoesNotContain("pronto", LogText);
        return failure;
    }

    private static readonly string[] FullOrder =
        ["lista", "trava", "lista", "lê início", "tabela", "destrava", "lista", "formata", "lista", "confere"];

    [Theory]
    [InlineData(ProfileId.Ps2ExFat, "DVD")]
    [InlineData(ProfileId.Ps2Fat32, "POPS")]
    [InlineData(ProfileId.Ps3Fat32, "PS3ISO")]
    public void Runs_every_step_in_order(ProfileId profile, string folder)
    {
        Assert.Equal(Root, Run(profile));
        Assert.Equal(FullOrder, _calls);
        Assert.True(Directory.Exists(Path.Combine(Root, folder)));
        Assert.Empty(Directory.GetFiles(Root)); // the test file is gone
    }

    [Theory]
    [InlineData("MBR:AAAABBBB")]
    [InlineData(null)] // unknown: the formatting is still good
    public void Returns_the_table_id_of_the_same_reading_it_verified(string? id)
    {
        _ops.NewLayoutId = id;
        Assert.Equal(id, Formatter().Run(Usb().Identity, ProfileId.Ps2ExFat, null, default).LayoutId);
        Assert.Equal(FullOrder, _calls); // read once, in the same order as always
    }

    [Theory]
    [InlineData(null)]
    [InlineData("trava")]
    [InlineData("formata")]
    public void Pc_is_kept_awake_until_the_end(string? failAt)
    {
        if (failAt is not null) _ops.FailAt = (failAt, new IOException("english"));
        var formatter = new DiskFormatter(_catalog, _ops, new ProtectedPaths([]), _log, false, _ => { }, () =>
        {
            _calls.Add("acordado");
            return new Ended(() => _calls.Add("pode dormir"));
        });
        var error = Record.Exception(() => formatter.Run(Usb().Identity, ProfileId.Ps2ExFat, null, default));
        Assert.Equal(failAt is not null, error is DiskFormatException);
        Assert.Equal(("acordado", "pode dormir"), (_calls[0], _calls[^1]));
        Assert.Equal(2, _calls.Count(c => c is "acordado" or "pode dormir"));
    }

    private sealed class Ended(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    [Fact]
    public void Disk_whose_partitions_are_not_readable_yet_is_waited_for_after_the_new_table()
    {
        var unread = Usb() with { PartitionsUnread = true };
        _catalog.SetReads([[Usb()], [Usb()], [unread], [unread], [Usb()]]);
        Run();
        Assert.Equal(2, _calls.Count(c => c == "espera"));
    }

    [Theory]
    [InlineData("trava", true)]
    [InlineData("tabela", false)]
    [InlineData("formata", false)]
    [InlineData("confere", false)]
    public void Only_a_failure_before_the_first_write_is_marked_untouched(string step, bool untouched)
    {
        _ops.FailAt = (step, new IOException("english"));
        var failure = Fails();
        Assert.Equal(untouched, failure.Untouched);
        Assert.Equal(untouched, failure.Safe.Contains(Intact));
    }

    [Fact]
    public void Refusal_of_the_writer_before_writing_is_marked_untouched()
    {
        _ops.FailAt = ("tabela", new DiskUntouchedException("english"));
        Assert.True(Fails().Untouched);
    }

    [Fact]
    public void Refused_or_swapped_disk_is_marked_untouched_and_one_swapped_after_the_table_is_not()
    {
        _catalog.SetReads([[Usb() with { BusType = 11 }]]);
        Assert.True(Fails().Untouched);
        _catalog.SetReads([[Usb() with { Serial = "OUTRO" }]]);
        Assert.True(Fails().Untouched);
        _catalog.SetReads([[Usb()], [Usb()], [Usb() with { Serial = "OUTRO" }]]);
        Assert.False(Fails().Untouched);
    }

    public static TheoryData<string> Changes => ["serial", "unique", "size", "layout", "missing", "twice"];

    private static DiskInfo[] Changed(string what) => what switch
    {
        "serial" => [Usb() with { Serial = "OUTRO" }],
        "unique" => [Usb() with { UniqueId = "OUTRO" }],
        "size" => [Usb() with { SizeBytes = 8_002_732_544 }],
        "layout" => [Usb() with { LayoutId = "MBR:99999999" }],
        "missing" => [Usb() with { Number = 5 }],
        "twice" => [Usb(), Usb()],
        _ => throw new ArgumentOutOfRangeException(nameof(what)),
    };

    [Theory, MemberData(nameof(Changes))]
    public void Swapped_disk_is_refused_and_nothing_is_called(string change)
    {
        _catalog.SetReads([Changed(change)]);
        Assert.Contains(Intact, Fails().Safe);
        Assert.Equal(["lista"], _calls);
    }

    [Theory, MemberData(nameof(Changes))]
    public void Disk_swapped_while_locking_is_refused_before_the_table(string change)
    {
        _catalog.SetReads([[Usb()], Changed(change)]);
        Assert.Contains(Intact, Fails().Safe);
        Assert.Equal(["lista", "trava", "lista", "destrava"], _calls);
        Assert.DoesNotContain("vai apagar", LogText);
    }

    [Fact]
    public void Disk_that_becomes_system_while_locking_is_refused()
    {
        _catalog.SetReads([[Usb()], [Usb() with { IsBoot = null }]]);
        Assert.Contains(Intact, Fails().Safe);
        Assert.DoesNotContain("tabela", _calls);
    }

    [Fact]
    public void Locked_volumes_may_be_unreadable_in_the_second_reading()
    {
        _catalog.SetReads([[Usb()], [Usb() with { VolumesComplete = false }], [Usb()]]);
        Assert.Equal(Root, Run());
    }

    [Theory]
    [InlineData(11)]
    [InlineData(17)]
    [InlineData(15)]
    [InlineData(null)]
    public void Ineligible_disk_never_reaches_disk_ops(int? bus)
    {
        _catalog.SetReads([[Usb() with { BusType = bus }]]);
        Assert.Contains(Intact, Fails().Safe);
        Assert.Equal(["lista"], _calls);
    }

    [Fact]
    public void Public_constructor_refuses_a_virtual_disk_and_the_internal_one_may_accept_it()
    {
        _catalog.SetReads([[Usb() with { BusType = 15 }]]);
        Assert.Throws<DiskFormatException>(() => new DiskFormatter(_catalog, _ops, new ProtectedPaths([]), _log)
            .Run(Usb().Identity, ProfileId.Ps2ExFat, null, default));
        Assert.Equal(["lista"], _calls);
        Assert.Equal(Root, Formatter(allowVirtual: true).Run(Usb().Identity, ProfileId.Ps2ExFat, null, default).Layout.Root);
    }

    [Fact]
    public void Impossible_plan_stops_before_locking()
    {
        var small = Usb() with { SizeBytes = 100L * 1_048_576 };
        _catalog.SetReads([[small]]);
        var e = Assert.Throws<DiskFormatException>(() => Formatter().Run(small.Identity, ProfileId.Ps2Fat32, null, default));
        Assert.Contains(Intact, e.Failure.Safe);
        Assert.Contains("pequeno demais", e.Failure.What);
        Assert.Equal(["lista"], _calls);
    }

    [Fact]
    public void Unknown_profile_stops_before_locking()
    {
        Assert.Contains(Intact, Fails((ProfileId)99).Safe);
        Assert.DoesNotContain("trava", _calls);
    }

    [Fact]
    public void Catalog_failure_says_nothing_was_erased()
    {
        _catalog.Failure = new IOException("english");
        Assert.Contains(Intact, Fails().Safe);
        Assert.Equal(["lista"], _calls);
    }

    [Fact]
    public void Volume_in_use_stops_before_partitioning()
    {
        _ops.FailAt = ("trava", new VolumeInUseException("english"));
        var f = Fails();
        Assert.Contains("em uso", f.What);
        Assert.Contains(Intact, f.Safe);
        Assert.Contains("Explorador", f.Do);
        Assert.Contains("english", f.Details);
        Assert.Equal(["lista", "trava"], _calls);
    }

    [Theory]
    [InlineData("tabela")]
    [InlineData("formata")]
    public void Refusal_by_windows_after_the_first_write_blames_the_other_program_and_not_the_cable(string step)
    {
        _ops.FailAt = (step, new VolumeInUseException("english") { Programs = ["LibreHardwareMonitor"] });
        var f = Fails();
        Assert.Contains("Outro programa pode", f.What);
        Assert.Contains("Pode ser: LibreHardwareMonitor.", f.What);
        Assert.Contains("Feche LibreHardwareMonitor", f.Do);
        Assert.DoesNotContain("desconect", f.What + f.Do, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Gone, f.Safe);
        Assert.False(f.Untouched);

        _ops.FailAt = (step, new VolumeInUseException("english"));
        f = Fails();
        Assert.EndsWith("Outro programa pode estar usando o disco.", f.What);
        Assert.Contains("antivírus", f.Do);
        Assert.Contains("Feche os programas", f.Do);
        Assert.Contains("english", f.Details);
    }

    [Fact]
    public void Disk_changed_in_the_middle_is_told_as_a_swap_and_as_erased()
    {
        _ops.FailAt = ("tabela", new DiskChangedException("english"));
        var f = Fails();
        Assert.StartsWith("Não consegui confirmar o que gravei", f.What);
        Assert.Contains("trocado ou desconectado", f.What);
        Assert.Contains(Gone, f.Safe);
        Assert.Contains("outro pendrive, cartão ou HD", f.Do);
        Assert.Contains("falsificado ou com defeito", f.Do);
        Assert.Contains("use outro", f.Do);
        Assert.False(f.Untouched);
    }

    [Theory]
    [InlineData(true, "sim", false)]
    [InlineData(true, "sim", true)]
    [InlineData(false, "não", false)]
    [InlineData(false, "não", true)]
    public void Log_says_whether_the_windows_format_was_forced_also_when_it_fails(bool forced, string word, bool fails)
    {
        _ops.FormatForced = forced;
        var seen = new Recorder();
        if (fails)
        {
            _ops.FailAt = ("formata", new VolumeInUseException("english"));
            var f = Fails();
            Assert.DoesNotContain("Force", f.What + f.Safe + f.Do + f.Details);
        }
        else
        {
            Run(ProfileId.Ps2ExFat, seen);
        }
        Assert.Single(File.ReadAllLines(_log.FilePath), l => l.EndsWith($"| Formatting | Format do Windows com Force: {word}", StringComparison.Ordinal));
        Assert.DoesNotContain(seen.Items, i => i.Text.Contains("Force"));
    }

    [Fact]
    public void Log_says_nothing_about_force_when_windows_did_not_format()
    {
        Run(ProfileId.Ps2Fat32, new Recorder());
        Assert.DoesNotContain("Force", LogText);
    }

    [Fact]
    public void Volume_in_use_names_the_program_when_it_is_known()
    {
        _ops.FailAt = ("trava", new VolumeInUseException("english") { Programs = ["um", "dois"] });
        var f = Fails();
        Assert.Contains("em uso por outro programa. Pode ser: um, dois.", f.What);
        Assert.Contains(Intact, f.Safe);
    }

    [Fact]
    public void Our_fat32_moves_the_bar_while_the_table_step_writes_it()
    {
        var seen = new Recorder();
        Run(ProfileId.Ps2Fat32, seen);
        Assert.Contains(seen.Items, i => i is { Stage: FormatStage.Partitioning, Percent: 43, Text: "Apagando e gravando o FAT32" });
        Assert.Equal(seen.Items.Select(i => i.Percent).Order(), seen.Items.Select(i => i.Percent));
        Assert.DoesNotContain(seen.Items, i => i.Text == "Formatando");
    }

    [Fact]
    public void Disk_that_cannot_be_opened_is_not_called_in_use()
    {
        _ops.FailAt = ("trava", new IOException("english"));
        var f = Fails();
        Assert.DoesNotContain("em uso", f.What);
        Assert.Contains("ler ou abrir", f.What);
        Assert.Contains(Intact, f.Safe);
        Assert.Equal(["lista", "trava"], _calls);
    }

    [Fact]
    public void Refusal_on_the_disk_handle_says_nothing_was_erased()
    {
        _ops.FailAt = ("tabela", new DiskUntouchedException("english"));
        Assert.Contains(Intact, Fails().Safe);
        Assert.Equal(["lista", "trava", "lista", "lê início", "tabela", "destrava"], _calls);
    }

    [Theory]
    [InlineData("tabela")]
    [InlineData("formata")]
    [InlineData("confere")]
    public void Drive_pulled_midway_explains_what_is_safe(string step)
    {
        _ops.FailAt = (step, new IOException("english"));
        var f = Fails();
        Assert.Contains(Gone, f.Safe);
        Assert.DoesNotContain(Intact, f.Safe);
        Assert.Contains("ormat", f.Do);
        // Nothing but the release of the locks comes after the failed step.
        Assert.Equal(FullOrder.TakeWhile(c => c != step).Append(step).Concat(step == "tabela" ? ["destrava"] : []), _calls);
    }

    [Fact]
    public void An_untouched_refusal_after_the_table_never_claims_the_contents_are_safe()
    {
        _ops.FailAt = ("formata", new DiskUntouchedException("english"));
        Assert.DoesNotContain(Intact, Fails().Safe);
    }

    [Fact]
    public void Folders_that_cannot_be_created_are_a_failure()
    {
        File.WriteAllText(Path.Combine(Root, "DVD"), "a file where a folder should be");
        Assert.Contains(Gone, Fails().Safe);
        Assert.DoesNotContain("confere", _calls);
    }

    [Theory]
    [InlineData(2, "formata")]
    [InlineData(3, "confere")]
    public void Disk_swapped_after_the_table_stops_everything(int reading, string never)
    {
        var reads = Enumerable.Repeat(new[] { Usb() }, 4).ToArray();
        reads[reading] = [Usb() with { Serial = "OUTRO" }];
        _catalog.SetReads(reads);
        Assert.Contains(Gone, Fails().Safe);
        Assert.DoesNotContain(never, _calls);
        Assert.Empty(Directory.GetFileSystemEntries(Root));
    }

    [Fact]
    public void New_layout_id_is_expected_after_the_table()
    {
        _catalog.SetReads([[Usb()], [Usb()], [Usb() with { LayoutId = "MBR:ABCDEF01" }]]);
        Assert.Equal(Root, Run());
    }

    [Fact]
    public void Waits_a_limited_time_for_the_disk_to_come_back_after_the_table()
    {
        _catalog.SetReads([[Usb()], [Usb()], [], [], [Usb()]]);
        Assert.Equal(Root, Run());
        Assert.Equal(2, _calls.Count(c => c == "espera"));

        _calls.Clear();
        _catalog.SetReads([[Usb()], [Usb()], []]);
        Assert.Contains(Gone, Assert.Throws<DiskFormatException>(() => Run()).Failure.Safe);
        Assert.DoesNotContain("formata", _calls);
        Assert.InRange(_calls.Count(c => c == "espera"), 1, 60);
    }

    public static TheoryData<string, string> Fields => new()
    {
        { "mbr", "tabela de partições" },
        { "count", "quantidade de partições" },
        { "type", "tipo da partição" },
        { "active", "partição ativa" },
        { "offset", "início da partição" },
        { "fs", "sistema de arquivos" },
        { "cluster", "tamanho do cluster" },
        { "label", "nome do disco" },
        { "root", "letra da unidade" },
    };

    [Theory, MemberData(nameof(Fields))]
    public void Verification_failure_is_not_reported_as_ready(string field, string name)
    {
        _ops.Change = a => field switch
        {
            "mbr" => a with { IsMbr = false },
            "count" => a with { PartitionCount = 2 },
            "type" => a with { MbrType = 0x0B },
            "active" => a with { IsActive = true },
            "offset" => a with { OffsetBytes = 512 },
            "fs" => a with { FileSystem = "NTFS" },
            "cluster" => a with { ClusterBytes = 4096 },
            "label" => a with { Label = "OUTRO" },
            _ => a with { Root = @"Z:\" },
        };
        var f = Fails();
        Assert.Contains(name, f.What);
        Assert.Contains(Gone, f.Safe);
    }

    [Fact]
    public void Test_file_that_cannot_be_written_is_a_failure()
    {
        _ops.Change = a =>
        {
            Directory.Delete(Root, recursive: true);
            return a;
        };
        Assert.Contains(Gone, Fails().Safe);
    }

    [Fact]
    public void Cancel_before_the_table_leaves_the_disk_alone()
    {
        using var cts = new CancellationTokenSource();
        _ops.Before = step => { if (step == "trava") cts.Cancel(); };
        Assert.ThrowsAny<OperationCanceledException>(() => Run(ct: cts.Token));
        Assert.Equal(["lista", "trava", "lista", "destrava"], _calls);
        Assert.Contains("cancelado", LogText);
        Assert.DoesNotContain("vai apagar", LogText);

        _calls.Clear();
        Assert.ThrowsAny<OperationCanceledException>(() => Run(ct: cts.Token));
        Assert.Empty(_calls);
    }

    [Fact]
    public void Cancel_after_partitioning_is_ignored_until_the_end()
    {
        using var cts = new CancellationTokenSource();
        _ops.Before = step => { if (step == "tabela") cts.Cancel(); };
        Assert.Equal(Root, Run(ct: cts.Token));
        Assert.Equal(FullOrder, _calls);
        Assert.False(_ops.FormatToken.CanBeCanceled);
    }

    [Fact]
    public void A_broken_progress_window_does_not_stop_the_formatting() =>
        Assert.Equal(Root, Run(progress: new Broken()));

    [Fact]
    public void Progress_never_goes_back_and_ends_done()
    {
        var seen = new Recorder();
        Run(progress: seen);
        Assert.Equal(FormatStage.Done, seen.Items[^1].Stage);
        Assert.Equal(100, seen.Items[^1].Percent);
        Assert.Equal(seen.Items.Select(i => i.Percent).Order(), seen.Items.Select(i => i.Percent));
        Assert.Equal(Enum.GetValues<FormatStage>(), seen.Items.Select(i => i.Stage).Distinct());
    }

    [Fact]
    public void Every_run_is_logged_with_disk_and_result()
    {
        _ops.Before = step => { if (step == "tabela") Assert.Contains("vai apagar", LogText); };
        Run();
        var lines = File.ReadAllLines(_log.FilePath);
        Assert.All(lines, l =>
        {
            Assert.Contains("Cruzer Blade", l);
            Assert.Contains("8002732032", l);
            Assert.Contains("disco 4", l);
            Assert.Contains("Ps2ExFat", l);
            Assert.Contains("350F", l);
            Assert.DoesNotContain(Serial, l);
        });
        Assert.Contains("pronto", lines[^1]);

        _ops.FailAt = ("formata", new IOException($"english {Serial}\r\nsecond line"));
        Assert.Throws<DiskFormatException>(() => Run());
        var after = File.ReadAllLines(_log.FilePath);
        Assert.Equal(lines, after[..lines.Length]); // appended, never rewritten
        Assert.Contains("falhou", after[^1]);
        Assert.Contains("second line", after[^1]);
        Assert.DoesNotContain(Serial, LogText);
    }

    [Fact]
    public void The_log_has_a_fixed_portuguese_line_for_each_stage_whatever_the_screen_shows()
    {
        var shown = new List<FormatProgress>();
        Formatter().Run(Usb().Identity, ProfileId.Ps2ExFat, new SyncProgress<FormatProgress>(shown.Add), default);
        var lines = File.ReadAllLines(_log.FilePath);

        foreach (var stage in new[]
                 {
                     "| Checking | Conferindo o pendrive", "| Locking | Reservando o pendrive", "| Partitioning | Gravando a nova tabela de partições",
                     "| Partitioning | vai apagar", "| Formatting | Formatando", "| Folders | Criando as pastas", "| Verifying | Conferindo o resultado",
                     "| Done | Pronto",
                 })
            Assert.Contains(lines, l => l.EndsWith(stage, StringComparison.Ordinal));
        Assert.Equal(Texts.DiskFormatter_Done, shown[^1].Text);
    }

    [Fact]
    public void A_failure_is_logged_with_its_kind_stage_and_details_before_the_text_shown()
    {
        _ops.FailAt = ("formata", new IOException("disk gone"));
        var failure = Assert.Throws<DiskFormatException>(() => Run()).Failure;

        var last = File.ReadAllLines(_log.FilePath)[^1];
        Assert.EndsWith($"| Formatting | falhou [Other, Formatting, {failure.Details}]: {failure.What} {failure.Safe}", last, StringComparison.Ordinal);
        Assert.Contains("IOException", failure.Details);
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    [Fact]
    public void Short_serial_is_fully_masked()
    {
        _log.Write(Usb() with { Serial = "AB12" }, Usb().Identity, ProfileId.Ps2ExFat, FormatStage.Checking, "x");
        Assert.DoesNotContain("AB12", LogText);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("1", "AA")]
    [InlineData("AB125", "80070")] // 5 characters: still short
    public void Short_serial_or_id_does_not_eat_the_text_of_the_result(string serial, string id)
    {
        const string result = "IOException 0x80070005: Acesso negado ao disco 1, AA de 10 bytes";
        var disk = Usb() with { Serial = serial, UniqueId = id };
        _log.Write(disk, disk.Identity, ProfileId.Ps2ExFat, FormatStage.Formatting, result);
        var line = Assert.Single(File.ReadAllLines(_log.FilePath));
        Assert.EndsWith("| Formatting | " + result, line, StringComparison.Ordinal);
        Assert.DoesNotContain($"| série {serial} |", line); // the column is still hidden
    }

    [Fact]
    public void Serial_or_id_of_six_characters_or_more_is_hidden_in_the_text()
    {
        var disk = Usb() with { Serial = "AB1234", UniqueId = "USBSTOR-9F" };
        _log.Write(null, disk.Identity, ProfileId.Ps2ExFat, FormatStage.Formatting, "falhou em ab1234 (USBSTOR-9F)");
        Assert.DoesNotContain("ab1234", LogText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("USBSTOR-9F", LogText);
        Assert.EndsWith("falhou em ****1234 (****R-9F)", LogText.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void Log_failure_hides_neither_success_nor_error()
    {
        var broken = new DiskLog(_dir); // a folder: it can never be opened as a file
        Assert.Equal(Root, Formatter(log: broken).Run(Usb().Identity, ProfileId.Ps2ExFat, null, default).Layout.Root);
        _ops.FailAt = ("trava", new VolumeInUseException("english"));
        var e = Assert.Throws<DiskFormatException>(() => Formatter(log: broken).Run(Usb().Identity, ProfileId.Ps2ExFat, null, default));
        Assert.Contains("em uso", e.Failure.What);
    }

    private sealed class FakeCatalog(List<string> calls, DiskInfo disk) : IDiskCatalog
    {
        private int _next;
        private DiskInfo[][] _reads = [[disk]];

        public Exception? Failure { get; set; }

        /// <summary>One entry per reading; the last one repeats.</summary>
        public void SetReads(DiskInfo[][] reads) => (_reads, _next) = (reads, 0);

        public IReadOnlyList<DiskInfo> List()
        {
            calls.Add("lista");
            if (Failure is not null) throw Failure;
            return _reads[Math.Min(_next++, _reads.Length - 1)];
        }
    }

    private sealed class FakeOps(List<string> calls, string root) : IDiskOps
    {
        private FormatPlan? _plan;

        public (string Step, Exception Error)? FailAt { get; set; }
        public Action<string>? Before { get; set; }
        public Func<ActualLayout, ActualLayout> Change { get; set; } = a => a;
        public string? NewLayoutId { get; set; } = "MBR:AAAABBBB";
        /// <summary>Block 0 of the disk. Empty by default.</summary>
        public byte[] Start { get; set; } = new byte[512];

        /// <summary>A block 0 with the mark of the classic PS2 format.</summary>
        public bool Apa { set => Start = value ? ApaSector(1) : new byte[512]; }
        public CancellationToken FormatToken { get; private set; }
        public bool? FormatForced { get; set; }

        private void Step(string name)
        {
            calls.Add(name);
            Before?.Invoke(name);
            if (FailAt is { } f && f.Step == name) throw f.Error;
        }

        public IDisposable LockVolumes(DiskInfo d)
        {
            Step("trava");
            return new Release(calls);
        }

        public byte[] ReadFirstSector(DiskInfo d)
        {
            Step("lê início");
            return Start;
        }

        public void WriteSinglePartition(DiskInfo d, FormatPlan p, IProgress<double>? progress)
        {
            _plan = p;
            Step("tabela");
            progress?.Report(0.5);
        }

        public string FormatVolume(DiskInfo d, FormatPlan p, IProgress<double>? progress, CancellationToken ct)
        {
            FormatToken = ct;
            Step("formata");
            progress?.Report(0.5);
            return root;
        }

        public DiskReadBack ReadBack(int diskNumber)
        {
            Step("confere");
            var p = _plan!;
            // As Windows reads a GPT back: no MBR type, never active, the partition type instead.
            return new(Change(p.UseGpt
                ? new(false, 1, 0, false, p.OffsetBytes, p.Profile.FileSystem, p.ClusterBytes, p.Profile.Label, root, DiskNative.BasicData)
                : new(true, 1, p.Profile.MbrType, false, p.OffsetBytes, p.Profile.FileSystem, p.ClusterBytes, p.Profile.Label, root)), NewLayoutId);
        }

        public FormatPlan? Plan => _plan;

        private sealed class Release(List<string> calls) : IDisposable
        {
            public void Dispose() => calls.Add("destrava");
        }
    }

    private sealed class Recorder : IProgress<FormatProgress>
    {
        public List<FormatProgress> Items { get; } = [];
        public void Report(FormatProgress value) => Items.Add(value);
    }

    private sealed class Broken : IProgress<FormatProgress>
    {
        public void Report(FormatProgress value) => throw new InvalidOperationException("window closed");
    }

    // ---- Goal "HD interno do PS2" (stage 11)

    private const long TiB = 1_099_511_627_776;

    private DiskInfo Big() => Usb() with { SizeBytes = 3 * TiB };

    [Fact]
    public void Verify_accepts_gpt_with_basic_data_when_the_plan_is_gpt()
    {
        _catalog.SetReads([[Big()]]);
        var read = Formatter().Run(Big().Identity, ProfileId.Ps2HddExFat, null, default);
        Assert.Equal(HddOrder, _calls);
        Assert.True(_ops.Plan!.UseGpt);
        Assert.False(read.Layout.IsMbr);
        Assert.Equal(DiskNative.BasicData, read.Layout.PartitionType);
        Assert.Equal(131072, read.Layout.ClusterBytes);
    }

    [Fact]
    public void Verify_refuses_mbr_when_the_plan_is_gpt_and_the_reverse()
    {
        _catalog.SetReads([[Big()]]);
        _ops.Change = a => a with { IsMbr = true, MbrType = 0x07, PartitionType = null };
        var e = Assert.Throws<DiskFormatException>(() => Formatter().Run(Big().Identity, ProfileId.Ps2HddExFat, null, default)).Failure;
        Assert.Contains("tabela de partições", e.What);
        Assert.Contains(Gone, e.Safe);

        _calls.Clear();
        _catalog.SetReads([[Usb()]]);
        _ops.Change = a => a with { IsMbr = false, PartitionType = DiskNative.BasicData };
        e = Fails(ProfileId.Ps2HddExFat);
        Assert.Contains("tabela de partições", e.What);
        e = Fails(ProfileId.Ps2ExFat);
        Assert.Contains("tabela de partições", e.What);
    }

    [Fact]
    public void Verify_refuses_a_gpt_partition_of_another_type()
    {
        foreach (Guid? type in (Guid?[])[new Guid("E3C9E316-0B5C-4DB8-817D-F92DF00215AE"), Guid.Empty, null])
        {
            _calls.Clear();
            _catalog.SetReads([[Big()]]);
            _ops.Change = a => a with { PartitionType = type };
            var e = Assert.Throws<DiskFormatException>(() => Formatter().Run(Big().Identity, ProfileId.Ps2HddExFat, null, default)).Failure;
            Assert.Contains("tipo da partição", e.What);
        }
    }

    [Fact]
    public void Mbr_plan_never_accepts_a_partition_type()
    {
        _ops.Change = a => a with { PartitionType = DiskNative.BasicData };
        Assert.Contains("tipo da partição", Fails().What);
    }

    [Fact]
    public void Hdd_goal_uses_its_own_size_limit_in_the_worker()
    {
        _catalog.SetReads([[Big()]]);
        Formatter().Run(Big().Identity, ProfileId.Ps2HddExFat, null, default);
        Assert.Contains("tabela", _calls);

        foreach (var other in (ProfileId[])[ProfileId.Ps2ExFat, ProfileId.Ps2Fat32, ProfileId.Ps3Fat32])
        {
            _calls.Clear();
            _catalog.SetReads([[Big()]]);
            var e = Assert.Throws<DiskFormatException>(() => Formatter().Run(Big().Identity, other, null, default)).Failure;
            Assert.Equal(DiskPolicy.Over2Tb, e.What);
            Assert.True(e.Untouched);
            Assert.Equal(["lista"], _calls);
        }

        _calls.Clear();
        var huge = Usb() with { SizeBytes = 16 * TiB + 1 };
        _catalog.SetReads([[huge]]);
        var f = Assert.Throws<DiskFormatException>(() => Formatter().Run(huge.Identity, ProfileId.Ps2HddExFat, null, default)).Failure;
        Assert.Equal(DiskPolicy.Over16Tb, f.What);
        Assert.Equal(["lista"], _calls);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(17)]
    [InlineData(null)]
    public void Hdd_goal_refuses_a_disk_that_is_not_usb_before_any_lock(int? bus)
    {
        var sata = Big() with { BusType = bus };
        _catalog.SetReads([[sata]]);
        var e = Assert.Throws<DiskFormatException>(() => Formatter().Run(sata.Identity, ProfileId.Ps2HddExFat, null, default)).Failure;
        Assert.Contains("não está ligado por USB", e.What);
        Assert.Equal(["lista"], _calls);
    }

    [Fact]
    public void Hdd_goal_with_4096_byte_sectors_is_refused_before_any_lock()
    {
        var d = Big() with { LogicalSectorSize = 4096 };
        _catalog.SetReads([[d]]);
        var e = Assert.Throws<DiskFormatException>(() => Formatter().Run(d.Identity, ProfileId.Ps2HddExFat, null, default)).Failure;
        Assert.Contains("blocos de 4 KB", e.What);
        Assert.True(e.Untouched);
        Assert.Equal(["lista"], _calls);
    }

    // ---- The classic PS2 format (APA): every goal stops before erasing it

    /// <summary>Block 0 of an APA disk; <paramref name="n"/> changes the bytes after the mark, as two different disks.</summary>
    private static byte[] ApaSector(byte n, int size = 512)
    {
        var b = new byte[size];
        "APA\0"u8.CopyTo(b.AsSpan(4));
        b[0] = n;
        b[100] = n;
        return b;
    }

    private static string MarkOf(byte[] start) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(start.AsSpan(0, 512)));

    private DiskReadBack RunGoal(ProfileId goal, string? eraseApaMark = null) =>
        Formatter().Run(Usb().Identity, goal, null, default, eraseApaMark);

    private static readonly string[] HddOrder = FullOrder;

    public static TheoryData<ProfileId> AllGoals => new(Enum.GetValues<ProfileId>());

    [Theory, MemberData(nameof(AllGoals))]
    public void Every_goal_reads_the_first_sector_with_the_volumes_locked_and_before_any_write(ProfileId goal)
    {
        RunGoal(goal);
        Assert.Equal(FullOrder, _calls);
    }

    [Fact]
    public void Hdd_goal_stops_on_apa_before_any_write()
    {
        _ops.Apa = true;
        var e = Assert.Throws<DiskFormatException>(() => RunGoal(ProfileId.Ps2HddExFat)).Failure;
        Assert.Equal(["lista", "trava", "lista", "lê início", "destrava"], _calls);
        Assert.Equal(FailureKind.ApaFound, e.Kind);
        Assert.Equal(MarkOf(_ops.Start), e.ApaMark);
        Assert.True(e.Untouched);
        Assert.Equal("Este HD está no formato clássico do PS2 e pode ter jogos e saves. O PS2 Kit parou sem apagar nada.", e.What);
        Assert.Contains(Intact, e.Safe);
        Assert.Contains(PcSafe, e.Safe);
        Assert.Equal("Se quer mesmo começar do zero, marque a caixa Apagar também o formato clássico do PS2 e tente de novo.", e.Do);
        Assert.DoesNotContain("vai apagar", LogText);
        Assert.Contains("formato clássico", LogText);
    }

    [Theory]
    [InlineData(ProfileId.Ps2ExFat)]
    [InlineData(ProfileId.Ps2Fat32)]
    [InlineData(ProfileId.Ps3Fat32)]
    public void Stick_and_external_disk_goals_stop_on_apa_and_speak_of_a_disk(ProfileId goal)
    {
        _ops.Apa = true;
        var e = Assert.Throws<DiskFormatException>(() => RunGoal(goal)).Failure;
        Assert.Equal(["lista", "trava", "lista", "lê início", "destrava"], _calls);
        Assert.Equal(FailureKind.ApaFound, e.Kind);
        Assert.Equal(MarkOf(_ops.Start), e.ApaMark);
        Assert.True(e.Untouched);
        Assert.Equal("Este disco está no formato clássico do PS2 e pode ter jogos e saves. O PS2 Kit parou sem apagar nada.", e.What);
        Assert.Equal("Nada foi apagado: o disco continua como estava. O seu PC não foi afetado.", e.Safe);
        Assert.Equal("Se quer mesmo começar do zero, marque a caixa Apagar também o formato clássico do PS2 e tente de novo.", e.Do);
        Assert.DoesNotContain("HD interno", e.What + e.Safe + e.Do);
        Assert.DoesNotContain("exFAT", e.What + e.Safe + e.Do);
        Assert.DoesNotContain("vai apagar", LogText);
    }

    [Theory, MemberData(nameof(AllGoals))]
    public void Every_goal_goes_on_with_the_mark_of_this_very_block(ProfileId goal)
    {
        _ops.Apa = true;
        RunGoal(goal, MarkOf(_ops.Start));
        Assert.Equal(FullOrder, _calls);
        Assert.Contains("formato clássico do PS2 encontrado; a pessoa marcou para apagar", LogText);
    }

    [Fact]
    public void Two_disks_with_the_same_identity_and_another_block_0_stop_again_with_the_new_mark()
    {
        var first = ApaSector(1);
        var second = ApaSector(2);
        _ops.Start = first;
        var refused = Assert.Throws<DiskFormatException>(() => RunGoal(ProfileId.Ps2ExFat)).Failure;
        Assert.Equal(MarkOf(first), refused.ApaMark);

        // The other disk, with the same identity, in its place: the yes given for the first one does not count for it.
        _calls.Clear();
        _ops.Start = second;
        var again = Assert.Throws<DiskFormatException>(() => RunGoal(ProfileId.Ps2ExFat, refused.ApaMark)).Failure;
        Assert.Equal(FailureKind.ApaFound, again.Kind);
        Assert.Equal(MarkOf(second), again.ApaMark);
        Assert.NotEqual(refused.ApaMark, again.ApaMark);
        Assert.True(again.Untouched);
        Assert.DoesNotContain("tabela", _calls);
        Assert.Contains("A marca do bloco 0 não é a autorizada", again.Details);

        _calls.Clear();
        RunGoal(ProfileId.Ps2ExFat, again.ApaMark);
        Assert.Equal(FullOrder, _calls);
    }

    [Fact]
    public void Mark_of_a_disk_without_apa_does_not_get_in_the_way()
    {
        RunGoal(ProfileId.Ps2ExFat, MarkOf(ApaSector(1)));
        Assert.Equal(FullOrder, _calls);
    }

    [Fact]
    public void Mark_takes_only_the_first_512_bytes_of_a_bigger_block()
    {
        var big = ApaSector(3, 4096);
        big[3000] = 0x55;
        _ops.Start = big;
        var e = Assert.Throws<DiskFormatException>(() => RunGoal(ProfileId.Ps2ExFat)).Failure;
        Assert.Equal(MarkOf(big), e.ApaMark);
        Assert.Equal(ApaHeader.Mark(big), e.ApaMark);
    }

    [Theory]
    [InlineData(typeof(IOException), ProfileId.Ps2HddExFat)]
    [InlineData(typeof(UnauthorizedAccessException), ProfileId.Ps2ExFat)]
    [InlineData(typeof(System.ComponentModel.Win32Exception), ProfileId.Ps2Fat32)]
    [InlineData(typeof(InvalidOperationException), ProfileId.Ps3Fat32)]
    public void Unreadable_first_sector_stops_before_any_write(Type error, ProfileId goal)
    {
        _ops.FailAt = ("lê início", (Exception)Activator.CreateInstance(error, "english")!);
        var e = Assert.Throws<DiskFormatException>(() => RunGoal(goal, MarkOf(ApaSector(1)))).Failure;
        Assert.Equal(["lista", "trava", "lista", "lê início", "destrava"], _calls);
        var what = goal == ProfileId.Ps2HddExFat ? "HD" : "disco";
        Assert.Equal($"Não consegui ler o começo deste {what} para saber se ele já tem jogos do PS2.", e.What);
        Assert.Contains(Intact, e.Safe);
        Assert.Equal($"Desconecte, conecte de novo e tente outra vez. Se repetir, o {what} ou o adaptador pode estar com defeito.", e.Do);
        Assert.True(e.Untouched);
        Assert.Equal(FailureKind.Other, e.Kind);
        Assert.Null(e.ApaMark);
        Assert.Contains("english", e.Details);
    }

    [Fact]
    public void Short_first_sector_stops_before_any_write()
    {
        _ops.Start = new byte[100];
        var e = Assert.Throws<DiskFormatException>(() => RunGoal(ProfileId.Ps2ExFat)).Failure;
        Assert.StartsWith("Não consegui ler o começo deste disco", e.What);
        Assert.DoesNotContain("tabela", _calls);
    }

    [Fact]
    public void Cancelled_while_reading_the_first_sector_erases_nothing()
    {
        using var cts = new CancellationTokenSource();
        _ops.Before = step => { if (step == "lê início") cts.Cancel(); };
        Assert.Throws<OperationCanceledException>(() => Formatter().Run(Usb().Identity, ProfileId.Ps2ExFat, null, cts.Token));
        Assert.DoesNotContain("tabela", _calls);
    }

    [Fact]
    public void Failure_kind_is_other_everywhere_else()
    {
        _catalog.SetReads([[Usb() with { Serial = "OUTRO" }]]);
        var swapped = Fails();
        Assert.Equal(FailureKind.Other, swapped.Kind);
        Assert.Null(swapped.ApaMark);
        _calls.Clear();
        _catalog.SetReads([[Usb()]]);
        _ops.FailAt = ("tabela", new IOException("english"));
        Assert.Equal(FailureKind.Other, Fails().Kind);
    }

    // ---- After the first write the disk may be a stick, a card or a hard disk: the texts say "disco"

    [Theory]
    [InlineData("tabela", "io")]
    [InlineData("tabela", "changed")]
    [InlineData("formata", "io")]
    [InlineData("formata", "inuse")]
    [InlineData("confere", "io")]
    [InlineData("confere", "verify")]
    public void Texts_after_the_first_write_say_disk_not_pendrive(string step, string error)
    {
        if (error == "verify") _ops.Change = a => a with { ClusterBytes = 4096 };
        else _ops.FailAt = (step, error switch
        {
            "changed" => new DiskChangedException("english"),
            "inuse" => new VolumeInUseException("english"),
            _ => (Exception)new IOException("english"),
        });
        var f = Fails();
        Assert.Contains(Gone, f.Safe);
        Assert.False(f.Untouched);
        var said = f.What + " " + f.Safe + " " + f.Do;
        // "outro pendrive, cartão ou HD" names the kinds of disk; "o pendrive" would call this one a stick.
        Assert.DoesNotMatch(@"(?i)\b(o|no|este|do|ele) pendrive\b", said);
        Assert.Contains("disco", said);
    }
}
