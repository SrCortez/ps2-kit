using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Client;

public sealed class JobRestoreTests : IDisposable
{
    private const uint SerialBefore = 0x1111_1111;
    private const string CodeA = "SLUS_203.12";
    private const string CodeC = "SLES_500.03";
    private const string CodeNew = "SLUS_212.34";
    private const string IsoA = @"DVD\SLUS_203.12.FFX.iso";
    private const string IsoAFixed = @"DVD\SLUS_203.12.Final Fantasy X.iso";
    private const string IsoC = @"DVD\SLES_500.03.Jogo C.iso";
    private static readonly UlEntry UlB = new("Gran Turismo 4", new GameCode("SCUS_973.28"), 2, DiscMedia.DVD);

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-restore-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_tmp, "pendrive");
    private string Drive => Path.Combine(_tmp, "unidade");
    private string Library => Path.Combine(_tmp, "acervo");
    private string Data => Path.Combine(_tmp, "dados");
    private string JobFile => Path.Combine(Data, "trabalho-pendrive.json");
    private string RegistryFile => Path.Combine(Data, "backups.json");

    private readonly FakeVolumeReader _volumes = new() { Label = "PS2", Serial = SerialBefore };
    private readonly FakeDiskOfPath _disks;
    private readonly FakeFormatStep _format;
    private readonly FakeGameAdder _adder = new();
    private readonly FakeArtFiller _art = new();
    private readonly List<JobState> _saved = [];
    private readonly List<Exception> _hidden = [];
    private Func<string, int> _extents = _ => 1;

    public JobRestoreTests()
    {
        Directory.CreateDirectory(Stick);
        Directory.CreateDirectory(Drive);
        Directory.CreateDirectory(Library);
        Directory.CreateDirectory(Data);
        _disks = new FakeDiskOfPath().Map(Stick, 1).Map(Drive, 2);
        _format = new FakeFormatStep(_volumes, Stick);
        _adder.Prepare = (paths, _) => paths.Select(Pending).ToList();
        _adder.Add = (g, target) =>
        {
            var dest = target.IsoPath(g.Disc!, g.Title);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(g.IsoPath, dest);
            return new GameAddResult(dest, new ArtResult([], [], []), null);
        };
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

    private byte[] Read(string relative) => File.ReadAllBytes(Path.Combine(Stick, relative));

    /// <summary>A (ISO, bad name), B (ul), C (ISO), VMC, a stray file and art for the three games.</summary>
    private void MakeStick()
    {
        Put(IsoA, Bytes(300_000, 1));
        Put(UlB.PartFileName(0), Bytes(200_000, 2));
        Put(UlB.PartFileName(1), Bytes(1_234, 3));
        UlCfgFile.Add(Stick, UlB);
        Put(IsoC, Bytes(120_000, 4));
        Put(@"VMC\slot0.bin", Bytes(8_000, 5));
        Put("leiame.txt", Bytes(50, 6));
        Put(@"ART\SLUS_203.12_COV.png", Bytes(5_000, 7));
        Put(@"ART\SCUS_973.28_COV.jpg", Bytes(4_000, 8));
        Put(@"ART\SLES_500.03_COV.png", Bytes(3_000, 9));
    }

    private LibraryGame NewGame(string code, string name, int size, int seed)
    {
        var path = Path.Combine(Library, name + ".iso");
        File.WriteAllBytes(path, Bytes(size, seed));
        return new LibraryGame(path, name, size, DateTime.UtcNow, new GameCode(code), DiscMedia.DVD, null);
    }

    private static PendingGame Pending(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var code = name switch { "Jogo Novo" or "God of War II (BR)" => CodeNew, "Outro Novo" => "SLUS_299.99", "GT4 Pirata" => "SCUS_973.28", _ => "SLUS_200.00" };
        var disc = new DiscInfo(new GameCode(code), DiscMedia.DVD, new FileInfo(path).Length, true, path);
        var mode = code == "SCUS_973.28" ? CopyMode.Ul : CopyMode.WholeIso;
        return new PendingGame(path, disc, name, DiscMedia.DVD, mode, null, null);
    }

    private StickReading Reading() =>
        StickReader.Read(Stick, _volumes, new FakeTitles((CodeA, "Final Fantasy X"), ("SCUS_973.28", "Gran Turismo 4")), _ => 1, default);

    private string KeyA => Path.Combine(Stick, IsoA);
    private string KeyC => Path.Combine(Stick, IsoC);
    private const string KeyB = "ul:SCUS_973.28";

    /// <summary>Keep A (fixed name), B and VMC; C and the stray leave; <paramref name="newGames"/> enter.</summary>
    private ClientPlan KeepPlan(params LibraryGame[] newGames)
    {
        var r = Reading();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, r)
        {
            Kept = new HashSet<string> { KeyA, KeyB },
            Titles = new Dictionary<string, string> { [KeyA] = "Final Fantasy X" },
            AcceptedRenames = new HashSet<string> { KeyA },
            NewGames = newGames,
        });
        Assert.Empty(plan.Problems);
        return plan;
    }

    private ClientPorts Ports => new(_volumes, _disks, p => _extents(p), _adder, _art,
        () => new DateTime(2026, 12, 3, 17, 0, 0, DateTimeKind.Utc)) { OnHiddenError = _hidden.Add };

    private ClientJobRunner Runner(Action<JobState>? after = null) =>
        new(new JobStore(JobFile), new BackupRegistry(RegistryFile), Ports)
        {
            AfterSave = s => { _saved.Add(s); after?.Invoke(s); },
        };

    private string Folder => _saved.Last(s => s.BackupFolder is not null).BackupFolder!;

    private static void FlipByte(string path)
    {
        var b = File.ReadAllBytes(path);
        b[b.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, b);
    }

    private IEnumerable<string> PartFiles() =>
        Directory.EnumerateFiles(Stick, "*.part", SearchOption.AllDirectories);

    // ---- "Manter alguns" ----

    [Fact]
    public async Task Keep_some_full_flow_with_folders()
    {
        MakeStick();
        var a = Read(IsoA);
        var b0 = Read(UlB.PartFileName(0));
        var b1 = Read(UlB.PartFileName(1));
        var vmc = Read(@"VMC\slot0.bin");
        var artA = Read(@"ART\SLUS_203.12_COV.png");
        var newGame = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var r = Reading();
        var manual = new ManualArt(new Dictionary<ArtType, ArtOption>(), new Dictionary<ArtType, string> { [ArtType.BG] = @"C:\fundo.png" });
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, r)
        {
            Kept = new HashSet<string> { KeyA, KeyB },
            Titles = new Dictionary<string, string> { [KeyA] = "Final Fantasy X" },
            AcceptedRenames = new HashSet<string> { KeyA },
            NewGames = [newGame],
            FillArt = true,
            ManualArt = new Dictionary<string, ManualArt> { [KeyB] = manual },
        });
        Assert.Empty(plan.Problems);
        Assert.Contains(plan.Staying, g => g.Key == KeyA && g.Renamed);

        var outcome = await Runner().StartAsync(plan, Drive, _format, null, default);

        var report = Assert.IsType<JobOutcome.Finished>(outcome).Report;
        Assert.Empty(report.Failures);
        Assert.Equal(a, Read(IsoAFixed));
        Assert.False(File.Exists(Path.Combine(Stick, IsoA)));
        var ul = Assert.Single(UlCfgFile.Read(Stick));
        Assert.Equal(UlB, ul);
        Assert.Equal(b0, Read(UlB.PartFileName(0)));
        Assert.Equal(b1, Read(UlB.PartFileName(1)));
        Assert.Equal(vmc, Read(@"VMC\slot0.bin"));
        Assert.False(File.Exists(Path.Combine(Stick, IsoC)));
        Assert.False(File.Exists(Path.Combine(Stick, "leiame.txt")));
        Assert.False(File.Exists(Path.Combine(Stick, @"ART\SLES_500.03_COV.png")));
        Assert.True(File.Exists(Path.Combine(Stick, @"DVD\SLUS_212.34.Jogo Novo.iso")));
        Assert.Equal(artA, Read(@"ART\SLUS_203.12_COV.png"));
        Assert.True(File.Exists(Path.Combine(Stick, @"ART\SCUS_973.28_COV.jpg")));
        foreach (var f in OplLayout.Folders) Assert.True(Directory.Exists(Path.Combine(Stick, f)), f);
        Assert.Empty(PartFiles());

        // new games are prepared after the restore, on the stick as it is then
        Assert.Equal([newGame.Path], Assert.Single(_adder.Prepared));
        Assert.Single(_adder.Added);
        // manual art by game key, mapped to the code; automatic art only for the types missing now
        var applied = Assert.Single(_art.Applied);
        Assert.Equal("SCUS_973.28", applied.Code.Value);
        Assert.Same(manual, applied.Art);
        var filledA = Assert.Single(_art.Filled, f => f.Code.Value == CodeA);
        Assert.DoesNotContain(ArtType.COV, filledA.Missing);
        Assert.Contains(ArtType.BG, filledA.Missing);
        Assert.Equal(3, report.Games.Count);
        Assert.Equal(Folder, report.BackupFolder);
        // stages in order, each item saved as it is done
        var stages = _saved.Select(s => s.Stage).Distinct().ToList();
        Assert.Equal([JobStage.BackingUp, JobStage.BackupVerified, JobStage.Formatting, JobStage.Formatted,
            JobStage.Restoring, JobStage.AddingNew, JobStage.Art, JobStage.Checking, JobStage.Done], stages);
        Assert.Contains(_saved, s => s.Stage == JobStage.Restoring && s.Done.Contains(KeyA));
    }

    /// <summary>What a stick with the OPL kit and one PS1 game has besides the PS2 games.</summary>
    private void MakeOplAndPs1Files()
    {
        Put(@"BOOT\BOOT.ELF", Bytes(3_000, 30));
        Put(@"OPL\conf_opl.cfg", Bytes(200, 31));
        Put(@"POPSTARTER\usbd.irx", Bytes(400, 32));
        Put(@"POPS\Crash.VCD", Bytes(9_000, 33));
        Put(@"APPS\Crash\XX.Crash.ELF", Bytes(700, 34));
        Put(@"APPS\Crash\title.cfg", Bytes(60, 35));
        Put("conf_apps.cfg", Bytes(90, 36));
        Put(@"ART\XX.Crash.ELF_COV.png", Bytes(2_000, 37));
        Put(@"ART\XX.Crash.ELF_BG.jpg", Bytes(2_500, 38));
    }

    private static readonly string[] OplAndPs1Files =
    [
        @"BOOT\BOOT.ELF", @"OPL\conf_opl.cfg", @"POPSTARTER\usbd.irx", @"POPS\Crash.VCD", @"APPS\Crash\XX.Crash.ELF",
        @"APPS\Crash\title.cfg", "conf_apps.cfg", @"ART\XX.Crash.ELF_COV.png", @"ART\XX.Crash.ELF_BG.jpg",
    ];

    [Fact]
    public async Task Keep_some_brings_back_boot_opl_popstarter_the_apps_list_and_the_ps1_art()
    {
        // B-02: none of this was listed nor kept before; the formatting erased it without a word.
        MakeStick();
        MakeOplAndPs1Files();
        var before = OplAndPs1Files.ToDictionary(f => f, Read);
        var plan = KeepPlan();   // every OPL folder marked, as the screen starts
        Assert.Equal(["VMC", "POPS", "APPS", "BOOT", "OPL", "POPSTARTER"], plan.KeptFolders.Select(f => f.Name));
        string[]? inBackup = null;
        _format.OnCall = () => inBackup = OplAndPs1Files.Where(f => File.Exists(Path.Combine(Folder, f))).ToArray();

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal(OplAndPs1Files, inBackup);   // all of it was in the backup before the formatting
        foreach (var (file, bytes) in before) Assert.Equal(bytes, Read(file));
        Assert.False(Assert.Single(new BackupRegistry(RegistryFile).Entries()).HasUnrestored);
    }

    [Fact]
    public async Task Ps1_art_and_the_apps_list_only_follow_the_folders_they_belong_to()
    {
        // B-02: without POPS the PS1 games are gone, so their art is not kept; without APPS the list of apps is not kept.
        MakeStick();
        MakeOplAndPs1Files();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, Reading())
        {
            Kept = new HashSet<string> { KeyA, KeyB },
            KeptFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "VMC", "BOOT" },
        });
        Assert.Empty(plan.Problems);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.True(File.Exists(Path.Combine(Stick, @"BOOT\BOOT.ELF")));
        Assert.True(File.Exists(Path.Combine(Stick, @"VMC\slot0.bin")));
        Assert.False(File.Exists(Path.Combine(Stick, "conf_apps.cfg")));
        Assert.False(File.Exists(Path.Combine(Stick, @"ART\XX.Crash.ELF_COV.png")));
        Assert.False(File.Exists(Path.Combine(Folder, "conf_apps.cfg")));
        Assert.False(File.Exists(Path.Combine(Folder, @"ART\XX.Crash.ELF_COV.png")));
        Assert.True(File.Exists(Path.Combine(Stick, @"ART\SLUS_203.12_COV.png")));   // PS2 art as before
    }

    [Fact]
    public async Task Ps1_art_that_does_not_come_back_keeps_the_backup()
    {
        MakeStick();
        MakeOplAndPs1Files();
        var plan = KeepPlan();
        bool broken = false;
        var runner = Runner(s =>
        {
            if (broken || s.Stage != JobStage.Restoring) return;
            FlipByte(Path.Combine(s.BackupFolder!, @"ART\XX.Crash.ELF_COV.png"));
            broken = true;
        });

        var report = Assert.IsType<JobOutcome.Finished>(await runner.StartAsync(plan, Drive, _format, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("artes dos jogos de PS1", failure.Name);
        Assert.Contains(Folder, failure.Message);
        Assert.True(Assert.Single(new BackupRegistry(RegistryFile).Entries()).HasUnrestored);
    }

    [Fact]
    public async Task Iso_planned_as_ul_goes_back_as_ul()
    {
        MakeStick();
        var a = Read(IsoA);
        var plan = KeepPlan();
        var title = "Final Fantasy X";
        var name = GameFileName.ForUl(title, new GameCode(CodeA));
        plan = plan with
        {
            Staying = plan.Staying.Select(g => g.Key == KeyA ? g with { Target = GameStorage.Ul, FinalName = name, Renamed = false } : g).ToList(),
        };

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        var entry = Assert.Single(UlCfgFile.Read(Stick), e => e.Code.Value == CodeA);
        Assert.Equal(name, entry.Name);
        Assert.Equal(1, entry.Parts);
        Assert.Equal(a, Read(entry.PartFileName(0)));
        Assert.False(File.Exists(Path.Combine(Stick, IsoAFixed)));
        Assert.Contains(UlCfgFile.Read(Stick), e => e.Code.Value == UlB.Code.Value);
    }

    [Fact]
    public async Task Crash_in_the_middle_of_restore_resumes_without_copying_twice()
    {
        MakeStick();
        var newGame = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var plan = KeepPlan(newGame);
        bool crashed = false;
        var first = Runner(s =>
        {
            if (crashed || s.Stage != JobStage.Restoring || s.Done.Count != 1) return;
            crashed = true;
            throw new SimulatedCrash();
        });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        Assert.Equal(JobStage.Restoring, new JobStore(JobFile).Load()!.Stage);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal(1, _format.Calls);
        var added = new Dictionary<string, int>();
        IReadOnlySet<string> before = new HashSet<string>();
        foreach (var s in _saved)
        {
            foreach (var k in s.Done.Except(before)) added[k] = added.GetValueOrDefault(k) + 1;
            before = s.Done;
        }
        Assert.NotEmpty(added);
        Assert.All(added, kv => Assert.Equal(1, kv.Value));
        Assert.Contains(KeyA, added.Keys);
        Assert.Contains(KeyB, added.Keys);
        Assert.Single(_adder.Added);
        Assert.True(File.Exists(Path.Combine(Stick, IsoAFixed)));
        Assert.Single(UlCfgFile.Read(Stick));
    }

    [Fact]
    public async Task Corrupted_backup_file_fails_only_that_game()
    {
        MakeStick();
        var b0 = Read(UlB.PartFileName(0));
        var manual = new ManualArt(new Dictionary<ArtType, ArtOption>(), new Dictionary<ArtType, string> { [ArtType.BG] = @"C:\fundo.png" });
        var plan = KeepPlan() with
        {
            ArtToFill = [CodeA, UlB.Code.Value],
            ManualArt = new Dictionary<string, ManualArt> { [KeyA] = manual, [KeyB] = manual },
        };
        bool flipped = false;
        var runner = Runner(s =>
        {
            if (flipped || s.Stage != JobStage.Formatted) return;
            FlipByte(Path.Combine(s.BackupFolder!, IsoA));
            flipped = true;
        });

        var report = Assert.IsType<JobOutcome.Finished>(await runner.StartAsync(plan, Drive, _format, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("Final Fantasy X", failure.Name);
        Assert.Contains("não confere", failure.Message);
        Assert.Contains(Folder, failure.Message);
        Assert.False(File.Exists(Path.Combine(Stick, IsoAFixed)));
        Assert.False(File.Exists(Path.Combine(Stick, IsoA)));
        Assert.Empty(PartFiles());
        Assert.Equal(b0, Read(UlB.PartFileName(0)));
        Assert.True(File.Exists(Path.Combine(Stick, @"VMC\slot0.bin")));
        Assert.True(File.Exists(Path.Combine(Folder, IsoA)));   // the backup stays
        Assert.Contains("tela Jogos", failure.Message);            // an ISO can be added again from the backup
        // the backup holds the only copy of the game: the cleanup must never offer it
        var entry = Assert.Single(new BackupRegistry(RegistryFile).Entries());
        Assert.True(entry.HasUnrestored);
        Assert.Null(entry.JobId);
        // no art for the game that did not come back
        Assert.DoesNotContain(_art.Applied, a => a.Code.Value == CodeA);
        Assert.DoesNotContain(_art.Filled, f => f.Code.Value == CodeA);
        Assert.Contains(_art.Applied, a => a.Code.Value == UlB.Code.Value);
        Assert.Contains(_art.Filled, f => f.Code.Value == UlB.Code.Value);
    }

    [Fact]
    public async Task Corrupted_ul_backup_tells_how_to_bring_it_back()
    {
        MakeStick();
        var plan = KeepPlan();
        bool flipped = false;
        var runner = Runner(s =>
        {
            if (flipped || s.Stage != JobStage.Formatted) return;
            FlipByte(Path.Combine(s.BackupFolder!, UlB.PartFileName(0)));
            flipped = true;
        });

        var report = Assert.IsType<JobOutcome.Finished>(await runner.StartAsync(plan, Drive, _format, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("Gran Turismo 4", failure.Name);
        Assert.Contains("não confere", failure.Message);
        Assert.Contains(Folder, failure.Message);
        Assert.Contains("partes", failure.Message);
        Assert.Contains("SCUS_973.28", failure.Message);
        Assert.Contains("ul.cfg", failure.Message);
        Assert.Contains("Manter alguns", failure.Message);
        Assert.DoesNotContain("tela Jogos", failure.Message);   // the Jogos screen only adds ISOs
        Assert.Empty(UlCfgFile.Read(Stick));
        Assert.Empty(PartFiles());
        Assert.True(File.Exists(Path.Combine(Stick, IsoAFixed)));
        Assert.True(Assert.Single(new BackupRegistry(RegistryFile).Entries()).HasUnrestored);
    }

    private sealed class Spy(Action<JobProgress> on) : IProgress<JobProgress>
    {
        public void Report(JobProgress value) => on(value);
    }

    [Fact]
    public async Task Iso_split_to_ul_is_checked_after_writing()
    {
        MakeStick();
        var plan = KeepPlan();
        var name = GameFileName.ForUl("Final Fantasy X", new GameCode(CodeA));
        plan = plan with
        {
            Staying = plan.Staying.Select(g => g.Key == KeyA ? g with { Target = GameStorage.Ul, FinalName = name, Renamed = false } : g).ToList(),
        };
        // The backup ISO changes after its check and before the split reads it: only the check of the parts can see it.
        bool flipped = false;
        var spy = new Spy(v =>
        {
            if (flipped || !v.Text.StartsWith("Conferindo a cópia de Final Fantasy X", StringComparison.Ordinal) || v.Percent < 100) return;
            try
            {
                FlipByte(Path.Combine(Folder, IsoA));
                flipped = true;
            }
            catch (IOException) { /* still open by the check: the next report comes after it closes */ }
        });

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, spy, default)).Report;

        Assert.True(flipped);
        var failure = Assert.Single(report.Failures);
        Assert.Equal("Final Fantasy X", failure.Name);
        Assert.Contains("não confere", failure.Message);
        Assert.DoesNotContain(UlCfgFile.Read(Stick), e => e.Code.Value == CodeA);
        Assert.Empty(Directory.EnumerateFiles(Stick, "*" + CodeA + "*"));
        Assert.Empty(PartFiles());
        Assert.Contains(UlCfgFile.Read(Stick), e => e.Code.Value == UlB.Code.Value);
        Assert.True(Assert.Single(new BackupRegistry(RegistryFile).Entries()).HasUnrestored);
    }

    [Fact]
    public async Task Broken_backup_record_is_not_called_a_mismatch()
    {
        MakeStick();
        var plan = KeepPlan();
        var first = Runner(s => { if (s.Stage == JobStage.Formatted) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        var store = new JobStore(JobFile);
        var saved = store.Load()!;
        store.Save(saved with { BackedUp = saved.BackedUp.Select(i => i.Key == KeyA ? i with { Files = [] } : i).ToList() });

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("Final Fantasy X", failure.Name);
        Assert.Contains("registro do backup", failure.Message);
        Assert.DoesNotContain("não confere", failure.Message);
        Assert.Contains(Folder, failure.Message);
        Assert.Single(UlCfgFile.Read(Stick));
    }

    [Fact]
    public async Task Art_that_could_not_be_written_is_reported_by_game_and_type()
    {
        MakeStick();
        var manual = new ManualArt(new Dictionary<ArtType, ArtOption>(), new Dictionary<ArtType, string> { [ArtType.BG] = @"C:\fundo.png" });
        var plan = KeepPlan() with
        {
            ArtToFill = [CodeA],
            ManualArt = new Dictionary<string, ManualArt> { [KeyB] = manual },
        };
        _art.Apply = (_, _) => [ArtType.BG];
        _art.Fill = (_, missing) => new ArtResult([], [ArtType.COV2], [ArtType.SCR2, ArtType.SCR]);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Equal(2, report.Failures.Count);
        var gt = Assert.Single(report.Failures, f => f.Name == "Gran Turismo 4");
        Assert.Equal("Não consegui gravar estas artes de Gran Turismo 4: fundo. Dê dois cliques no jogo na tela Jogos para tentar de novo.", gt.Message);
        var ff = Assert.Single(report.Failures, f => f.Name == "Final Fantasy X");
        Assert.Equal("Não consegui gravar estas artes de Final Fantasy X: tela 1, tela 2. Dê dois cliques no jogo na tela Jogos para tentar de novo.", ff.Message);
        Assert.DoesNotContain("verso", ff.Message);   // not found at the source is no failure
        // art is no item from the stick: the backup is still freed
        Assert.False(Assert.Single(new BackupRegistry(RegistryFile).Entries()).HasUnrestored);
    }

    [Fact]
    public async Task Art_found_and_written_adds_no_failure()
    {
        MakeStick();
        var manual = new ManualArt(new Dictionary<ArtType, ArtOption>(), new Dictionary<ArtType, string> { [ArtType.BG] = @"C:\fundo.png" });
        var plan = KeepPlan() with { ArtToFill = [CodeA], ManualArt = new Dictionary<string, ManualArt> { [KeyB] = manual } };

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Single(_art.Applied);
        Assert.Single(_art.Filled);
    }

    [Fact]
    public async Task Art_borrowed_from_another_code_says_where_it_came_from()
    {
        MakeStick();
        var plan = KeepPlan() with { ArtToFill = [CodeA] };
        _art.Fill = (_, missing) => new ArtResult(missing.ToList(), [], []) { BorrowedFrom = "capas de Final Fantasy X (SLPS_250.88)" };

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal("Final Fantasy X", Assert.Single(_art.Titles));   // the name the job knows goes along, to find the other code
        Assert.Equal([("Final Fantasy X", "capas de Final Fantasy X (SLPS_250.88)")], report.ArtBorrowed);
    }

    [Fact]
    public async Task Art_made_for_the_mod_says_where_it_came_from()
    {
        MakeStick();
        var plan = KeepPlan() with { ArtToFill = [CodeA] };
        _art.Fill = (_, missing) => new ArtResult(missing.ToList(), [], []) { MadeFor = "capas feitas para Final Fantasy X, por Fulano" };

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.ArtBorrowed);
        Assert.Equal([("Final Fantasy X", "capas feitas para Final Fantasy X, por Fulano")], report.ArtMadeFor);
    }

    [Fact]
    public async Task Backup_art_that_does_not_come_back_keeps_the_backup()
    {
        MakeStick();
        var plan = KeepPlan();
        FileStream? locked = null;
        var runner = Runner(s =>
        {
            if (locked is not null || s.Stage != JobStage.Restoring || !s.Done.Contains("opl:VMC")) return;
            // a file of the backup's ART folder that cannot be read while the art is brought back
            locked = new FileStream(Path.Combine(s.BackupFolder!, "ART", "SLUS_203.12_COV.png"), FileMode.Open, FileAccess.Read, FileShare.None);
        });

        JobOutcome outcome;
        try { outcome = await runner.StartAsync(plan, Drive, _format, null, default); }
        finally { locked?.Dispose(); }

        Assert.NotNull(locked);
        var report = Assert.IsType<JobOutcome.Finished>(outcome).Report;
        var failure = Assert.Single(report.Failures);
        Assert.Equal("artes", failure.Name);
        Assert.Contains("pasta ART dentro do backup", failure.Message);
        Assert.Contains(Folder, failure.Message);
        Assert.Contains("não apague essa pasta", failure.Message);
        Assert.DoesNotContain("tela Jogos", failure.Message);
        var entry = Assert.Single(new BackupRegistry(RegistryFile).Entries());
        Assert.True(entry.HasUnrestored);
        Assert.Empty(new BackupRegistry(RegistryFile).ReadyForCleanup(entry.CreatedUtc.AddDays(2), null));
    }

    [Fact]
    public async Task Stick_gone_at_the_final_check_still_finishes_with_a_note()
    {
        MakeStick();
        var plan = KeepPlan();
        var runner = Runner(s => { if (s.Stage == JobStage.Checking && Directory.Exists(Stick)) Directory.Delete(Stick, true); });

        var report = Assert.IsType<JobOutcome.Finished>(await runner.StartAsync(plan, Drive, _format, null, default)).Report;

        var note = Assert.Single(report.Failures);
        Assert.Equal("pendrive", note.Name);
        Assert.StartsWith("Não consegui ler o pendrive no fim para conferir o resultado", note.Message);
        Assert.Contains("tela Jogos", note.Message);
        Assert.Empty(report.Games);
        Assert.Null(new JobStore(JobFile).Load());
        Assert.False(Assert.Single(new BackupRegistry(RegistryFile).Entries()).HasUnrestored);
    }

    [Fact]
    public async Task Missing_library_file_fails_only_that_new_game()
    {
        MakeStick();
        var gone = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var kept = NewGame("SLUS_299.99", "Outro Novo", 40_000, 11);
        var plan = KeepPlan(gone, kept);
        File.Delete(gone.Path);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("Jogo Novo", failure.Name);
        Assert.Equal("Não achei Jogo Novo no acervo. Conecte a unidade do acervo e adicione o jogo pela tela Jogos.", failure.Message);
        Assert.Equal([kept.Path], Assert.Single(_adder.Prepared));
        Assert.True(File.Exists(Path.Combine(Stick, @"DVD\SLUS_299.99.Outro Novo.iso")));
        Assert.True(File.Exists(Path.Combine(Stick, IsoAFixed)));
    }

    [Fact]
    public async Task Prepare_problem_fails_only_that_new_game()
    {
        MakeStick();
        var bad = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var plan = KeepPlan(bad);
        _adder.Prepare = (paths, _) => paths.Select(p => Pending(p) with { Problem = "Esta ISO não é de PS2. Confira o arquivo." }).ToList();

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("Jogo Novo", failure.Name);
        Assert.Contains("não é de PS2", failure.Message);
        Assert.Empty(_adder.Added);
    }

    [Fact]
    public async Task Entering_game_with_the_code_of_a_staying_ul_game_fails_only_that_game()
    {
        MakeStick();
        var clash = NewGame("SCUS_973.28", "GT4 Pirata", 50_000, 12);
        var other = NewGame("SLUS_299.99", "Outro Novo", 40_000, 11);
        var plan = KeepPlan(clash, other);
        Assert.Contains(plan.Warnings, w => w.Contains("GT4 Pirata"));

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("GT4 Pirata", failure.Name);
        Assert.Contains("mesmo código", failure.Message);
        Assert.Equal(UlB, Assert.Single(UlCfgFile.Read(Stick)));
        Assert.True(File.Exists(Path.Combine(Stick, @"DVD\SLUS_299.99.Outro Novo.iso")));
    }

    [Fact]
    public async Task Stick_pulled_during_restore_stops_and_keeps_backup()
    {
        MakeStick();
        var a = Read(IsoA);
        var plan = KeepPlan();
        bool pulled = false;
        var runner = Runner(s =>
        {
            if (pulled || s.Stage != JobStage.Restoring) return;
            Directory.Delete(Stick, true);
            pulled = true;
        });

        var stopped = Assert.IsType<JobOutcome.Stopped>(await runner.StartAsync(plan, Drive, _format, null, default));

        Assert.Equal($"O pendrive foi desconectado. Os jogos estão no backup em {Folder}. Conecte o pendrive e clique em Continuar.", stopped.Message);
        Assert.False(Directory.Exists(Stick));
        Assert.NotNull(BackupWriter.ReadManifest(Folder));
        Assert.Equal(JobStage.Restoring, new JobStore(JobFile).Load()!.Stage);

        Directory.CreateDirectory(Stick);
        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal(a, Read(IsoAFixed));
        Assert.Single(UlCfgFile.Read(Stick));
        Assert.True(File.Exists(Path.Combine(Stick, @"VMC\slot0.bin")));
        Assert.Equal(1, _format.Calls);
    }

    [Fact]
    public async Task Stick_whose_serial_cannot_be_read_during_restore_stops_before_writing()
    {
        // B-09: the new serial is known; a stick that answers without one is never taken for the same stick.
        MakeStick();
        var plan = KeepPlan();
        bool lost = false;
        var runner = Runner(s =>
        {
            if (lost || s.Stage != JobStage.Restoring) return;
            _volumes.Serial = null;
            lost = true;
        });

        var stopped = Assert.IsType<JobOutcome.Stopped>(await runner.StartAsync(plan, Drive, _format, null, default));

        Assert.Equal(string.Format(ClientJobRunner.UnprovenStickText, "PS2"), stopped.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Stick));
        Assert.Equal(JobStage.Restoring, new JobStore(JobFile).Load()!.Stage);

        _volumes.Serial = _format.NewSerial;
        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;
        Assert.Empty(report.Failures);
        Assert.True(File.Exists(Path.Combine(Stick, IsoAFixed)));
    }

    [Fact]
    public async Task Add_only_never_deletes_on_a_stick_whose_serial_cannot_be_read()
    {
        MakeAddOnlyStick();
        var before = Snapshot();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, Reading())
        {
            DeletedStrays = new HashSet<string> { "leiame.txt", "fotos.txt" },
        });
        bool lost = false;
        var runner = Runner(s =>
        {
            if (lost || s.Stage != JobStage.Deleting) return;
            _volumes.Serial = null;
            lost = true;
        });

        var stopped = Assert.IsType<JobOutcome.Stopped>(await runner.StartAsync(plan, null, null, null, default));

        Assert.Equal(string.Format(ClientJobRunner.UnprovenStickText, "PS2"), stopped.Message);
        Assert.Equal(before.Keys.Order(), Snapshot().Keys.Order());
    }

    [Fact]
    public async Task Windows_error_during_restore_shows_a_fixed_reason_and_keeps_the_technical_text_for_the_record()
    {
        // B-03: another program holds the backed-up ISO. The failure line never carries Windows' sentence nor the full path.
        MakeStick();
        var plan = KeepPlan();
        FileStream? busy = null;
        var runner = Runner(s =>
        {
            if (s.Stage == JobStage.Restoring) busy ??= new FileStream(Path.Combine(s.BackupFolder!, IsoA), FileMode.Open, FileAccess.Read, FileShare.None);
        });
        JobOutcome outcome;
        try { outcome = await runner.StartAsync(plan, Drive, _format, null, default); }
        finally { busy?.Dispose(); }

        var report = Assert.IsType<JobOutcome.Finished>(outcome).Report;
        var failure = Assert.Single(report.Failures);
        Assert.Equal($"Não consegui devolver Final Fantasy X para o pendrive: o arquivo está em uso por outro programa. "
            + string.Format(ClientJobRunner.IsoAdviceText, Folder), failure.Message);
        Assert.DoesNotContain("process", failure.Message);
        var hidden = Assert.IsAssignableFrom<IOException>(Assert.Single(_hidden));
        Assert.Equal(unchecked((int)0x80070020), hidden.HResult);
        Assert.True(Assert.Single(new BackupRegistry(RegistryFile).Entries()).HasUnrestored);
    }

    [Fact]
    public async Task Message_written_by_the_program_still_reaches_the_failure_line()
    {
        // B-03: our own pt-BR messages (here the game adder's) pass as they are.
        MakeStick();
        var game = NewGame(CodeNew, "Jogo Novo", 50_000, 21);
        var plan = KeepPlan(game);
        _adder.Add = (_, _) => throw new IOException("O jogo não coube no pendrive. Libere espaço e tente de novo.");

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("Não consegui gravar Jogo Novo: O jogo não coube no pendrive. Libere espaço e tente de novo. Confira o pendrive e adicione o jogo pela tela Jogos.", failure.Message);
        Assert.Empty(_hidden);
    }

    [Fact]
    public async Task Other_stick_at_the_same_letter_during_restore_stops_before_writing()
    {
        MakeStick();
        var plan = KeepPlan();
        bool swapped = false;
        var runner = Runner(s =>
        {
            if (swapped || s.Stage != JobStage.Restoring) return;
            _volumes.Serial = 0x9999_9999;   // another stick put in at the same letter
            swapped = true;
        });

        var stopped = Assert.IsType<JobOutcome.Stopped>(await runner.StartAsync(plan, Drive, _format, null, default));

        Assert.Equal("Este não é o pendrive do trabalho. Coloque o pendrive PS2 e escolha-o no topo.", stopped.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Stick));
        Assert.Equal(JobStage.Restoring, new JobStore(JobFile).Load()!.Stage);

        _volumes.Serial = _format.NewSerial;
        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;
        Assert.Empty(report.Failures);
        Assert.True(File.Exists(Path.Combine(Stick, IsoAFixed)));
        Assert.Equal(1, _format.Calls);
    }

    [Fact]
    public async Task New_game_copied_before_a_crash_is_not_called_a_collision()
    {
        MakeStick();
        var newGame = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var plan = KeepPlan(newGame);
        var copy = _adder.Add!;
        _adder.Add = (g, target) =>
        {
            copy(g, target);
            throw new SimulatedCrash();   // the game is on the stick, its "done" was never saved
        };
        await Assert.ThrowsAsync<SimulatedCrash>(() => Runner().StartAsync(plan, Drive, _format, null, default));
        Assert.DoesNotContain("novo:" + newGame.Path, new JobStore(JobFile).Load()!.Done);
        _adder.Add = copy;

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Single(_adder.Added);   // not copied twice
        Assert.Equal(File.ReadAllBytes(newGame.Path), Read(@"DVD\SLUS_212.34.Jogo Novo.iso"));
    }

    [Fact]
    public async Task Different_file_with_the_new_game_name_is_still_a_collision()
    {
        MakeStick();
        var newGame = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var plan = KeepPlan(newGame);
        var copy = _adder.Add!;
        _adder.Add = (g, target) =>
        {
            copy(g, target);
            throw new SimulatedCrash();
        };
        await Assert.ThrowsAsync<SimulatedCrash>(() => Runner().StartAsync(plan, Drive, _format, null, default));
        Put(@"DVD\SLUS_212.34.Jogo Novo.iso", Bytes(10_000, 50));   // not the same game any more
        _adder.Add = copy;

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        var failure = Assert.Single(report.Failures);
        Assert.Equal("Jogo Novo", failure.Name);
        Assert.Contains("mesmo código", failure.Message);
        Assert.Equal(10_000, new FileInfo(Path.Combine(Stick, @"DVD\SLUS_212.34.Jogo Novo.iso")).Length);
    }

    [Fact]
    public async Task Resume_deletes_the_leftover_part_of_the_half_done_item()
    {
        MakeStick();
        var vmc = Read(@"VMC\slot0.bin");
        var plan = KeepPlan();
        var first = Runner(s => { if (s.Stage == JobStage.Restoring) throw new SimulatedCrash(); });
        await Assert.ThrowsAsync<SimulatedCrash>(() => first.StartAsync(plan, Drive, _format, null, default));
        // what a power cut leaves behind in the middle of copying a file back
        Put(IsoAFixed + ".part", Bytes(1_000, 20));
        Put(@"VMC\slot0.bin.part", Bytes(1_000, 21));

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Empty(PartFiles());
        Assert.Equal(vmc, Read(@"VMC\slot0.bin"));
        Assert.True(File.Exists(Path.Combine(Stick, IsoAFixed)));
    }

    [Fact]
    public async Task Finished_job_clears_the_job_and_frees_the_backup()
    {
        MakeStick();
        var plan = KeepPlan();

        Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default));

        Assert.Null(new JobStore(JobFile).Load());
        Assert.False(File.Exists(JobFile));
        var entry = Assert.Single(new BackupRegistry(RegistryFile).Entries());
        Assert.Null(entry.JobId);
        Assert.False(entry.HasUnrestored);
        Assert.True(Directory.Exists(Folder));
        Assert.NotNull(BackupWriter.ReadManifest(Folder));
    }

    // ---- "Somente adicionar" ----

    private void MakeAddOnlyStick()
    {
        Put(IsoA, Bytes(300_000, 1));
        Put(@"CD\SLUS_203.12.Final Fantasy X.iso", Bytes(100_000, 30));
        Put(UlB.PartFileName(0), Bytes(200_000, 2));
        Put(UlB.PartFileName(1), Bytes(1_234, 3));
        UlCfgFile.Add(Stick, UlB);
        Put("leiame.txt", Bytes(50, 6));
        Put("fotos.txt", Bytes(60, 31));
        Put(@"VMC\slot0.bin", Bytes(8_000, 5));
    }

    private Dictionary<string, byte[]> Snapshot() =>
        Directory.EnumerateFiles(Stick, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(Stick, f), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public async Task Add_only_deletes_only_what_was_confirmed()
    {
        MakeAddOnlyStick();
        var before = Snapshot();
        var r = Reading();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, r)
        {
            DuplicateKeep = new Dictionary<string, string> { [CodeA] = KeyA },
            DeletedStrays = new HashSet<string> { "leiame.txt" },
        });
        Assert.Empty(plan.Problems);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, null, null, null, default)).Report;

        Assert.Empty(report.Failures);
        var after = Snapshot();
        Assert.False(after.ContainsKey(@"CD\SLUS_203.12.Final Fantasy X.iso"));
        Assert.False(after.ContainsKey("leiame.txt"));
        before.Remove(@"CD\SLUS_203.12.Final Fantasy X.iso");
        before.Remove("leiame.txt");
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (k, v) in before) Assert.Equal(v, after[k]);
        Assert.Contains(_saved, s => s.Stage == JobStage.Deleting);
    }

    [Fact]
    public async Task Add_only_renames_iso_and_ul()
    {
        MakeAddOnlyStick();
        var a = Read(IsoA);
        var b0 = Read(UlB.PartFileName(0));
        var b1 = Read(UlB.PartFileName(1));
        var r = Reading();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, r)
        {
            Titles = new Dictionary<string, string> { [KeyA] = "Final Fantasy X", [KeyB] = "Gran Turismo IV" },
            AcceptedRenames = new HashSet<string> { KeyA, KeyB },
        });
        Assert.Contains(plan.Staying, g => g.Key == KeyA && g.Renamed);
        Assert.Contains(plan.Staying, g => g.Key == KeyB && g.Renamed);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, null, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal(a, Read(IsoAFixed));
        Assert.False(File.Exists(Path.Combine(Stick, IsoA)));
        var ul = Assert.Single(UlCfgFile.Read(Stick));
        Assert.Equal("Gran Turismo IV", ul.Name);
        Assert.Equal(b0, Read(ul.PartFileName(0)));
        Assert.Equal(b1, Read(ul.PartFileName(1)));
        Assert.False(File.Exists(Path.Combine(Stick, UlB.PartFileName(0))));
        Assert.Contains(_saved, s => s.Stage == JobStage.Renaming);
    }

    [Fact]
    public async Task Add_only_never_formats_nor_backs_up()
    {
        MakeAddOnlyStick();
        var newGame = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var r = Reading();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, r) { NewGames = [newGame] });
        Assert.Empty(plan.Problems);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal(0, _format.Calls);
        Assert.False(Directory.Exists(Path.Combine(Drive, BackupWriter.ParentFolder)));
        Assert.Empty(Directory.EnumerateDirectories(_tmp, BackupWriter.ParentFolder, SearchOption.AllDirectories));
        Assert.False(File.Exists(RegistryFile));
        Assert.Null(report.BackupFolder);
        Assert.True(File.Exists(Path.Combine(Stick, @"DVD\SLUS_212.34.Jogo Novo.iso")));
        Assert.DoesNotContain(_saved, s => s.Stage is JobStage.BackingUp or JobStage.Formatting or JobStage.Restoring);
        Assert.Null(new JobStore(JobFile).Load());
    }

    [Fact]
    public async Task Add_only_start_on_another_stick_writes_nothing()
    {
        MakeAddOnlyStick();
        var before = Snapshot();
        var r = Reading();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, r)
        {
            DeletedStrays = new HashSet<string> { "leiame.txt" },
        });
        _volumes.Serial = 0x9999_9999;

        var stopped = Assert.IsType<JobOutcome.Stopped>(await Runner().StartAsync(plan, null, null, null, default));

        Assert.Equal("Este não é o pendrive do trabalho. Coloque o pendrive PS2 e escolha-o no topo.", stopped.Message);
        Assert.Empty(_saved);
        Assert.False(File.Exists(JobFile));
        var after = Snapshot();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
    }

    [Fact]
    public async Task Add_only_never_deletes_on_another_stick_at_the_same_letter()
    {
        MakeAddOnlyStick();
        var before = Snapshot();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, Reading())
        {
            DeletedStrays = new HashSet<string> { "leiame.txt", "fotos.txt" },
        });
        bool swapped = false;
        var runner = Runner(s =>
        {
            if (swapped || s.Stage != JobStage.Deleting) return;
            _volumes.Serial = 0x9999_9999;
            swapped = true;
        });

        var stopped = Assert.IsType<JobOutcome.Stopped>(await runner.StartAsync(plan, null, null, null, default));

        Assert.Equal("Este não é o pendrive do trabalho. Coloque o pendrive PS2 e escolha-o no topo.", stopped.Message);
        var after = Snapshot();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.NotNull(new JobStore(JobFile).Load());

        _volumes.Serial = SerialBefore;
        Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default));
        Assert.False(File.Exists(Path.Combine(Stick, "leiame.txt")));
        Assert.False(File.Exists(Path.Combine(Stick, "fotos.txt")));
    }

    [Fact]
    public async Task Add_only_never_touches_paths_outside_the_stick()
    {
        MakeAddOnlyStick();
        var outsideFile = Path.Combine(_tmp, "fora.txt");
        var outsideIso = Path.Combine(_tmp, "fora.iso");
        File.WriteAllBytes(outsideFile, Bytes(10, 40));
        File.WriteAllBytes(outsideIso, Bytes(10, 41));
        var before = Snapshot();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, Reading()));
        // a job file edited by hand (or broken) with paths that leave the stick
        plan = plan with
        {
            DeletedStrays = [new StrayEntry(@"..\fora.txt", 10, false, "x"), new StrayEntry("", 0, true, "x")],
            Leaving = [new InstalledGame(new GameCode("SLUS_777.77"), "Fora", GameStorage.IsoDvd, outsideIso, 10, [])],
            Staying = plan.Staying.Select(g => g.Key == KeyA ? g with { FinalName = @"..\fora2.iso", Renamed = true } : g).ToList(),
        };

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, null, null, null, default)).Report;

        Assert.Equal(4, report.Failures.Count);
        Assert.All(report.Failures, f => Assert.Contains("não fica dentro do pendrive", f.Message));
        Assert.True(File.Exists(outsideFile));
        Assert.True(File.Exists(outsideIso));
        Assert.False(File.Exists(Path.Combine(_tmp, "fora2.iso")));
        Assert.True(Directory.Exists(Stick));
        var after = Snapshot();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (k, v) in before) Assert.Equal(v, after[k]);
    }

    [Theory]
    [InlineData(TargetFileSystem.Fat32, 2, true)]
    [InlineData(TargetFileSystem.Fat32, 1, false)]
    [InlineData(TargetFileSystem.ExFat, 2, false)]
    [InlineData(TargetFileSystem.ExFat, 65, true)]
    public async Task Report_lists_fragmented_games(TargetFileSystem fs, int pieces, bool fragmented)
    {
        _volumes.FileSystem = fs;
        MakeAddOnlyStick();
        var r = Reading();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, r));
        _extents = p => p.Contains("SLUS_203.12", StringComparison.OrdinalIgnoreCase) && p.Contains("DVD") ? pieces : 1;

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, null, null, null, default)).Report;

        if (fragmented) Assert.Equal(["FFX"], report.Fragmented);
        else Assert.Empty(report.Fragmented);
        Assert.Contains(report.Games, g => g.Title == "Gran Turismo 4");
        Assert.Contains("Gran Turismo 4", report.ArtMissing);
    }

    // ---- names of the plan (CÓDIGO.Nome.iso, also on exFAT) ----

    /// <summary>The adder names a game as the job asked (the title it was given, else the file name).</summary>
    private void PrepareWithGivenTitles() =>
        _adder.Prepare = (paths, _) => paths.Select(p =>
        {
            var pending = Pending(p);
            return _adder.LastTitles is { } t && t.TryGetValue(p, out var title) ? pending with { Title = title } : pending;
        }).ToList();

    [Fact]
    public async Task AddNew_WritesPlannedName_ExFat_WithTheCode()
    {
        _volumes.FileSystem = TargetFileSystem.ExFat;
        MakeStick();
        PrepareWithGivenTitles();
        var game = NewGame(CodeNew, "God of War II (BR)", 50_000, 10);
        var plan = KeepPlan(game);
        Assert.Equal(IsoNaming.Old, plan.Naming);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal("SLUS_212.34.God of War II (BR).iso", plan.EnteringNames[0].FinalName);
        Assert.Equal(File.ReadAllBytes(game.Path), Read(@"DVD\" + plan.EnteringNames[0].FinalName));
        Assert.False(File.Exists(Path.Combine(Stick, @"DVD\God of War II (BR).iso")));
    }

    [Fact]
    public async Task AddNew_EditedTitle_IsWritten()
    {
        _volumes.FileSystem = TargetFileSystem.ExFat;
        MakeStick();
        PrepareWithGivenTitles();
        var game = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var r = Reading();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, r)
        {
            Kept = new HashSet<string> { KeyA, KeyB },
            Titles = new Dictionary<string, string> { [KeyA] = "Final Fantasy X", [game.Path] = "Tekken 5 (EUA)" },
            AcceptedRenames = new HashSet<string> { KeyA },
            NewGames = [game],
        });

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal(File.ReadAllBytes(game.Path), Read(@"DVD\SLUS_212.34.Tekken 5 (EUA).iso"));
    }

    [Fact]
    public async Task Resume_WritesSameNames()
    {
        _volumes.FileSystem = TargetFileSystem.ExFat;
        MakeStick();
        PrepareWithGivenTitles();
        var game = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var r = Reading();
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, r)
        {
            Kept = new HashSet<string> { KeyA, KeyB },
            Titles = new Dictionary<string, string> { [KeyA] = "Final Fantasy X", [game.Path] = "Tekken 5 (EUA)" },
            AcceptedRenames = new HashSet<string> { KeyA },
            NewGames = [game],
        });
        var copy = _adder.Add!;
        _adder.Add = (_, _) => throw new SimulatedCrash();
        await Assert.ThrowsAsync<SimulatedCrash>(() => Runner().StartAsync(plan, Drive, _format, null, default));
        _adder.Add = copy;

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal(File.ReadAllBytes(game.Path), Read(@"DVD\SLUS_212.34.Tekken 5 (EUA).iso"));
    }

    [Fact]
    public async Task Resume_RecognisesGameAlreadyWrittenUnderItsNewName()
    {
        _volumes.FileSystem = TargetFileSystem.ExFat;
        MakeStick();
        PrepareWithGivenTitles();
        var game = NewGame(CodeNew, "God of War II (BR)", 50_000, 10);
        var plan = KeepPlan(game);
        var copy = _adder.Add!;
        _adder.Add = (g, target) =>
        {
            copy(g, target);
            throw new SimulatedCrash();   // written, "done" never saved
        };
        await Assert.ThrowsAsync<SimulatedCrash>(() => Runner().StartAsync(plan, Drive, _format, null, default));
        _adder.Add = copy;

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Single(_adder.Added);   // not copied twice
        Assert.True(File.Exists(Path.Combine(Stick, @"DVD\SLUS_212.34.God of War II (BR).iso")));
    }

    [Fact]
    public async Task OldJobFile_WithoutNewFields_ResumesWithOldNaming()
    {
        _volumes.FileSystem = TargetFileSystem.ExFat;
        MakeStick();
        PrepareWithGivenTitles();
        var game = NewGame(CodeNew, "Jogo Novo", 50_000, 10);
        var plan = KeepPlan(game);
        var copy = _adder.Add!;
        _adder.Add = (_, _) => throw new SimulatedCrash();
        await Assert.ThrowsAsync<SimulatedCrash>(() => Runner().StartAsync(plan, Drive, _format, null, default));
        _adder.Add = copy;

        // A job file saved by the previous version: no Naming and no EnteringTitles in the plan.
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(JobFile))!;
        var jsonPlan = json["Plan"]!.AsObject();
        Assert.True(jsonPlan.Remove("Naming"));
        Assert.True(jsonPlan.Remove("EnteringTitles"));
        File.WriteAllText(JobFile, json.ToJsonString());

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.True(File.Exists(Path.Combine(Stick, @"DVD\SLUS_212.34.Jogo Novo.iso")));
    }

    [Theory]
    [InlineData(true, @"DVD\SLUS_209.99.Tekken 5.iso")]
    [InlineData(false, @"DVD\SLUS_209.99.iso")]
    public async Task Restore_UsesPlannedFinalName(bool accepted, string expected)
    {
        // FAT32 stick, a game whose file name has the code only: the database proposes "Tekken 5".
        var path = @"DVD\SLUS_209.99.iso";
        Put(path, Bytes(100_000, 21));
        var bytes = Read(path);
        var key = Path.Combine(Stick, path);
        var r = StickReader.Read(Stick, _volumes, new FakeTitles(("SLUS_209.99", "Tekken 5")), _ => 1, default);
        Assert.Contains(r.Exam.Names, f => f.Key == key);
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, r)
        {
            Kept = new HashSet<string> { key },
            Profile = PS2Kit.Core.Formatting.ProfileId.Ps2ExFat,
            AcceptedRenames = accepted ? new HashSet<string> { key } : new HashSet<string>(),
        });
        Assert.Empty(plan.Problems);
        _volumes.FileSystem = TargetFileSystem.ExFat;   // what the stick is after formatting

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, Drive, _format, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal(bytes, Read(expected));
    }
}
