using System.Text;
using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Packages;
using PS2Kit.Core.Tests.Fakes;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Games;

public sealed class AddGamesServiceTests : IDisposable
{
    private const string Ffx = "SLUS_203.12";
    private const string ArtBase = "https://raw.githubusercontent.com/Luden02/psx-ps2-opl-art-database/main/PS2/SLUS_203.12/SLUS_203.12_";
    private const string Csv = "\"sep=,\"\nID,ID2,Title\nSLUS-20312,SLUS_203.12,\"Final Fantasy X\"\n";
    private const long Gib = 1024L * 1024 * 1024;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-add-" + Guid.NewGuid().ToString("N"));
    private string Src => Path.Combine(_root, "src");
    private string Drive => Path.Combine(_root, "drive");
    private string Cache => Path.Combine(_root, "cache");

    public AddGamesServiceTests()
    {
        Directory.CreateDirectory(Src);
        Directory.CreateDirectory(Drive);
        Directory.CreateDirectory(Cache);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private DriveTarget Target => new(Drive, TargetFileSystem.ExFat, 50 * Gib);

    private string MakeIso(string code, string? dir = null, string? fileName = null)
    {
        var built = new TestIsoBuilder()
            .AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes($"BOOT2 = cdrom0:\\{code};1\r\nVER = 1.00\r\n"))
            .AddRootFile(code, new byte[16])
            .Build(dir ?? Src);
        if (fileName is null) return built;
        var final = Path.Combine(Path.GetDirectoryName(built)!, fileName);
        File.Move(built, final);
        return final;
    }

    private static byte[] Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private async Task<AddGamesService> NewServiceAsync(FakeHttpSource? http = null)
    {
        http ??= new FakeHttpSource().Respond(TitleDatabase.DefaultUrl, 200, Csv).Respond(ArtBase + "COV.png", 200, Png);
        var titles = await TitleDatabase.LoadAsync(http, Cache, default);
        return new AddGamesService(titles, new ArtCatalog(http, Cache), new ArtInstaller(http, Cache), new GameCopier());
    }

    private static readonly IProgress<CopyProgress> NoProgress = new Progress<CopyProgress>();

    [Fact]
    public async Task Folder_with_good_and_bad_isos_returns_both_with_problem_on_bad()
    {
        MakeIso(Ffx, Src, "a-good.iso");
        File.WriteAllBytes(Path.Combine(Src, "b-bad.iso"), new byte[5000]);
        var sub = Path.Combine(Src, "sub");
        Directory.CreateDirectory(sub);
        MakeIso("SLES_503.86", sub, "c-in-sub.ISO");
        File.WriteAllText(Path.Combine(Src, "notes.txt"), "x");

        var svc = await NewServiceAsync();
        var list = await svc.PrepareAsync([Src], Target, false, default);

        Assert.Equal(3, list.Count);
        var good = list.Single(g => g.IsoPath.EndsWith("a-good.iso"));
        Assert.Null(good.Problem);
        Assert.Equal(new GameCode(Ffx), good.Disc!.Code);
        Assert.Equal("a-good", good.Title);
        Assert.Equal(CopyMode.WholeIso, good.Mode);
        var bad = list.Single(g => g.IsoPath.EndsWith("b-bad.iso"));
        Assert.Null(bad.Disc);
        Assert.False(string.IsNullOrWhiteSpace(bad.Problem));
        Assert.Null(list.Single(g => g.IsoPath.EndsWith("c-in-sub.ISO")).Problem);
    }

    [Fact]
    public async Task Non_iso_file_passed_explicitly_is_a_problem_and_paths_are_deduped()
    {
        var txt = Path.Combine(Src, "notes.txt");
        File.WriteAllText(txt, "x");
        var iso = MakeIso(Ffx);

        var svc = await NewServiceAsync();
        var list = await svc.PrepareAsync([txt, iso, Src], Target, false, default);

        Assert.Equal(2, list.Count);
        Assert.Equal("Este arquivo não é uma ISO.", list[0].Problem);
        Assert.Equal(iso, list[1].IsoPath);
    }

