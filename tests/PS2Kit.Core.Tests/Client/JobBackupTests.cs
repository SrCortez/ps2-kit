using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Client;

public sealed class JobBackupTests : IDisposable
{
    private const uint SerialBefore = 0x1111_1111;
    private const string IsoRel = @"DVD\SLUS_203.12.Final Fantasy X.iso";
    private static readonly UlEntry UlGame = new("Gran Turismo 4", new GameCode("SCUS_973.28"), 2, DiscMedia.DVD);

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-job-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_tmp, "pendrive");
    private string Drive => Path.Combine(_tmp, "unidade");
    private string Data => Path.Combine(_tmp, "dados");
    private string JobFile => Path.Combine(Data, "trabalho-pendrive.json");
    private string RegistryFile => Path.Combine(Data, "backups.json");

    private readonly FakeVolumeReader _volumes = new() { Label = "PS2", Serial = SerialBefore };
    private FakeDiskOfPath _disks;
    private readonly List<JobState> _saved = [];
    private readonly List<Exception> _hidden = [];
    private readonly FakeFormatStep _format;

    public JobBackupTests()
    {
        Directory.CreateDirectory(Stick);
        Directory.CreateDirectory(Drive);
        Directory.CreateDirectory(Data);
        _disks = new FakeDiskOfPath().Map(Stick, 1).Map(Drive, 2);
        _format = new FakeFormatStep(_volumes, Stick);
        MakeStick();
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    // ---- helpers ----

    private static byte[] Bytes(int n, int seed)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        return b;
    }

    private void Put(string relative, byte[] data)
    {
        var path = Path.Combine(Stick, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
    }

    private void MakeStick()
    {
        Put(IsoRel, Bytes(300_000, 1));
        Put(UlGame.PartFileName(0), Bytes(200_000, 2));
        Put(UlGame.PartFileName(1), Bytes(1_234, 3));
        UlCfgFile.Add(Stick, UlGame);
        Put(@"ART\SLUS_203.12_COV.png", Bytes(5_000, 4));
        Put(@"CFG\SLUS_203.12.cfg", Bytes(100, 5));
        Put("leiame.txt", Bytes(50, 6));
    }

    private Dictionary<string, byte[]> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);

    private static void AssertSame(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual)
    {
        Assert.Equal(expected.Keys.OrderBy(k => k), actual.Keys.OrderBy(k => k));
        foreach (var (k, v) in expected) Assert.Equal(v, actual[k]);
    }

    private ClientPlan Plan()
    {
        var reading = StickReader.Read(Stick, _volumes,
            new FakeTitles(("SLUS_203.12", "Final Fantasy X"), ("SCUS_973.28", "Gran Turismo 4")), _ => 1, default);
        var choices = new ClientChoices(ClientMode.KeepSome, reading)
        {
            Kept = reading.Games.Select(StickExam.KeyOf).ToHashSet(),
            KeptStrays = reading.Exam.Strays.Select(s => s.RelativePath).ToHashSet(),
        };
        var plan = ClientPlanner.Build(choices);
        Assert.Empty(plan.Problems);
        Assert.Equal(2, plan.Staying.Count);
        return plan;
    }

    private string IsoKey => Path.Combine(Stick, IsoRel);

    private ClientPorts Ports => new(_volumes, _disks, _ => 1, new FakeGameAdder(), new FakeArtFiller(),
        () => new DateTime(2026, 12, 3, 17, 0, 0, DateTimeKind.Utc)) { OnHiddenError = _hidden.Add };

    private ClientJobRunner Runner(Action<JobState>? after = null) =>
        new(new JobStore(JobFile), new BackupRegistry(RegistryFile), Ports)
        {
            AfterSave = s => { _saved.Add(s); after?.Invoke(s); },
        };

    private string Folder => _saved.Last(s => s.BackupFolder is not null).BackupFolder!;

    private void FlipByte(string path)
    {
        var b = File.ReadAllBytes(path);
        b[b.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, b);
    }

    // ---- tests ----

    [Fact]
    public async Task Keep_some_backs_up_verifies_and_writes_manifest_before_formatting()
    {
        var plan = Plan();
        var original = Snapshot(Stick);
        bool checkedAtCall = false;
        _format.OnCall = () =>
        {
            Assert.Equal(JobStage.Formatting, _saved[^1].Stage);
            Assert.Contains(_saved, s => s.Stage == JobStage.BackupVerified);
            var m = BackupWriter.ReadManifest(Folder);
            Assert.NotNull(m);
            Assert.Equal(_saved[^1].Id, m.JobId);
            Assert.Equal(_saved[^1].BackupId, m.Id);
            var entry = Assert.Single(new BackupRegistry(RegistryFile).Entries());
            Assert.Equal(m.Id, entry.Id);
            Assert.Equal(Folder, entry.Folder);
            Assert.Equal(_saved[^1].Id, entry.JobId);
            Assert.Equal(2, entry.Games);
            Assert.Equal(plan.BackupBytes, entry.SizeBytes);
            var files = m.Items.SelectMany(i => i.Files).ToList();
            Assert.Equal(original.Count - 1, files.Count);   // every file but ul.cfg (the backup writes its own)
            foreach (var f in files) Assert.Equal(original[f.RelativePath], File.ReadAllBytes(Path.Combine(Folder, f.RelativePath)));
            Assert.Single(UlCfgFile.Read(Folder));
            checkedAtCall = true;
        };

        var outcome = await Runner().StartAsync(plan, Drive, _format, null, default);

        Assert.IsType<JobOutcome.Finished>(outcome);
        Assert.True(checkedAtCall);
        Assert.Equal(1, _format.Calls);
        var keys = BackupWriter.ReadManifest(Folder)!.Items.Select(i => i.Key).ToList();
        Assert.Contains(IsoKey, keys);
        Assert.Contains("ul:SCUS_973.28", keys);
        Assert.Contains("art:SLUS_203.12", keys);
        Assert.Contains("opl:CFG", keys);
        Assert.Contains("stray:leiame.txt", keys);
        Assert.Contains(_saved, s => s.Stage == JobStage.Formatted);
    }

    [Fact]
    public async Task Backup_that_does_not_match_never_formats()
    {
        var plan = Plan();
        var original = Snapshot(Stick);
        bool flipped = false;
        var runner = Runner(s =>
        {
            if (flipped || !s.BackedUp.Any(i => i.Key == IsoKey)) return;
            FlipByte(Path.Combine(s.BackupFolder!, IsoRel));
            flipped = true;
        });

        var outcome = await runner.StartAsync(plan, Drive, _format, null, default);

        var stopped = Assert.IsType<JobOutcome.Stopped>(outcome);
        Assert.Contains("Final Fantasy X", stopped.Message);
        Assert.Contains("não confere", stopped.Message);
        Assert.Contains("Nada foi formatado", stopped.Message);
        Assert.Equal(0, _format.Calls);
        AssertSame(original, Snapshot(Stick));
        var last = _saved[^1];
        Assert.Equal(JobStage.BackingUp, last.Stage);
        Assert.DoesNotContain(last.BackedUp, i => i.Key == IsoKey);
        Assert.Null(BackupWriter.ReadManifest(Folder));
    }

    [Fact]
    public async Task Backup_drive_failing_midway_stops_before_formatting()
    {
        var plan = Plan();
        var original = Snapshot(Stick);
        bool broken = false;
        var runner = Runner(s =>
        {
            if (broken || s.BackedUp.Count != 1) return;
            Directory.Delete(s.BackupFolder!, true);
            File.WriteAllText(s.BackupFolder!, "não é pasta");
            broken = true;
        });

        var outcome = await runner.StartAsync(plan, Drive, _format, null, default);

        var stopped = Assert.IsType<JobOutcome.Stopped>(outcome);
        // B-03: Windows' own text ("Cannot create a file when that file already exists…") stays in the record.
        Assert.Equal($"Não consegui gravar o backup em {Folder}: {IoReason.Unknown}. O pendrive não foi alterado. Confira a unidade de backup e clique em Continuar.", stopped.Message);
        Assert.IsAssignableFrom<IOException>(Assert.Single(_hidden));
        Assert.Equal(0, _format.Calls);
        AssertSame(original, Snapshot(Stick));
        Assert.Equal(JobStage.BackingUp, _saved[^1].Stage);
    }

    [Fact]
    public async Task Backup_item_outside_the_stick_stops_with_what_to_do()
    {
        var plan = Plan();
        var outside = Path.Combine(_tmp, "fora.txt");
        File.WriteAllBytes(outside, Bytes(10, 40));
        plan = plan with { KeptStrays = [new StrayEntry(@"..\fora.txt", 10, false, "x")] };
        var original = Snapshot(Stick);

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().StartAsync(plan, Drive, _format, null, default));

        Assert.Equal(@"..\fora.txt não fica dentro do pendrive e não pode ir para o backup. O pendrive não foi alterado. Clique em Descartar e leia o pendrive de novo.", stopped.Message);
        Assert.Equal(0, _format.Calls);
        AssertSame(original, Snapshot(Stick));
        Assert.Equal(JobStage.BackingUp, _saved[^1].Stage);
        Assert.True(File.Exists(outside));
        Assert.False(File.Exists(Path.Combine(Folder, "fora.txt")));
    }

    [Fact]
    public async Task Missing_part_on_the_stick_is_a_reading_problem_and_says_how_to_get_out()
    {
        // B-07: the stick was changed by hand after the reading. It is not the backup drive's fault and "Continuar" alone never fixes it.
        var plan = Plan();
        File.Delete(Path.Combine(Stick, UlGame.PartFileName(1)));
        var original = Snapshot(Stick);

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().StartAsync(plan, Drive, _format, null, default));

        Assert.Equal($"Não consegui ler Gran Turismo 4 do pendrive: falta o arquivo \"{UlGame.PartFileName(1)}\". O pendrive não foi alterado. "
            + "Confira se ele está bem conectado e clique em Continuar. Se o erro se repetir, clique em Descartar, leia o pendrive de novo e desmarque Gran Turismo 4.", stopped.Message);
        Assert.DoesNotContain("unidade de backup", stopped.Message);
        Assert.DoesNotContain("Atualizar", stopped.Message);
        Assert.Equal(0, _format.Calls);
        AssertSame(original, Snapshot(Stick));
        Assert.Equal(JobStage.BackingUp, _saved[^1].Stage);
        Assert.Empty(_hidden);   // the reason is ours: nothing was kept off the screen
    }

    [Fact]
    public async Task Stick_file_that_cannot_be_read_is_told_apart_from_the_backup_drive()
    {
        // B-07 and B-03: another program holds the game on the stick. The reason is fixed pt-BR; Windows' text goes to the record.
        var plan = Plan();
        JobOutcome outcome;
        using (new FileStream(IsoKey, FileMode.Open, FileAccess.Read, FileShare.None))
            outcome = await Runner().StartAsync(plan, Drive, _format, null, default);

        var stopped = Assert.IsType<JobOutcome.Stopped>(outcome);
        Assert.Equal(string.Format(ClientJobRunner.BackupReadFailedText, "Final Fantasy X", "o arquivo está em uso por outro programa"), stopped.Message);
        Assert.DoesNotContain(Stick, stopped.Message);
        Assert.Equal(0, _format.Calls);
        Assert.IsAssignableFrom<IOException>(Assert.Single(_hidden));

        // Readable again: "Continuar" goes on.
        Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, _format, null, default));
    }

    [Fact]
    public async Task Game_that_cannot_go_to_the_backup_says_to_discard_and_unmark_it()
    {
        // B-07: the ul game lost its record after the reading: "Continuar" would only repeat the refusal.
        var plan = Plan();
        UlCfgFile.Remove(Stick, UlGame.Code);

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().StartAsync(plan, Drive, _format, null, default));

        Assert.Equal("Não consegui guardar Gran Turismo 4 no backup. Este jogo não está no ul.cfg do pendrive. O pendrive não foi alterado. "
            + "Clique em Descartar, leia o pendrive de novo e desmarque Gran Turismo 4.", stopped.Message);
        Assert.Equal(0, _format.Calls);
    }

    [Fact]
    public async Task Backup_on_the_stick_disk_is_refused_at_start()
    {
        var plan = Plan();
        _disks = new FakeDiskOfPath().Map(Stick, 1).Map(Drive, 1);

        var outcome = await Runner().StartAsync(plan, Drive, _format, null, default);

        var stopped = Assert.IsType<JobOutcome.Stopped>(outcome);
        Assert.Equal(BackupDrivePolicy.SameStickText, stopped.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Drive));
        Assert.Empty(_saved);
        Assert.False(File.Exists(JobFile));
        Assert.False(File.Exists(RegistryFile));
        Assert.Equal(0, _format.Calls);
    }

    [Theory]
    [InlineData(TargetFileSystem.Fat32, "Esta unidade é FAT32 e não guarda arquivos maiores que 4 GB. Escolha outra unidade.")]
    [InlineData(TargetFileSystem.Other, "Não consegui confirmar que esta unidade guarda arquivos maiores que 4 GB. Escolha outra unidade (NTFS ou exFAT).")]
    public async Task Backup_drive_that_cannot_hold_a_big_file_is_refused_before_writing(TargetFileSystem fs, string expected)
    {
        var plan = Plan();
        plan = plan with
        {
            Staying = plan.Staying.Select(g => g.Key == IsoKey ? g with { Game = g.Game with { SizeBytes = 5_000_000_000 } } : g).ToList(),
        };
        Assert.Equal(5_000_000_000, plan.LargestBackupFileBytes);
        _volumes.FileSystem = fs;
        _volumes.FreeBytes = 100_000_000_000;

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().StartAsync(plan, Drive, _format, null, default));

        Assert.Equal(expected, stopped.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Drive));
        Assert.Empty(_saved);
        Assert.False(File.Exists(JobFile));
        Assert.False(File.Exists(RegistryFile));
        Assert.Equal(0, _format.Calls);
    }

    [Fact]
    public async Task Stick_changed_since_reading_is_refused()
    {
        var plan = Plan();
        _volumes.Serial = 0x5555_5555;

        var outcome = await Runner().StartAsync(plan, Drive, _format, null, default);

        var stopped = Assert.IsType<JobOutcome.Stopped>(outcome);
        Assert.Equal("O pendrive mudou desde a leitura. Volte ao passo 1.", stopped.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Drive));
        Assert.Empty(_saved);
        Assert.False(File.Exists(JobFile));
        Assert.Equal(0, _format.Calls);
    }

    [Theory]
    [InlineData("recusou")]
    [InlineData("falhou sem tocar")]
    [InlineData("formato clássico")]
    [InlineData("cancelou")]
    public async Task Declined_format_waits_with_backup_kept(string how)
    {
        var plan = Plan();
        var original = Snapshot(Stick);
        switch (how)
        {
            case "recusou": _format.Outcome = new FormatStepOutcome.Declined(); break;
            case "falhou sem tocar":
                _format.Outcome = new FormatStepOutcome.Failed(new DiskFailure("O Windows não deixou formatar.", "Nada foi apagado.", "Tente de novo.", "") { Untouched = true });
                break;
            // The disk has the classic PS2 format: the formatting stopped before writing, as any refusal that touched nothing.
            case "formato clássico":
                _format.Outcome = new FormatStepOutcome.Failed(new DiskFailure("O Windows não deixou formatar.", "Nada foi apagado.", "Tente de novo.", "")
                    { Untouched = true, Kind = FailureKind.ApaFound, ApaMark = new string('A', 64) });
                break;
            default: _format.Cancel = true; break;
        }
        var runner = Runner();

        if (how == "cancelou")
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.StartAsync(plan, Drive, _format, null, default));
        }
        else
        {
            var waiting = Assert.IsType<JobOutcome.WaitingForFormat>(await runner.StartAsync(plan, Drive, _format, null, default));
            Assert.Equal("A formatação não aconteceu e o pendrive não foi alterado. O backup está guardado. Clique em Formatar quando quiser.", waiting.Message);
            // A failure that touched nothing keeps its four parts for the screen; declining has none.
            if (how is "falhou sem tocar" or "formato clássico")
            {
                Assert.Equal("O Windows não deixou formatar.", waiting.Failure!.What);
                Assert.Equal("Nada foi apagado.", waiting.Failure.Safe);
                Assert.Equal("Tente de novo.", waiting.Failure.Do);
            }
            else Assert.Null(waiting.Failure);
        }

        Assert.Equal(1, _format.Calls);
        Assert.Equal(JobStage.BackupVerified, _saved[^1].Stage);
        Assert.Equal(JobStage.BackupVerified, new JobStore(JobFile).Load()!.Stage);
        AssertSame(original, Snapshot(Stick));
        Assert.NotNull(BackupWriter.ReadManifest(Folder));
        // The saved job can be taken up again (Formatar) or discarded.
        Assert.NotNull(runner.Pending);
    }

    [Fact]
    public async Task Interrupted_during_format_never_formats_by_itself()
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == JobStage.Formatting) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        Assert.Equal(0, _format.Calls);

        var waiting = Assert.IsType<JobOutcome.WaitingForFormat>(await Runner().ResumeAsync(Stick, null, null, default));
        Assert.Contains("Formatar de novo", waiting.Message);
        Assert.Contains(Folder, waiting.Message);
        Assert.Equal(0, _format.Calls);
        Assert.Equal(JobStage.Formatting, new JobStore(JobFile).Load()!.Stage);

        var outcome = await Runner().ResumeAsync(Stick, _format, null, default);
        Assert.IsType<JobOutcome.Finished>(outcome);
        Assert.Equal(1, _format.Calls);
        Assert.Contains(_saved, s => s.Stage == JobStage.Formatted);
    }

    [Fact]
    public async Task Format_failure_after_touching_waits_for_format_again()
    {
        var plan = Plan();
        _format.Outcome = new FormatStepOutcome.Failed(
            new DiskFailure("A formatação parou no meio.", "Os arquivos do pendrive podem ter sido apagados.", "Formate de novo.", "Win32 0x1") { Untouched = false });

        var waiting = Assert.IsType<JobOutcome.WaitingForFormat>(await Runner().StartAsync(plan, Drive, _format, null, default));

        // The four parts travel with the outcome: the screen shows the first and opens the rest with "Ver detalhes".
        Assert.Equal("Os arquivos do pendrive podem ter sido apagados.", waiting.Failure!.Safe);
        Assert.Equal("Formate de novo.", waiting.Failure.Do);
        Assert.Equal("Win32 0x1", waiting.Failure.Details);
        Assert.StartsWith("A formatação parou no meio.", waiting.Message);
        Assert.Contains($"O backup está guardado e conferido em {Folder}. Escolha o pendrive no topo e clique em Formatar de novo.", waiting.Message);
        Assert.Equal(JobStage.Formatting, new JobStore(JobFile).Load()!.Stage);
        Assert.Equal(1, _format.Calls);

        Assert.IsType<JobOutcome.WaitingForFormat>(await Runner().ResumeAsync(Stick, null, null, default));
        Assert.Equal(1, _format.Calls);
    }

    [Fact]
    public async Task Crash_during_backup_resumes_without_copying_twice()
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == JobStage.BackingUp && s.BackedUp.Count == 1) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));

        var done = new JobStore(JobFile).Load()!;
        var item = Assert.Single(done.BackedUp);
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var f in item.Files) File.SetLastWriteTimeUtc(Path.Combine(Folder, f.RelativePath), old);
        var leftover = Path.Combine(Folder, "DVD", "meio.iso.ps2kit.part");
        Directory.CreateDirectory(Path.GetDirectoryName(leftover)!);
        File.WriteAllText(leftover, "sobra");

        var outcome = await Runner().ResumeAsync(Stick, _format, null, default);

        Assert.IsType<JobOutcome.Finished>(outcome);
        Assert.Equal(1, _format.Calls);
        foreach (var f in item.Files) Assert.Equal(old, File.GetLastWriteTimeUtc(Path.Combine(Folder, f.RelativePath)));
        Assert.False(File.Exists(leftover));
        var m = BackupWriter.ReadManifest(Folder)!;
        // 2 games, the art of each code (the ul game has none: an empty item), CFG and leiame.txt; none twice
        Assert.Equal(6, m.Items.Count);
        Assert.Equal(6, m.Items.Select(i => i.Key).Distinct().Count());
        Assert.Single(m.Items, i => i.Key == item.Key);
    }

    [Fact]
    public async Task Crash_after_verification_checks_again_before_formatting()
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == JobStage.BackupVerified) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        FlipByte(Path.Combine(Folder, IsoRel));
        // the stick-side check would pass again; only rereading the backup's checksum finds it
        var original = Snapshot(Stick);

        var outcome = await Runner().ResumeAsync(Stick, _format, null, default);

        var stopped = Assert.IsType<JobOutcome.Stopped>(outcome);
        Assert.Contains("Final Fantasy X", stopped.Message);
        Assert.Contains("não confere", stopped.Message);
        Assert.Equal(0, _format.Calls);
        AssertSame(original, Snapshot(Stick));
        var state = new JobStore(JobFile).Load()!;
        Assert.Equal(JobStage.BackingUp, state.Stage);
        Assert.DoesNotContain(state.BackedUp, i => i.Key == IsoKey);
    }

    [Fact]
    public async Task Resume_with_other_stick_is_refused()
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == JobStage.BackingUp && s.BackedUp.Count == 1) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        var before = File.ReadAllText(JobFile);
        var folder = Folder;
        var backupBefore = Snapshot(folder);
        _volumes.Serial = 0x9999_9999;
        _saved.Clear();

        var outcome = await Runner().ResumeAsync(Stick, _format, null, default);

        var stopped = Assert.IsType<JobOutcome.Stopped>(outcome);
        Assert.Equal("Este não é o pendrive do trabalho. Coloque o pendrive PS2 e escolha-o no topo.", stopped.Message);
        Assert.Empty(_saved);
        Assert.Equal(before, File.ReadAllText(JobFile));
        AssertSame(backupBefore, Snapshot(folder));
        Assert.Equal(0, _format.Calls);
    }

    [Fact]
    public async Task New_serial_is_saved_in_job_and_manifest()
    {
        var plan = Plan();

        await Runner().StartAsync(plan, Drive, _format, null, default);

        var formatted = _saved.Last(s => s.Stage == JobStage.Formatted);
        Assert.Equal(SerialBefore, formatted.SerialBefore);
        Assert.Equal(_format.NewSerial, formatted.SerialAfter);
        Assert.Equal(Stick, formatted.StickRoot);
        Assert.Equal(_format.NewSerial, BackupWriter.ReadManifest(Folder)!.SerialAfter);
    }

    [Fact]
    public async Task Discard_never_deletes_the_backup()
    {
        var plan = Plan();
        var runner = Runner();
        var waiting = Assert.IsType<JobOutcome.WaitingForFormat>(await runner.StartAsync(plan, Drive, null, null, default));
        Assert.Contains(Folder, waiting.Message);
        var pending = runner.Pending;
        Assert.NotNull(pending);
        Assert.Contains(Folder, ClientJobRunner.DiscardText(pending));
        var backupBefore = Snapshot(Folder);

        runner.Discard();

        Assert.Null(runner.Pending);
        Assert.False(File.Exists(JobFile));
        AssertSame(backupBefore, Snapshot(Folder));
        Assert.NotNull(BackupWriter.ReadManifest(Folder));
        var entry = Assert.Single(new BackupRegistry(RegistryFile).Entries());
        Assert.Null(entry.JobId);
        Assert.Equal(pending.BackupId, entry.Id);
        Assert.Equal(0, _format.Calls);
    }

    [Theory]
    [InlineData(JobStage.Formatting)]
    [InlineData(JobStage.Formatted)]
    [InlineData(JobStage.Restoring)]
    public async Task Discard_from_formatting_on_never_offers_the_backup_for_cleanup(JobStage stage)
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == stage) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        var runner = Runner();
        var text = ClientJobRunner.DiscardText(runner.Pending!);
        Assert.Contains(Folder, text);
        Assert.Contains("nunca vai oferecê-lo", text);
        Assert.Contains("apague essa pasta à mão", text);
        Assert.DoesNotContain("depois de 1 dia", text);

        runner.Discard();

        Assert.Null(runner.Pending);
        var registry = new BackupRegistry(RegistryFile);
        var entry = Assert.Single(registry.Entries());
        Assert.Null(entry.JobId);
        Assert.True(entry.HasUnrestored);
        Assert.Empty(registry.ReadyForCleanup(entry.CreatedUtc.AddDays(2), null));
        Assert.True(Directory.Exists(Folder));
    }

    [Fact]
    public async Task Discard_at_backup_verified_offers_the_backup_after_a_day()
    {
        var plan = Plan();
        var runner = Runner();
        Assert.IsType<JobOutcome.WaitingForFormat>(await runner.StartAsync(plan, Drive, null, null, default));
        Assert.Equal(JobStage.BackupVerified, runner.Pending!.Stage);
        Assert.Contains("depois de 1 dia", ClientJobRunner.DiscardText(runner.Pending!));

        runner.Discard();

        var registry = new BackupRegistry(RegistryFile);
        var entry = Assert.Single(registry.Entries());
        Assert.False(entry.HasUnrestored);
        Assert.Empty(registry.ReadyForCleanup(entry.CreatedUtc.AddHours(1), null));
        Assert.Equal(entry.Id, Assert.Single(registry.ReadyForCleanup(entry.CreatedUtc.AddDays(2), null)).Id);
    }

    [Fact]
    public async Task Discard_before_the_manifest_leaves_the_folder_and_names_it()
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == JobStage.BackingUp && s.BackedUp.Count == 1) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        var runner = Runner();
        var text = ClientJobRunner.DiscardText(runner.Pending!);
        Assert.Contains(Folder, text);
        Assert.Contains("apague", text);

        runner.Discard();

        Assert.True(Directory.Exists(Folder));
        Assert.NotEmpty(Directory.GetFiles(Folder, "*", SearchOption.AllDirectories));
        Assert.Null(runner.Pending);
    }

    [Fact]
    public void Job_state_round_trips_as_json()
    {
        var code = new GameCode("SLUS_203.12");
        var game = new InstalledGame(code, "Final Fantasy X", GameStorage.IsoDvd, @"E:\DVD\SLUS_203.12.Final Fantasy X.iso", 123, ["COV", "ICO"]);
        var stick = new StickFacts(@"E:\", "PS2", TargetFileSystem.Fat32, 32_000_000_000, 1_000_000, SerialBefore);
        var manual = new ManualArt(
            new Dictionary<ArtType, ArtOption> { [ArtType.COV] = new(ArtType.COV, new Uri("https://example.org/a.png"), @"C:\cache\a.png") },
            new Dictionary<ArtType, string> { [ArtType.BG] = @"C:\fotos\bg.jpg" });
        var plan = new ClientPlan(
            ClientMode.KeepSome, stick, ProfileId.Ps2Fat32,
            [new PlannedGame(@"E:\DVD\SLUS_203.12.Final Fantasy X.iso", game, "Final Fantasy X", GameStorage.IsoDvd, "SLUS_203.12.Final Fantasy X.iso", true)],
            [game with { Title = "Outro", Code = null }],
            [new LibraryGame(@"L:\b.iso", "B", 456, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), new GameCode("SLES_500.01"), DiscMedia.CD, null)],
            [new OplFolder("CFG", 100, 1)],
            [new StrayEntry("leiame.txt", 50, false, "Arquivo que o OPL não usa.")],
            [new StrayEntry("lixo", 70, true, "Pasta que o OPL não usa.", 3)],
            ["SLUS_203.12"],
            new Dictionary<string, ManualArt> { [@"E:\DVD\SLUS_203.12.Final Fantasy X.iso"] = manual },
            new SpaceSummary(1000, 200, 300, 400, 100),
            ["um problema"], ["um aviso"]) { StayingArtBytes = 5_000 };
        var item = new BackupItem("ul:SCUS_973.28", BackupItemKind.Game, "Gran Turismo 4", new GameCode("SCUS_973.28"), GameStorage.Ul,
            DiscMedia.DVD, "Gran Turismo 4", [new BackupFile("ul.x.00", 10, "ab")]);
        var state = new JobState("job1", plan, JobStage.Formatted, @"F:\", new DateTime(2026, 12, 3, 17, 0, 0, DateTimeKind.Utc))
        {
            BackupFolder = @"G:\PS2 Kit - backups\x",
            BackupId = "bk1",
            SerialBefore = SerialBefore,
            SerialAfter = 0x2222_2222,
            BackedUp = [item],
            Done = new HashSet<string> { "a", "b" },
        };

        var store = new JobStore(JobFile);
        store.Save(state);
        var back = store.Load();

        Assert.NotNull(back);
        Assert.Equal("job1", back.Id);
        Assert.Equal(JobStage.Formatted, back.Stage);
        Assert.Equal(@"F:\", back.StickRoot);
        Assert.Equal(state.StartedUtc, back.StartedUtc);
        Assert.Equal(DateTimeKind.Utc, back.StartedUtc.Kind);
        Assert.Equal(@"G:\PS2 Kit - backups\x", back.BackupFolder);
        Assert.Equal("bk1", back.BackupId);
        Assert.Equal(SerialBefore, back.SerialBefore);
        Assert.Equal(0x2222_2222u, back.SerialAfter);
        Assert.Equal(["a", "b"], back.Done.OrderBy(x => x));
        Assert.True(back.Done.Contains("a"));
        Assert.Equal("ab", Assert.Single(Assert.Single(back.BackedUp).Files).Sha256);
        Assert.Equal(code, back.Plan.Staying[0].Game.Code);
        Assert.Null(back.Plan.Leaving[0].Code);
        Assert.Equal(new Uri("https://example.org/a.png"), back.Plan.ManualArt.Values.Single().Chosen[ArtType.COV].Source);
        Assert.Equal(@"C:\fotos\bg.jpg", back.Plan.ManualArt.Values.Single().LocalImages[ArtType.BG]);
        Assert.Equal(5_000, back.Plan.StayingArtBytes);
        Assert.Equal(ProfileId.Ps2Fat32, back.Plan.Profile);

        // every field: saving what was loaded gives the same file
        var again = Path.Combine(Data, "de-novo.json");
        new JobStore(again).Save(back);
        Assert.Equal(File.ReadAllText(JobFile), File.ReadAllText(again));
    }

    [Theory]
    [InlineData("recusou")]
    [InlineData("falhou sem tocar")]
    [InlineData("cancelou")]
    public async Task Format_again_that_does_not_happen_stays_formatting(string how)
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == JobStage.Formatting) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        var again = new FakeFormatStep(_volumes, Stick);
        switch (how)
        {
            case "recusou": again.Outcome = new FormatStepOutcome.Declined(); break;
            case "falhou sem tocar":
                again.Outcome = new FormatStepOutcome.Failed(new DiskFailure("O Windows não deixou formatar.", "Nada foi apagado.", "Tente de novo.", "") { Untouched = true });
                break;
            default: again.Cancel = true; break;
        }

        if (how == "cancelou")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner().ResumeAsync(Stick, again, null, default));
        else
        {
            var waiting = Assert.IsType<JobOutcome.WaitingForFormat>(await Runner().ResumeAsync(Stick, again, null, default));
            Assert.Contains("Formatar de novo", waiting.Message);
            Assert.DoesNotContain("não foi alterado", waiting.Message);
        }
        Assert.Equal(1, again.Calls);
        var state = new JobStore(JobFile).Load()!;
        Assert.Equal(JobStage.Formatting, state.Stage);
        Assert.DoesNotContain("fica como está", ClientJobRunner.DiscardText(state));

        // the earlier attempt may have changed the stick: a new serial does not block "Formatar de novo"
        _volumes.Serial = 0x7777_7777;
        Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, _format, null, default));
        Assert.Equal(1, _format.Calls);
        Assert.Contains(_saved, s => s.Stage == JobStage.Formatted && s.SerialAfter == _format.NewSerial);
    }

    [Fact]
    public async Task Resume_at_backup_verified_needs_the_manifest()
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == JobStage.BackupVerified) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        File.Delete(Path.Combine(Folder, BackupManifest.FileName));
        var original = Snapshot(Stick);

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().ResumeAsync(Stick, _format, null, default));

        Assert.Contains(Folder, stopped.Message);
        Assert.Equal(0, _format.Calls);
        AssertSame(original, Snapshot(Stick));
    }

    [Fact]
    public async Task Formatted_without_new_serial_waits_like_an_interrupted_format()
    {
        var plan = Plan();
        _format.OnCall = () => _volumes.NotReady = true;   // the new volume cannot be read after formatting
        Assert.IsType<JobOutcome.Stopped>(await Runner().StartAsync(plan, Drive, _format, null, default));
        _format.OnCall = null;
        _volumes.NotReady = false;
        var saved = new JobStore(JobFile).Load()!;
        Assert.Equal(JobStage.Formatted, saved.Stage);
        Assert.Null(saved.SerialAfter);
        var file = File.ReadAllText(JobFile);
        _saved.Clear();

        var waiting = Assert.IsType<JobOutcome.WaitingForFormat>(await Runner().ResumeAsync(Stick, null, null, default));

        Assert.Contains("Formatar de novo", waiting.Message);
        Assert.Empty(_saved);
        Assert.Equal(file, File.ReadAllText(JobFile));
        Assert.Equal(1, _format.Calls);

        Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, _format, null, default));
        Assert.Equal(2, _format.Calls);
        Assert.Contains(_saved, s => s.Stage == JobStage.Formatted && s.SerialAfter == _format.NewSerial);
    }

    [Fact]
    public async Task Format_again_forgets_what_was_restored_before_it()
    {
        // B-01: the new serial comes back unknown (no exception), one game is restored, the program dies. "Formatar de
        // novo" erases the stick again, so everything has to come back again.
        var plan = Plan();
        var original = Snapshot(Stick);
        _format.SerialUnreadable = true;
        var first = Runner(s => { if (s.Done.Count == 1) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        var saved = new JobStore(JobFile).Load()!;
        Assert.Null(saved.SerialAfter);
        Assert.Single(saved.Done);
        _format.SerialUnreadable = false;
        _saved.Clear();

        var finished = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, _format, null, default));

        Assert.Equal(2, _format.Calls);
        Assert.Empty(finished.Report.Failures);
        Assert.Empty(_saved.First(s => s.Stage == JobStage.Formatting).Done);
        Assert.Equal(2, finished.Report.Games.Count);
        var now = Snapshot(Stick);
        Assert.Equal(original[IsoRel], now[IsoRel]);
        Assert.Equal(original[UlGame.PartFileName(0)], now[UlGame.PartFileName(0)]);
        Assert.Equal(original[@"CFG\SLUS_203.12.cfg"], now[@"CFG\SLUS_203.12.cfg"]);
        Assert.False(Assert.Single(new BackupRegistry(RegistryFile).Entries()).HasUnrestored);
    }

    [Fact]
    public async Task Backup_list_in_use_stops_before_anything_is_copied()
    {
        // B-11: the list of backups cannot be opened: the job does not start and says what to do, in pt-BR.
        var plan = Plan();
        var original = Snapshot(Stick);
        File.WriteAllText(RegistryFile, "[]");
        JobOutcome outcome;
        using (new FileStream(RegistryFile, FileMode.Open, FileAccess.Read, FileShare.None))
            outcome = await Runner().StartAsync(plan, Drive, _format, null, default);

        Assert.Equal(ClientJobRunner.BackupListBusyText, Assert.IsType<JobOutcome.Stopped>(outcome).Message);
        Assert.Null(new JobStore(JobFile).Load());
        Assert.Equal(0, _format.Calls);
        AssertSame(original, Snapshot(Stick));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(Drive, BackupWriter.ParentFolder)));
    }

    [Fact]
    public async Task Backup_list_in_use_at_the_end_still_finishes_and_keeps_the_backup_protected()
    {
        var plan = Plan();
        FileStream? busy = null;
        var runner = Runner(s =>
        {
            if (s.Stage == JobStage.Checking) busy ??= new FileStream(RegistryFile, FileMode.Open, FileAccess.Read, FileShare.None);
        });
        JobOutcome outcome;
        try { outcome = await runner.StartAsync(plan, Drive, _format, null, default); }
        finally { busy?.Dispose(); }

        Assert.IsType<JobOutcome.Finished>(outcome);
        Assert.NotNull(busy);
        Assert.Null(new JobStore(JobFile).Load());
        Assert.NotNull(Assert.Single(new BackupRegistry(RegistryFile).Entries()).JobId);   // never offered by the cleanup
    }

    [Fact]
    public async Task Resume_after_formatted_with_other_stick_is_refused()
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == JobStage.Formatted) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        var file = File.ReadAllText(JobFile);
        _volumes.Serial = 0x9999_9999;
        _saved.Clear();

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().ResumeAsync(Stick, _format, null, default));

        Assert.Equal("Este não é o pendrive do trabalho. Coloque o pendrive PS2 e escolha-o no topo.", stopped.Message);
        Assert.Empty(_saved);
        Assert.Equal(file, File.ReadAllText(JobFile));
        Assert.Equal(1, _format.Calls);

        _volumes.Serial = _format.NewSerial;
        Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default));
        Assert.Equal(1, _format.Calls);
    }

    [Fact]
    public async Task Add_only_resume_needs_the_same_stick()
    {
        var reading = StickReader.Read(Stick, _volumes, new FakeTitles(), _ => 1, default);
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, reading));
        Assert.Empty(plan.Problems);
        var first = Runner(s => { if (s.Stage == JobStage.Start) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, null, null, null, default));
        var file = File.ReadAllText(JobFile);
        _saved.Clear();

        _volumes.Serial = 0x9999_9999;
        var other = Assert.IsType<JobOutcome.Stopped>(await Runner().ResumeAsync(Stick, null, null, default));
        Assert.Equal("Este não é o pendrive do trabalho. Coloque o pendrive PS2 e escolha-o no topo.", other.Message);

        _volumes.Serial = null;
        var unknown = Assert.IsType<JobOutcome.Stopped>(await Runner().ResumeAsync(Stick, null, null, default));
        Assert.Contains("Não consegui confirmar", unknown.Message);
        Assert.Contains("PS2", unknown.Message);

        Assert.Empty(_saved);
        Assert.Equal(file, File.ReadAllText(JobFile));

        _volumes.Serial = SerialBefore;
        Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default));
    }

    [Fact]
    public async Task Keep_some_on_a_stick_without_serial_is_refused()
    {
        _volumes.Serial = null;
        var plan = Plan();

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().StartAsync(plan, Drive, _format, null, default));

        Assert.Contains("Não consegui confirmar", stopped.Message);
        Assert.Contains("PS2", stopped.Message);
        Assert.Equal(0, _format.Calls);
        Assert.Empty(Directory.GetFileSystemEntries(Drive));
        Assert.Empty(_saved);
        Assert.False(File.Exists(JobFile));
        Assert.False(File.Exists(RegistryFile));
    }

    [Theory]
    [InlineData(JobStage.BackupVerified)]
    [InlineData(JobStage.BackingUp)]
    public async Task Resume_before_formatting_with_unknown_serials_is_refused(JobStage stage)
    {
        var plan = Plan();
        var first = Runner(s => { if (s.Stage == stage) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        var store = new JobStore(JobFile);
        store.Save(store.Load()! with { SerialBefore = null });   // a job recorded without a serial
        var file = File.ReadAllText(JobFile);
        var original = Snapshot(Stick);
        _volumes.Serial = null;
        _saved.Clear();

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().ResumeAsync(Stick, _format, null, default));

        Assert.Contains("Não consegui confirmar", stopped.Message);
        Assert.Equal(0, _format.Calls);
        Assert.Empty(_saved);
        Assert.Equal(file, File.ReadAllText(JobFile));
        AssertSame(original, Snapshot(Stick));

        // a known serial against the unknown recorded one is refused as well
        _volumes.Serial = SerialBefore;
        Assert.IsType<JobOutcome.Stopped>(await Runner().ResumeAsync(Stick, _format, null, default));
        Assert.Equal(0, _format.Calls);
    }

    [Fact]
    public void Unreadable_job_file_is_set_aside()
    {
        File.WriteAllText(JobFile, "{ isto não é json");
        var store = new JobStore(JobFile);

        Assert.Null(store.Load());
        Assert.False(File.Exists(JobFile));
        Assert.Equal("{ isto não é json", File.ReadAllText(Path.Combine(Data, "trabalho-pendrive.ilegivel.json")));
    }
}
