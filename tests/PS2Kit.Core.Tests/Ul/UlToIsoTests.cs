using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

public sealed class UlToIsoTests : IDisposable
{
    private readonly UlSample _s = new();
    private const long Gib = 1024L * 1024 * 1024;

    public void Dispose() => _s.Dispose();

    private DriveTarget Target(TargetFileSystem fs = TargetFileSystem.ExFat, long free = 10 * Gib, IsoNaming naming = IsoNaming.Old) =>
        new(_s.Root, fs, free) { Naming = naming };

    private InstalledGame Game(string code) => DriveScanner.Scan(_s.Root).Single(g => g.Storage == GameStorage.Ul && g.Code?.Value == code);

    private Task<ConvertResult> ConvertAsync(InstalledGame g, DriveTarget? t = null, IProgress<CopyProgress>? progress = null,
        CancellationToken ct = default, Func<string, string>? alter = null, Action<string>? delete = null) =>
        UlToIso.ConvertAsync(t ?? Target(), g, progress, ct, UlSample.Limits, alter, delete);

    private sealed class SyncProgress(Action<CopyProgress> a) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) => a(value);
    }

    private async Task<(UlEntry Entry, string Iso)> OneAsync(string code = "SLUS_203.12", string name = "Final Fantasy X")
    {
        var e = await _s.PutAsync(code, name);
        var iso = Directory.GetFiles(Path.Combine(_s.Dir, "src")).OrderBy(File.GetCreationTimeUtc).Last();
        return (e, iso);
    }

    [Fact]
    public async Task Iso_equals_the_original_and_the_parts_are_gone()
    {
        var (e, iso) = await OneAsync();

        var r = await ConvertAsync(Game("SLUS_203.12"));

        Assert.Equal(Path.Combine(_s.Root, "CD", "SLUS_203.12.Final Fantasy X.iso"), r.NewPath);
        Assert.Equal(File.ReadAllBytes(iso), File.ReadAllBytes(r.NewPath));
        Assert.Empty(UlCfgFile.Read(_s.Root));
        for (int i = 0; i < e.Parts; i++) Assert.False(File.Exists(_s.PartPath(e, i)));
        Assert.Empty(Directory.GetFiles(_s.Root, "*.part", SearchOption.AllDirectories));
        Assert.Null(r.Warning);
        var g = Assert.Single(DriveScanner.Scan(_s.Root));
        Assert.Equal(GameStorage.IsoCd, g.Storage);
    }

    [Fact]
    public async Task Name_always_has_the_code_even_on_exfat()
    {
        await OneAsync();
        var r = await ConvertAsync(Game("SLUS_203.12"), Target(naming: IsoNaming.New));
        Assert.Equal("SLUS_203.12.Final Fantasy X.iso", Path.GetFileName(r.NewPath));
    }

    [Fact]
    public async Task Other_games_in_the_list_stay_byte_for_byte()
    {
        var a = await _s.PutAsync("SCUS_971.13", "Ico");
        await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        var b = await _s.PutAsync("SLES_500.01", "Gran Turismo 4");

        await ConvertAsync(Game("SLUS_203.12"));

        Assert.Equal([.. a.ToBytes(), .. b.ToBytes()], File.ReadAllBytes(_s.Cfg));
        for (int i = 0; i < a.Parts; i++) Assert.True(File.Exists(_s.PartPath(a, i)));
        for (int i = 0; i < b.Parts; i++) Assert.True(File.Exists(_s.PartPath(b, i)));
    }

    [Fact]
    public void Fat32_refuses_four_gigabytes_and_accepts_one_byte_less()
    {
        Assert.Null(UlToIso.WhyNotOn(TargetFileSystem.Fat32, CopyPlanner.Fat32MaxFileBytes));
        var why = UlToIso.WhyNotOn(TargetFileSystem.Fat32, CopyPlanner.Fat32MaxFileBytes + 1);
        Assert.StartsWith("Este jogo tem 4,0 GB e o pendrive é FAT32", why);
        Assert.Null(UlToIso.WhyNotOn(TargetFileSystem.ExFat, 40 * Gib));
    }

    [Fact]
    public async Task No_space_is_said_apart_from_the_other_problems()
    {
        await OneAsync();

        var p = UlToIso.Plan(Target(free: 1000), Game("SLUS_203.12"), UlSample.Limits);

        Assert.Null(p.Problem);
        Assert.StartsWith("Falta espaço: para juntar as partes", p.NoSpace);
        Assert.False(p.ToZso);
        Assert.Equal(new FileInfo(Directory.GetFiles(Path.Combine(_s.Dir, "src")).Single()).Length, p.IsoBytes);
    }

    [Fact]
    public async Task Missing_part_is_refused()
    {
        var (e, _) = await OneAsync();
        File.Delete(_s.PartPath(e, 1));
        var before = _s.Contents(skipKitFolder: false);

        var p = UlToIso.Plan(Target(), Game("SLUS_203.12"), UlSample.Limits);

        Assert.Equal("Não achei todas as partes deste jogo no pendrive. Abra Verificar pendrive para ver o que falta.", p.Problem);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConvertAsync(Game("SLUS_203.12")));
        Assert.Equal(before, _s.Contents(skipKitFolder: false));
    }

    [Fact]
    public async Task Wrong_count_in_the_record_sends_to_the_check()
    {
        await OneAsync();
        var all = File.ReadAllBytes(_s.Cfg);
        all[47] = 5;
        File.WriteAllBytes(_s.Cfg, all);

        Assert.Contains("Verificar pendrive", UlToIso.Plan(Target(), Game("SLUS_203.12"), UlSample.Limits).Problem);
    }

    [Fact]
    public async Task Two_records_of_the_code_are_refused()
    {
        var (e, _) = await OneAsync();
        var other = new UlEntry("Outro Nome", e.Code, e.Parts, e.Media);
        File.WriteAllBytes(_s.Cfg, [.. File.ReadAllBytes(_s.Cfg), .. other.ToBytes()]);
        for (int i = 0; i < e.Parts; i++) File.Copy(_s.PartPath(e, i), _s.PartPath(other, i));
        var before = _s.Contents(skipKitFolder: false);
        var game = DriveScanner.Scan(_s.Root).First(g => g.Storage == GameStorage.Ul);

        Assert.Equal("A lista tem dois jogos em partes com este código. Abra Verificar pendrive e resolva isso antes.",
            UlToIso.Plan(Target(), game, UlSample.Limits).Problem);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConvertAsync(game));
        Assert.Equal(before, _s.Contents(skipKitFolder: false));
    }

    [Fact]
    public async Task Existing_iso_is_never_overwritten()
    {
        await OneAsync();
        var dest = Path.Combine(_s.Root, "CD", "SLUS_203.12.Final Fantasy X.iso");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.WriteAllText(dest, "meu");

        Assert.Equal("Já existe um arquivo chamado SLUS_203.12.Final Fantasy X.iso no pendrive. Apague ou renomeie esse arquivo antes.",
            UlToIso.Plan(Target(), Game("SLUS_203.12"), UlSample.Limits).Problem);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConvertAsync(Game("SLUS_203.12")));
        Assert.Equal("meu", File.ReadAllText(dest));
    }

    [Fact]
    public async Task Mismatch_keeps_the_parts_and_the_record()
    {
        await OneAsync();
        var before = _s.Contents(skipKitFolder: false);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => ConvertAsync(Game("SLUS_203.12"), alter: _ => "0000"));

        Assert.Equal("A ISO não saiu igual às partes; nada mudou no pendrive. Tente de novo; se repetir, o pendrive pode estar com defeito.", e.Message);
        Assert.Equal(before, _s.Contents(skipKitFolder: false));
        Assert.Empty(Directory.GetFiles(_s.Root, "*.part", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(_s.Root, "*.iso", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("Juntando o jogo")]
    [InlineData("Conferindo o jogo")]
    public async Task Cancel_keeps_everything_and_leaves_no_part_file(string stage)
    {
        await OneAsync();
        var before = _s.Contents(skipKitFolder: false);
        using var cts = new CancellationTokenSource();
        var p = new SyncProgress(x => { if (x.Stage == stage) cts.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ConvertAsync(Game("SLUS_203.12"), progress: p, ct: cts.Token));

        Assert.Equal(before, _s.Contents(skipKitFolder: false));
        Assert.Empty(Directory.GetFiles(_s.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Repair_stopped_in_the_middle_refuses_to_join()
    {
        await OneAsync();
        _s.Interrupt();

        var p = UlToIso.Plan(Target(), Game("SLUS_203.12"), UlSample.Limits);

        Assert.Equal(UlRepair.InterruptedText, p.Problem);
    }

    [Fact]
    public async Task Part_that_cannot_be_deleted_is_a_warning()
    {
        var (e, _) = await OneAsync();

        var r = await ConvertAsync(Game("SLUS_203.12"), delete: path =>
        {
            if (path.EndsWith(".01", StringComparison.Ordinal)) throw new IOException("em uso");
            File.Delete(path);
        });

        Assert.True(File.Exists(r.NewPath));
        Assert.Empty(UlCfgFile.Read(_s.Root));
        Assert.Equal($"A ISO está pronta e conferida, mas sobraram partes antigas deste jogo. Apague pelo Explorador do Windows os arquivos que começam com ul.{UsbaCrc32.Compute(e.Name):X8}.SLUS_203.12.", r.Warning);
        Assert.True(File.Exists(_s.PartPath(e, 1)));
        Assert.False(File.Exists(_s.PartPath(e, 2)));
    }

    [Fact]
    public async Task Locked_cfg_keeps_the_iso_and_warns()
    {
        var (e, _) = await OneAsync();
        FileStream? lockStream = null;
        var p = new SyncProgress(x => { if (x.Stage == "Conferindo o jogo") lockStream ??= new FileStream(_s.Cfg, FileMode.Open, FileAccess.Read, FileShare.None); });
        try
        {
            var r = await ConvertAsync(Game("SLUS_203.12"), progress: p);

            Assert.True(File.Exists(r.NewPath));
            Assert.StartsWith("A ISO está pronta e conferida, mas não consegui tirar o jogo da lista antiga", r.Warning);
            for (int i = 0; i < e.Parts; i++) Assert.True(File.Exists(_s.PartPath(e, i)));   // the record is still there: its parts stay
        }
        finally { lockStream?.Dispose(); }
        Assert.Single(UlCfgFile.Read(_s.Root));
    }

    [Fact]
    public async Task Progress_says_it_is_joining_then_checking()
    {
        await OneAsync();
        var stages = new List<string>();
        await ConvertAsync(Game("SLUS_203.12"), progress: new SyncProgress(x => { if (stages.LastOrDefault() != x.Stage) stages.Add(x.Stage); }));
        Assert.Equal(["Juntando o jogo", "Conferindo o jogo"], stages);
    }

    [Fact]
    public async Task Stick_converter_sends_ul_games_here()
    {
        // Real part size: the tiny disc fits in one part.
        var disc = DiscInspector.Inspect(_s.NewIso("SLUS_203.12"));
        await new UlSplitter().SplitAsync(disc, "Final Fantasy X", _s.Root, new Progress<CopyProgress>(), CancellationToken.None);
        var g = Game("SLUS_203.12");

        var plan = StickConverter.Plan(Target(), g);
        Assert.Null(plan.Problem);
        Assert.False(plan.ToZso);
        Assert.Null(StickConverter.WhyCannotConvert(Target(), g));
        var r = await StickConverter.ConvertAsync(Target(), g, null, CancellationToken.None);
        Assert.EndsWith(Path.Combine("CD", "SLUS_203.12.Final Fantasy X.iso"), r.NewPath);
        Assert.Empty(UlCfgFile.Read(_s.Root));
    }
}