    private string MakeCue(string name, bool audio)
    {
        var iso = File.ReadAllBytes(MakeIso(Ffx, Path.Combine(_root, "tmpiso")));
        var raw = BinCueSourceTests.Wrap(iso, 2);
        var sectors = raw.Length / 2352;
        File.WriteAllBytes(Path.Combine(Src, name + ".bin"), audio ? [.. raw, .. new byte[2352 * 3]] : raw);
        var cue = Path.Combine(Src, name + ".cue");
        var body = $"FILE \"{name}.bin\" BINARY\n TRACK 01 MODE2/2352\n  INDEX 01 00:00:00\n";
        if (audio) body += $" TRACK 02 AUDIO\n  INDEX 01 {sectors / 4500:D2}:{sectors % 4500 / 75:D2}:{sectors % 75:D2}\n";
        File.WriteAllText(cue, body);
        return cue;
    }

    [Fact]
    public async Task Prepare_accepts_cue_and_warns_audio()
    {
        var cue = MakeCue("Final Fantasy X", audio: true);
        var svc = await NewServiceAsync();

        var list = await svc.PrepareAsync([cue], Target, false, default);

        var g = Assert.Single(list);
        Assert.Null(g.Problem);
        Assert.Equal(new GameCode(Ffx), g.Disc!.Code);
        Assert.Equal("As trilhas de música deste jogo não vão para o pendrive (o OPL não toca).", g.Warning);
    }

    [Fact]
    public async Task Prepare_counts_bin_and_cue_once()
    {
        var cue = MakeCue("one", audio: false);
        var bin = Path.ChangeExtension(cue, ".bin");
        var svc = await NewServiceAsync();

        var byFiles = await svc.PrepareAsync([bin, cue], Target, false, default);
        var byFolder = await svc.PrepareAsync([Src], Target, false, default);

        Assert.Equal(cue, Assert.Single(byFiles).IsoPath);
        Assert.Equal(cue, Assert.Single(byFolder).IsoPath);
        Assert.Null(byFolder[0].Warning);
    }

    [Fact]
    public async Task Folder_scan_skips_stray_bin_quietly_but_a_picked_one_shows_the_problem()
    {
        var good = MakeIso(Ffx);
        var stray = Path.Combine(Src, "Track 02.bin");
        File.WriteAllBytes(stray, new byte[2352 * 40]);
        var svc = await NewServiceAsync();

        var byFolder = await svc.PrepareAsync([Src], Target, false, default);
        var picked = await svc.PrepareAsync([stray], Target, false, default);

        Assert.Equal(good, Assert.Single(byFolder).IsoPath);
        Assert.NotNull(Assert.Single(picked).Problem);
    }

    [Fact]
    public async Task Duplicate_code_is_flagged_for_drive_and_batch()
    {
        // Already on the drive.
        Directory.CreateDirectory(Path.Combine(Drive, "DVD"));
        File.WriteAllBytes(Path.Combine(Drive, "DVD", "SLUS_203.12.Old Name.iso"), new byte[10]);
        var iso = MakeIso(Ffx);
        var other = MakeIso("SLES_503.86");
        var twin = MakeIso("SLES_503.86");

        var svc = await NewServiceAsync();
        var list = await svc.PrepareAsync([iso, other, twin], Target, false, default);

        Assert.Equal(new GameCode(Ffx), list[0].DuplicateOf);
        Assert.Null(list[1].DuplicateOf);
        Assert.Equal(new GameCode("SLES_503.86"), list[2].DuplicateOf);   // earlier item in the same batch
    }

    [Fact]
    public async Task Iso_without_its_boot_file_gets_a_non_blocking_warning()
    {
        var noElf = new TestIsoBuilder()
            .AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes($"BOOT2 = cdrom0:\\{Ffx};1\r\nVER = 1.00\r\n"))
            .Build(Path.Combine(Src, "noelf"));
        var good = MakeIso("SLES_503.86");

        var svc = await NewServiceAsync();
        var list = await svc.PrepareAsync([noElf, good], Target, false, default);

