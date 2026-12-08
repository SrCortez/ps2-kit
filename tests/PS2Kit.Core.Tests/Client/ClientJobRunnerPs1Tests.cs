using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Client;

public sealed class ClientJobRunnerPs1Tests : IDisposable
{
    private const string AssetText = "Não consegui baixar POPSTARTER.ELF. Confira a internet deste computador.";
    private const string Ps2Written = " Os jogos de PS2 já foram gravados.";
    private const string Retry = " Depois, faça de novo com \"Somente adicionar\".";

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-jobps1-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_tmp, "pendrive");
    private string Library => Path.Combine(_tmp, "acervo");
    private string Data => Path.Combine(_tmp, "dados");
    private string JobFile => Path.Combine(Data, "trabalho-pendrive.json");

    private readonly FakeVolumeReader _volumes = new();
    private readonly FakeGameAdder _adder = new();
    private readonly FakeArtFiller _art = new();
    private readonly List<string> _log = [];
    private readonly FakePs1Adder _ps1;
    private readonly List<JobState> _saved = [];

    public ClientJobRunnerPs1Tests()
    {
        Directory.CreateDirectory(Stick);
        Directory.CreateDirectory(Library);
        Directory.CreateDirectory(Data);
        _ps1 = new FakePs1Adder(_log);
        _adder.Prepare = (paths, _) => paths.Select(Pending).ToList();
        _adder.Add = (g, target) =>
        {
            _log.Add("ps2:" + g.Title);
            var dest = target.IsoPath(g.Disc!, g.Title);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(g.IsoPath, dest);
            return new GameAddResult(dest, new ArtResult([], [], []), null);
        };
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    // ---- helpers ----

    private static PendingGame Pending(string path)
    {
        var disc = new DiscInfo(new GameCode("SLUS_212.34"), DiscMedia.DVD, new FileInfo(path).Length, true, path);
        return new PendingGame(path, disc, Path.GetFileNameWithoutExtension(path), DiscMedia.DVD, CopyMode.WholeIso, null, null);
    }

    private LibraryGame Ps2Game()
    {
        var path = Path.Combine(Library, "Jogo Novo.iso");
        File.WriteAllBytes(path, new byte[40_000]);
        return new LibraryGame(path, "Jogo Novo", 40_000, DateTime.UtcNow, new GameCode("SLUS_212.34"), DiscMedia.DVD, null);
    }

    private Ps1Game Ps1(string name, string? code)
    {
        var cue = Path.Combine(Library, "PS1", name + ".cue");
        Directory.CreateDirectory(Path.GetDirectoryName(cue)!);
        File.WriteAllText(cue, "FILE \"x.bin\" BINARY");
        return new Ps1Game(cue, name, Ps1Names.OplTitle(name), [new Ps1Disc(1, Ps1SourceKind.Cue, cue, 2_000_000, DateTime.UtcNow)],
            code is null ? null : new GameCode(code), null);
    }

    private Ps1Game Crash => Ps1("Crash Bandicoot (USA)", "SCUS_944.26");
    private Ps1Game Spyro => Ps1("Spyro the Dragon (USA)", "SCUS_942.28");

    private ClientPlan Plan(IReadOnlyList<LibraryGame> ps2, params Ps1Game[] ps1)
    {
        var reading = StickReader.Read(Stick, _volumes, new FakeTitles(), _ => 1, default);
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, reading) { NewGames = ps2, NewPs1Games = ps1 });
        Assert.Empty(plan.Problems);
        Assert.Equal(ps1.Length, plan.EnteringPs1.Count);
        return plan;
    }

    private ClientPorts Ports => new(_volumes, new FakeDiskOfPath(), _ => 1, _adder, _art,
        () => new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc), _ps1);

    private ClientJobRunner Runner(Action<JobState>? after = null) =>
        new(new JobStore(JobFile), new BackupRegistry(Path.Combine(Data, "backups.json")), Ports)
        {
            AfterSave = s => { _saved.Add(s); after?.Invoke(s); },
        };

    private async Task<JobReport> RunAsync(ClientPlan plan) =>
        Assert.IsType<JobOutcome.Finished>(await Runner().StartAsync(plan, null, null, null, default)).Report;

    // ---- tests ----

    [Fact]
    public async Task Ps1GamesInstalledAfterPs2()
    {
        var crash = Crash;
        var spyro = Spyro;

        var report = await RunAsync(Plan([Ps2Game()], crash, spyro));

        Assert.Empty(report.Failures);
        Assert.Equal(
        [
            "ps2:Jogo Novo", "ps1:assets", "ps1:shared",
            "ps1:install:Crash Bandicoot (USA)", "ps1:install:Spyro the Dragon (USA)",
            "ps1:art:XX.Crash Bandicoot (USA).ELF", "ps1:art:XX.Spyro the Dragon (USA).ELF",
        ], _log);
        var stages = _saved.Select(s => s.Stage).Distinct().ToList();
        Assert.Equal([JobStage.Start, JobStage.Deleting, JobStage.Renaming, JobStage.AddingNew, JobStage.AddingPs1,
            JobStage.Art, JobStage.Checking, JobStage.Done], stages);
        Assert.Contains(_saved, s => s.Stage == JobStage.AddingPs1 && s.Done.Contains("ps1:" + crash.Key));
    }

    [Fact]
    public async Task AssetFailureFailsOnlyPs1()
    {
        _ps1.AssetFailure = new Ps1AssetException(AssetText);

        var report = await RunAsync(Plan([Ps2Game()], Crash, Spyro));

        Assert.True(File.Exists(Path.Combine(Stick, @"DVD\SLUS_212.34.Jogo Novo.iso")));
        Assert.Empty(_ps1.Installed);
        Assert.Empty(_ps1.SharedExFat);
        Assert.Empty(_ps1.Art);
        Assert.Equal(
        [
            new ItemFailure("Crash Bandicoot (USA)", AssetText + Ps2Written + Retry),
            new ItemFailure("Spyro the Dragon (USA)", AssetText + Ps2Written + Retry),
        ], report.Failures);
        Assert.Empty(report.Ps1Added);
        Assert.False(report.Ps1NeedsMemoryCardCopy);
        Assert.Null(new JobStore(JobFile).Load());
    }

    [Fact]
    public async Task AssetFolderErrorFailsOnlyPs1()
    {
        _ps1.AssetFailure = new IOException("Não há espaço suficiente no disco.");

        var report = await RunAsync(Plan([Ps2Game()], Crash));

        Assert.True(File.Exists(Path.Combine(Stick, @"DVD\SLUS_212.34.Jogo Novo.iso")));
        Assert.Empty(_ps1.Installed);
        var failure = Assert.Single(report.Failures);
        Assert.Equal("Crash Bandicoot (USA)", failure.Name);
        Assert.Equal("Não consegui guardar os arquivos de PS1 neste computador: Não há espaço suficiente no disco. "
            + "Confira se há espaço no disco do computador." + Ps2Written + Retry,
            failure.Message);
        Assert.Null(new JobStore(JobFile).Load());   // finished, not stuck at AddingPs1
    }

    [Fact]
    public async Task BrokenAssetListFailsOnlyPs1()
    {
        _ps1.AssetFailure = new InvalidOperationException("ps1-sources.json inválido: reinstale o PS2 Kit.");

        var report = await RunAsync(Plan([], Crash));

        Assert.Equal([new ItemFailure("Crash Bandicoot (USA)", "ps1-sources.json inválido: reinstale o PS2 Kit." + Retry)],
            report.Failures);
        Assert.Null(new JobStore(JobFile).Load());
    }

    [Fact]
    public async Task AssetFailureWithoutPs2SaysNothingAboutPs2()
    {
        _ps1.AssetFailure = new Ps1AssetException(AssetText);

        var report = await RunAsync(Plan([], Crash));

        Assert.Equal([new ItemFailure("Crash Bandicoot (USA)", AssetText + Retry)], report.Failures);
    }

    [Fact]
    public async Task AssetFailureAfterFailedPs2SaysNothingAboutPs2()
    {
        _ps1.AssetFailure = new Ps1AssetException(AssetText);
        _adder.Add = (_, _) => throw new IOException("O dispositivo não está pronto.");

        var report = await RunAsync(Plan([Ps2Game()], Crash));

        Assert.Contains(new ItemFailure("Crash Bandicoot (USA)", AssetText + Retry), report.Failures);
    }

    [Fact]
    public async Task AssetCancellationPropagates()
    {
        _ps1.AssetFailure = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Runner().StartAsync(Plan([], Crash), null, null, null, default));

        Assert.Equal(JobStage.AddingPs1, new JobStore(JobFile).Load()!.Stage);
    }

    [Fact]
    public async Task ResumeSkipsDonePs1()
    {
        var crash = Crash;
        var spyro = Spyro;
        var plan = Plan([], crash, spyro);
        var crashed = false;

        await Assert.ThrowsAsync<SimulatedCrash>(() => Runner(s =>
        {
            if (!crashed && s.Done.Contains("ps1:" + crash.Key))
            {
                crashed = true;
                throw new SimulatedCrash();
            }
        }).StartAsync(plan, null, null, null, default));

        Assert.Equal([crash.Key], _ps1.Installed);
        Assert.Equal(JobStage.AddingPs1, new JobStore(JobFile).Load()!.Stage);

        var report = Assert.IsType<JobOutcome.Finished>(await Runner().ResumeAsync(Stick, null, null, default)).Report;

        Assert.Empty(report.Failures);
        Assert.Equal([crash.Key, spyro.Key], _ps1.Installed);   // the first game was never written twice
        Assert.Equal(["Crash Bandicoot", "Spyro the Dragon"], report.Ps1Added);
        Assert.Equal(["XX.Crash Bandicoot (USA).ELF", "XX.Spyro the Dragon (USA).ELF"], _ps1.Art.Select(a => a.ArtKey));
    }

    [Fact]
    public async Task FragmentedPs1Reported()
    {
        var crash = Crash;
        _ps1.Install = g => new Ps1Written(Ps1Names.ElfName(g), Path.Combine(Stick, "APPS", g.OplTitle), g.Code,
            Fragmented: g.Key == crash.Key);

        var report = await RunAsync(Plan([], crash, Spyro));

        Assert.Empty(report.Failures);   // a warning, not a failure
        Assert.Equal(["Crash Bandicoot (PS1)"], report.Fragmented);
        Assert.Equal(["Crash Bandicoot", "Spyro the Dragon"], report.Ps1Added);
    }

    [Fact]
    public async Task InstallErrorFailsOnlyThatGame()
    {
        var crash = Crash;
        _ps1.Install = g => g.Key == crash.Key
            ? throw new Ps1FormatException("O CUE não tem nenhuma faixa. Confira se o arquivo é mesmo um CUE de jogo de PS1.")
            : new Ps1Written(Ps1Names.ElfName(g), Path.Combine(Stick, "APPS", g.OplTitle), g.Code, false);

        var report = await RunAsync(Plan([], crash, Spyro));

        var failure = Assert.Single(report.Failures);
        Assert.Equal("Crash Bandicoot (USA)", failure.Name);
        Assert.Contains("O CUE não tem nenhuma faixa", failure.Message);
        Assert.Equal(["Spyro the Dragon"], report.Ps1Added);
        Assert.Equal(["XX.Spyro the Dragon (USA).ELF"], _ps1.Art.Select(a => a.ArtKey));
    }

    [Fact]
    public async Task Ps1ArtUsesElfKey()
    {
        var crash = Crash;
        var noCode = Ps1("Jogo Sem Codigo (Brazil)", null);
        _ps1.FillArt = (_, _) => new ArtResult([ArtType.ICO], [ArtType.BG], [ArtType.COV]);

        var report = await RunAsync(Plan([], crash, noCode));

        var art = Assert.Single(_ps1.Art);   // no code, no art
        Assert.Equal("SCUS_944.26", art.Code.Value);
        Assert.Equal("XX.Crash Bandicoot (USA).ELF", art.ArtKey);
        Assert.Equal(Stick, art.Root);
        var failure = Assert.Single(report.Failures);   // a type the source does not have is no failure
        Assert.Equal("Crash Bandicoot (USA)", failure.Name);
        Assert.Contains("frente", failure.Message);
        Assert.DoesNotContain("fundo", failure.Message);
        Assert.Contains(_saved, s => s.Done.Contains("ps1arte:" + crash.Key));
        Assert.Empty(_art.Filled);
    }

    [Fact]
    public async Task Ps1WithoutCoverListedAsArtMissing()
    {
        var crash = Crash;
        var spyro = Spyro;
        var noCode = Ps1("Jogo Sem Codigo (Brazil)", null);
        var broken = Ps1("Tekken 3 (USA)", "SCUS_944.02");
        _ps1.FillArt = (code, _) => code.Value switch
        {
            "SCUS_944.26" => new ArtResult([ArtType.ICO], [ArtType.COV], []),   // the source has no cover
            "SCUS_944.02" => throw new IOException("O dispositivo não está pronto."),
            _ => new ArtResult(Enum.GetValues<ArtType>(), [], []),
        };

        var report = await RunAsync(Plan([], crash, spyro, noCode, broken));

        Assert.Equal(["Crash Bandicoot", "Jogo Sem Codigo", "Tekken 3"], report.ArtMissing.Order().ToList());
        Assert.Equal(["Crash Bandicoot", "Jogo Sem Codigo", "Spyro the Dragon", "Tekken 3"], report.Ps1Added.Order().ToList());
    }

    [Theory]
    [InlineData(TargetFileSystem.ExFat, true)]
    [InlineData(TargetFileSystem.Fat32, false)]
    public async Task ReportListsPs1AndExFatHint(TargetFileSystem fs, bool exFat)
    {
        _volumes.FileSystem = fs;

        var report = await RunAsync(Plan([], Crash, Spyro));

        Assert.Equal([exFat], _ps1.SharedExFat);
        Assert.Equal(["Crash Bandicoot", "Spyro the Dragon"], report.Ps1Added);
        Assert.Equal(exFat, report.Ps1NeedsMemoryCardCopy);
    }

    [Fact]
    public async Task RealAdderWritesPs1ArtUnderElfKey()
    {
        const string cov = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS1/SCUS_944.26/SCUS_944.26_COV.png";
        var http = new FakeHttpSource().Respond(cov, 200, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);
        var cache = Path.Combine(_tmp, "cache");
        var adder = new Ps1Adder(new Ps1AssetStore(http, Path.Combine(cache, "ps1-files")),
            new ArtCatalog(http, Path.Combine(cache, "ps1"), ArtSourceConfig.LoadDefault().ForPs1()), new ArtInstaller(http, cache));

        var r = await adder.FillArtAsync(new GameCode("SCUS_944.26"), "XX.Crash Bandicoot (USA).ELF", Stick, default);

        Assert.Equal([ArtType.COV], r.Installed);
        Assert.Empty(r.Failed);
        Assert.True(File.Exists(Path.Combine(Stick, "ART", "XX.Crash Bandicoot (USA).ELF_COV.png")));
    }

    [Fact]
    public async Task NoPs1NoAssetDownload()
    {
        var report = await RunAsync(Plan([Ps2Game()]));

        Assert.Empty(report.Failures);
        Assert.Equal(0, _ps1.EnsureCalls);
        Assert.Equal(["ps2:Jogo Novo"], _log);
        Assert.DoesNotContain(_saved, s => s.Stage == JobStage.AddingPs1);
        Assert.Empty(report.Ps1Added);
        Assert.False(report.Ps1NeedsMemoryCardCopy);
    }
}