        var bad = list.Single(g => g.IsoPath == noElf);
        Assert.Null(bad.Problem);   // still allowed
        Assert.Equal("O arquivo de inicialização do jogo não foi encontrado na ISO; ela pode estar corrompida.", bad.Warning);
        Assert.Null(list.Single(g => g.IsoPath == good).Warning);
    }

    [Theory]
    [InlineData("jogo.txt", "Este arquivo não é uma ISO.")]
    public async Task Other_formats_get_a_specific_explanation(string fileName, string expected)
    {
        var file = Path.Combine(Src, fileName);
        File.WriteAllText(file, "x");
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([file], Target, false, default)).Single();
        Assert.Equal(expected, g.Problem);
    }

    [Fact]
    public async Task Unknown_code_uses_file_name_as_title()
    {
        var iso = MakeIso("SLUS_999.99", Src, "Meu   Jogo  Remix.iso");
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([iso], Target, false, default)).Single();
        Assert.Equal("Meu Jogo Remix", g.Title);
    }

    [Fact]
    public async Task Prepare_UsesFileNameTitle_NotDatabase()
    {
        var iso = MakeIso(Ffx, Src, "SLUS_203.12.God of War II (BR).iso");
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([iso], Target, false, default)).Single();
        Assert.Equal("God of War II (BR)", g.Title);
    }

    [Fact]
    public async Task Prepare_CodeOnlyFileName_UsesDatabaseTitle()
    {
        var iso = MakeIso(Ffx, Src, "SLUS_203.12.iso");
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([iso], Target, false, default)).Single();
        Assert.Equal("Final Fantasy X", g.Title);
    }

    [Fact]
    public async Task Prepare_TitleOverrideWins()
    {
        var iso = MakeIso(Ffx, Src, "SLUS_203.12.God of War II (BR).iso");
        var svc = await NewServiceAsync();
        var titles = new Dictionary<string, string> { [iso] = "Tekken 5 (EUA)" };
        var g = (await svc.PrepareAsync([iso], Target, false, default, titles)).Single();
        Assert.Equal("Tekken 5 (EUA)", g.Title);
    }

    [Fact]
    public async Task Add_creates_opl_folders_copies_and_installs_art()
    {
        var iso = MakeIso(Ffx, Src, "SLUS_203.12.iso");
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([iso], Target, false, default)).Single() with { Media = DiscMedia.DVD };

        var r = await svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType> { ArtType.COV }, NoProgress, default);

        Assert.Equal(Path.Combine(Drive, "DVD", "SLUS_203.12.Final Fantasy X.iso"), r.FinalPath);
        Assert.True(File.Exists(r.FinalPath));
        Assert.True(Directory.Exists(Path.Combine(Drive, "CFG")));
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_COV.png")));
        Assert.Contains(ArtType.COV, r.Art.Installed);
        Assert.Null(r.Warning);
    }

    [Fact]
    public async Task Add_still_copies_when_art_is_unreachable()
    {
        var titleHttp = new FakeHttpSource().Respond(TitleDatabase.DefaultUrl, 200, Csv);
        var titles = await TitleDatabase.LoadAsync(titleHttp, Cache, default);
        var offline = FakeHttpSource.Offline();
        var cache2 = Path.Combine(_root, "c2");
        var svc = new AddGamesService(titles, new ArtCatalog(offline, cache2), new ArtInstaller(offline, cache2), new GameCopier());
        var iso = MakeIso(Ffx);
        var g = (await svc.PrepareAsync([iso], Target, false, default)).Single();

        var r = await svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType> { ArtType.COV }, NoProgress, default);

        Assert.True(File.Exists(r.FinalPath));
        Assert.Empty(r.Art.Installed);
        Assert.Equal([ArtType.COV], r.Art.Missing);
        Assert.Equal([ArtType.COV], r.Art.Failed);   // offline: "confira a internet", not "sem capa"
        Assert.Empty(r.Art.NotFound);
    }

    [Fact]
    public async Task Translation_with_a_changed_code_gets_the_art_of_the_original_under_its_own_code()
    {
        // MALL_026.04 is the code the Brazilian translation boots; the art source only knows the Japanese original.
        var http = new FakeHttpSource().Respond(TitleDatabase.DefaultUrl, 200, Csv)
            .Respond(ArtBase + "COV.png", 200, Png);
        var svc = await NewServiceAsync(http);
        var g = (await svc.PrepareAsync([MakeIso("MALL_026.04", Src, "Final Fantasy X (BR).iso")], Target, false, default)).Single();

        var r = await svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType> { ArtType.COV }, NoProgress, default);

        Assert.Equal([ArtType.COV], r.Art.Installed);
        Assert.Equal("capas de Final Fantasy X (SLUS_203.12)", r.Art.BorrowedFrom);
        Assert.True(File.Exists(Path.Combine(Drive, "ART", "MALL_026.04_COV.png")));
        Assert.False(File.Exists(Path.Combine(Drive, "ART", "SLUS_203.12_COV.png")));
    }

    [Fact]
    public async Task A_mod_with_art_made_for_it_gets_that_art_and_says_so()
    {
        var cover = PS2Kit.Core.Tests.Art.TestImages.Png(140, 200);
        var http = new FakeHttpSource().Respond(TitleDatabase.DefaultUrl, 200, Csv)
            .Respond("https://raw.githubusercontent.com/SrCortez/ps2-kit/main/listas/artes-de-mods/mario/COV.png", 200, cover);
        var mods = PS2Kit.Core.Tests.Art.ModOwnArtTests.Parse(PS2Kit.Core.Tests.Art.ModOwnArtTests.Row("SLUS_999.99", "Mario no PS2",
            PS2Kit.Core.Tests.Art.ModOwnArtTests.Arts("mario", PS2Kit.Core.Tests.Art.ModOwnArtTests.FileRow("COV", cover))));
        var titles = (await TitleDatabase.LoadAsync(http, Cache, default)).WithMods(_ => Task.FromResult(mods));
        var svc = new AddGamesService(titles, new ArtCatalog(http, Cache), new ArtInstaller(http, Cache), new GameCopier());
        var g = (await svc.PrepareAsync([MakeIso("SLUS_999.99", Src, "Mario no PS2.iso")], Target, false, default)).Single();

        var r = await svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType> { ArtType.COV, ArtType.ICO }, NoProgress, default);

        Assert.Equal([ArtType.COV], r.Art.Installed);
        Assert.Equal([ArtType.ICO], r.Art.NotFound);
        Assert.Equal("capas feitas para Mario no PS2, por Fulano", r.Art.MadeFor);
        Assert.Null(r.Art.BorrowedFrom);
        Assert.Equal(cover, File.ReadAllBytes(Path.Combine(Drive, "ART", "SLUS_999.99_COV.png")));
    }

    [Fact]
    public async Task Art_the_source_does_not_have_is_reported_as_not_found()
    {
        // COV exists, LAB and BG answer 404: the add reports them as NotFound (never silently dropped).
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([MakeIso(Ffx)], Target, false, default)).Single();

        var r = await svc.AddAsync(g, Target, ArtPickMode.First,
            new HashSet<ArtType> { ArtType.BG, ArtType.COV, ArtType.LAB }, NoProgress, default);

        Assert.Equal([ArtType.COV], r.Art.Installed);
        Assert.Equal([ArtType.LAB, ArtType.BG], r.Art.NotFound);
        Assert.Empty(r.Art.Failed);
        Assert.Equal([ArtType.LAB, ArtType.BG], r.Art.Missing);
    }

    [Fact]
    public async Task Mixed_offline_slot_is_failed_and_missing_slot_is_not_found()
    {
        // COV answers 404 everywhere (source lacks it); the BG probes fail (network): BG is Failed, COV NotFound.
        var http = new FakeHttpSource().Respond(TitleDatabase.DefaultUrl, 200, Csv);
        for (var i = 0; i < 7; i++) http.ThrowFor($"{ArtBase}BG_{i:00}.png");
        var svc = await ServiceWithArt(http);
        var g = (await svc.PrepareAsync([MakeIso(Ffx)], Target, false, default)).Single();

        var r = await svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType> { ArtType.COV, ArtType.BG }, NoProgress, default);

        Assert.Empty(r.Art.Installed);
        Assert.Equal([ArtType.COV], r.Art.NotFound);
        Assert.Equal([ArtType.BG], r.Art.Failed);
    }

    private sealed class ThrowingExists(Action? onCall = null) : PS2Kit.Core.Net.IHttpSource
    {
        public Task<PS2Kit.Core.Net.HttpResult> GetAsync(Uri uri, CancellationToken ct) => throw new TaskCanceledException("timeout");
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct)
        {
            onCall?.Invoke();
            throw new OperationCanceledException(ct);
        }
    }

    private async Task<AddGamesService> ServiceWithArt(PS2Kit.Core.Net.IHttpSource art)
    {
        var titles = await TitleDatabase.LoadAsync(new FakeHttpSource().Respond(TitleDatabase.DefaultUrl, 200, Csv), Cache, default);
        var c = Path.Combine(_root, "c3");
        return new AddGamesService(titles, new ArtCatalog(art, c), new ArtInstaller(art, c), new GameCopier());
    }

    [Fact]
    public async Task Art_timeout_does_not_fail_an_already_copied_game()
    {
        var svc = await ServiceWithArt(new ThrowingExists());
        var g = (await svc.PrepareAsync([MakeIso(Ffx)], Target, false, default)).Single();

        var r = await svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType> { ArtType.COV }, NoProgress, CancellationToken.None);

        Assert.True(File.Exists(r.FinalPath));
        Assert.Equal([ArtType.COV], r.Art.Missing);
        Assert.Equal([ArtType.COV], r.Art.Failed);   // same report as offline
    }

    [Fact]
    public async Task User_cancellation_during_art_propagates()
    {
        using var cts = new CancellationTokenSource();
        var svc = await ServiceWithArt(new ThrowingExists(cts.Cancel));
        var g = (await svc.PrepareAsync([MakeIso(Ffx)], Target, false, default)).Single();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType> { ArtType.COV }, NoProgress, cts.Token));
    }

    [Fact]
    public async Task Add_with_empty_title_asks_for_a_name()
    {
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([MakeIso(Ffx)], Target, false, default)).Single();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.AddAsync(g with { Title = " ?: " }, Target, ArtPickMode.First, new HashSet<ArtType>(), NoProgress, default));
        Assert.Equal("Dê um nome ao jogo antes de copiar.", ex.Message);
    }

    [Fact]
    public async Task Editing_media_to_cd_puts_the_file_in_cd_folder()
    {
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([MakeIso(Ffx, Src, "SLUS_203.12.iso")], Target, false, default)).Single() with { Media = DiscMedia.CD };
        var r = await svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType>(), NoProgress, default);
        Assert.Equal(Path.Combine(Drive, "CD", "SLUS_203.12.Final Fantasy X.iso"), r.FinalPath);
    }

    [Fact]
    public async Task Invalid_path_becomes_a_problem_and_others_continue()
    {
        var iso = MakeIso(Ffx);
        var svc = await NewServiceAsync();
        var list = await svc.PrepareAsync(["bad\0path.iso", iso], Target, false, default);
        Assert.Equal(2, list.Count);
        Assert.Single(list, x => x.Problem is not null && x.Disc is null);
        Assert.Single(list, x => x.Problem is null);
    }

    [Fact]
    public async Task Add_with_no_disc_throws_with_the_pt_br_problem()
    {
        File.WriteAllBytes(Path.Combine(Src, "bad.iso"), new byte[5000]);
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([Path.Combine(Src, "bad.iso")], Target, false, default)).Single();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.AddAsync(g, Target, ArtPickMode.First, new HashSet<ArtType>(), NoProgress, default));
        Assert.Equal(g.Problem, ex.Message);
    }

    [Fact]
    public async Task Add_revalidates_with_edited_title()
    {
        var iso = MakeIso(Ffx);
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([iso], Target, false, default)).Single() with { Media = DiscMedia.DVD };
        Directory.CreateDirectory(Path.Combine(Drive, "DVD"));
        File.WriteAllBytes(Path.Combine(Drive, "DVD", "SLUS_203.12.Outro Nome.iso"), new byte[1]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.AddAsync(g with { Title = "Outro Nome" }, Target, ArtPickMode.First, new HashSet<ArtType>(), NoProgress, default));
    }

    [Fact]
    public async Task Prepare_accepts_zso()
    {
        var iso = MakeIso(Ffx);
        var zso = Path.Combine(Src, "jogo.zso");
        await GameSourceTests.MakeZso(iso, zso);

        var svc = await NewServiceAsync();
        var list = await svc.PrepareAsync([zso], Target, false, default);

        var g = Assert.Single(list);
        Assert.Null(g.Problem);
        Assert.Equal(SourceKind.Zso, g.Disc!.Source);
    }

    [Fact]
    public async Task A_cso_is_ready_to_add()
    {
        var cso = PS2Kit.Core.Tests.Cso.CsoAsGameTests.WriteCso(MakeIso(Ffx), Path.Combine(Src, "jogo.cso"));
        var svc = await NewServiceAsync();
        var g = Assert.Single(await svc.PrepareAsync([cso], Target, false, default));
        Assert.Null(g.Problem);
        Assert.Equal(SourceKind.Cso, g.Disc!.Source);
        Assert.Equal(Ffx, g.Disc.Code.Value);
    }

    [Fact]
    public async Task A_folder_lists_cso_files()
    {
        var dir = Path.Combine(_root, "only-cso");
        Directory.CreateDirectory(dir);
        PS2Kit.Core.Tests.Cso.CsoAsGameTests.WriteCso(MakeIso(Ffx), Path.Combine(dir, "a.cso"));
        var svc = await NewServiceAsync();
        var g = Assert.Single(await svc.PrepareAsync([dir], Target, false, default));
        Assert.EndsWith("a.cso", g.IsoPath);
        Assert.Null(g.Problem);
    }

    [Theory]
    [InlineData("jogo.chd")]
    [InlineData("jogo.NRG")]
    public async Task A_chd_or_nrg_says_to_convert_it(string fileName)
    {
        var file = Path.Combine(Src, fileName);
        File.WriteAllText(file, "x");
        var svc = await NewServiceAsync();
        var g = (await svc.PrepareAsync([file], Target, false, default)).Single();
        Assert.Equal("O PS2 Kit não lê .chd nem .nrg. Converta o arquivo para ISO e escolha a ISO.", g.Problem);
    }

    private string IsoBytesZip(string dir, string name, params (string Entry, byte[] Data)[] entries) =>
        PS2Kit.Core.Tests.Packages.TestPackages.Zip(dir, name, System.IO.Compression.CompressionLevel.Fastest, entries);

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public async Task A_package_with_one_game_is_ready_to_add(string format)
    {
        var iso = File.ReadAllBytes(MakeIso(Ffx));
        var pkg = format == "zip" ? IsoBytesZip(Src, "jogo.zip", ("pasta/jogo.iso", iso))
            : PS2Kit.Core.Tests.Packages.TestPackages.SevenZip(Src, "jogo.7z", ("pasta/jogo.iso", iso));
        var svc = await NewServiceAsync();
        var g = Assert.Single(await svc.PrepareAsync([pkg], Target, false, default));
        Assert.Null(g.Problem);
        Assert.Equal(SourceKind.Package, g.Disc!.Source);
        Assert.Equal(iso.Length, g.Disc.SizeBytes);
        Assert.Equal(pkg, g.IsoPath);
    }

    [Fact]
    public async Task A_folder_skips_packages_without_a_ps2_game()
    {
        var dir = Path.Combine(_root, "pacotes");
        Directory.CreateDirectory(dir);
        IsoBytesZip(dir, "sem-iso.zip", ("leia-me.txt", "oi"u8.ToArray()));
        IsoBytesZip(dir, "ps1.zip", ("jogo.cue", "FILE"u8.ToArray()), ("jogo.bin", new byte[2352]));
        var ps1Cnf = Encoding.ASCII.GetBytes("BOOT = cdrom:\\SLUS_000.01;1\r\n");
        var ps1 = File.ReadAllBytes(new TestIsoBuilder().AddRootFile("SYSTEM.CNF", ps1Cnf).Build(Path.Combine(_root, "ps1iso")));
        IsoBytesZip(dir, "ps1-iso.zip", ("ps1.iso", ps1));
        IsoBytesZip(dir, "bom.zip", ("jogo.iso", File.ReadAllBytes(MakeIso(Ffx))));
        File.WriteAllText(Path.Combine(dir, "solto.cue"), "FILE \"nada.bin\" BINARY"); // a loose file is not a package: not counted

        var svc = await NewServiceAsync();
        var result = await svc.PrepareAsync([dir], Target, false, default);
        var g = Assert.Single(result);
        Assert.EndsWith("bom.zip", g.IsoPath);
        Assert.Null(g.Problem);
        Assert.Equal(3, result.SkippedPackages);
    }

    [Fact]
    public async Task A_folder_skips_packages_whose_iso_is_not_of_a_disc()
    {
        // A .zip of another console: the ".iso" is not ISO9660, or its size is not of a disc. No line of its own.
        var dir = Path.Combine(_root, "outro-videogame");
        Directory.CreateDirectory(dir);
        var noise = new byte[64 * 2048];
        new Random(3).NextBytes(noise);
        IsoBytesZip(dir, "nao-iso9660.zip", ("jogo.iso", noise));
        IsoBytesZip(dir, "tamanho-torto.zip", ("jogo.iso", new byte[3000]));
        IsoBytesZip(dir, "bom.zip", ("jogo.iso", File.ReadAllBytes(MakeIso(Ffx))));

        var svc = await NewServiceAsync();
        var result = await svc.PrepareAsync([dir], Target, false, default);
        var g = Assert.Single(result);
        Assert.EndsWith("bom.zip", g.IsoPath);
        Assert.Equal(2, result.SkippedPackages);
    }

    [Fact]
    public async Task A_folder_still_shows_a_damaged_package()
    {
        var dir = Path.Combine(_root, "danificado");
        Directory.CreateDirectory(dir);
        var full = IsoBytesZip(_root, "inteiro.zip", ("jogo.iso", File.ReadAllBytes(MakeIso(Ffx))));
        var bytes = File.ReadAllBytes(full);
        File.WriteAllBytes(Path.Combine(dir, "metade.zip"), bytes[..(bytes.Length / 2)]);

        var svc = await NewServiceAsync();
        var result = await svc.PrepareAsync([dir], Target, false, default);
        var g = Assert.Single(result);
        Assert.Equal(PackageException.TextOf(PackageProblem.Damaged), g.Problem);
        Assert.Equal(0, result.SkippedPackages); // it has its own line
    }

    [Fact]
    public async Task A_package_of_another_console_picked_by_hand_still_explains()
    {
        var noise = new byte[64 * 2048];
        new Random(4).NextBytes(noise);
        var pkg = IsoBytesZip(Src, "nao-iso9660.zip", ("jogo.iso", noise));
        var svc = await NewServiceAsync();
        Assert.NotNull(Assert.Single(await svc.PrepareAsync([pkg], Target, false, default)).Problem);
    }

    [Fact]
    public async Task A_folder_shows_a_package_with_two_isos()
    {
        var dir = Path.Combine(_root, "dois");
        Directory.CreateDirectory(dir);
        IsoBytesZip(dir, "dois.zip", ("a.iso", new byte[4096]), ("b.iso", new byte[4096]));
        var svc = await NewServiceAsync();
        var g = Assert.Single(await svc.PrepareAsync([dir], Target, false, default));
        Assert.Equal("Este pacote tem 2 ISOs, e o PS2 Kit só lê pacote com uma. Extraia o pacote numa pasta e escolha a pasta.", g.Problem);
    }

    [Fact]
    public async Task A_package_picked_by_hand_always_shows_its_problem()
    {
        var pkg = IsoBytesZip(Src, "sem-iso.zip", ("leia-me.txt", "oi"u8.ToArray()));
        var svc = await NewServiceAsync();
        var result = await svc.PrepareAsync([pkg], Target, false, default);
        var g = Assert.Single(result);
        Assert.Equal("Este pacote não tem nenhuma ISO dentro. Confira se é o arquivo certo.", g.Problem);
        Assert.Equal(0, result.SkippedPackages);
    }

    [Fact]
    public async Task A_folder_counts_a_ps2_game_kept_in_another_format_inside_a_package()
    {
        // A real PS2 game as .zso inside a .zip, and an ISO without BOOT2: both left out quietly, and counted.
        var dir = Path.Combine(_root, "escondidos");
        Directory.CreateDirectory(dir);
        IsoBytesZip(dir, "zso.zip", ("jogo.zso", new byte[4096]));
        var noBoot = File.ReadAllBytes(new TestIsoBuilder().AddRootFile("SYSTEM.CNF", "VER = 1.00\r\n"u8.ToArray())
            .Build(Path.Combine(_root, "sem-boot")));
        IsoBytesZip(dir, "sem-boot2.zip", ("jogo.iso", noBoot));

        var svc = await NewServiceAsync();
        var result = await svc.PrepareAsync([dir], Target, false, default);
        Assert.Empty(result);
        Assert.Equal(2, result.SkippedPackages);
    }

    [Fact]
    public async Task Prepare_folder_finds_zso()
    {
        var iso = MakeIso(Ffx);
        var dir = Path.Combine(_root, "only-zso");
        await GameSourceTests.MakeZso(iso, Path.Combine(dir, "a.zso"));

        var svc = await NewServiceAsync();
        var list = await svc.PrepareAsync([dir], Target, false, default);

        var g = Assert.Single(list);
        Assert.EndsWith("a.zso", g.IsoPath);
        Assert.Null(g.Problem);
    }
}
