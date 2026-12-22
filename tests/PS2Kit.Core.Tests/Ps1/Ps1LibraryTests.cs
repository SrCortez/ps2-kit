using System.IO.Compression;
using System.Text;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1LibraryTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-ps1lib-" + Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_tmp, "ps1");
    private string IndexFile => Path.Combine(_tmp, "dados", "acervo-ps1.json");
    private readonly List<string> _codeReads = [];

    public Ps1LibraryTests() => Directory.CreateDirectory(Folder);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private GameCode? FakeCode(string path)
    {
        _codeReads.Add(path);
        return new GameCode("SLUS_007.94");
    }

    private Task<IReadOnlyList<Ps1Game>> Load() =>
        new Ps1Library(IndexFile, FakeCode).LoadAsync(Folder, null, CancellationToken.None);

    private static string CueText(params string[] bins)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < bins.Length; i++)
        {
            sb.Append($"FILE \"{bins[i]}\" BINARY\r\n");
            sb.Append($"  TRACK {i + 1:00} {(i == 0 ? "MODE2/2352" : "AUDIO")}\r\n");
            sb.Append("    INDEX 01 00:00:00\r\n");
        }
        return sb.ToString();
    }

    private string Bin(string name, int sectors)
    {
        var path = Path.Combine(Folder, name);
        File.WriteAllBytes(path, new byte[VcdHeader.SectorSize * sectors]);
        return path;
    }

    private string Cue(string name, params string[] bins)
    {
        var path = Path.Combine(Folder, name);
        File.WriteAllText(path, CueText(bins));
        return path;
    }

    /// <summary>A .cue and one .bin of <paramref name="sectors"/> sectors, named after <paramref name="baseName"/>.</summary>
    private string CueGame(string baseName, int sectors = 10)
    {
        Bin(baseName + ".bin", sectors);
        return Cue(baseName + ".cue", baseName + ".bin");
    }

    private string Zip(string name, Action<ZipArchive> fill)
    {
        var path = Path.Combine(Folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        fill(zip);
        return path;
    }

    private static void Entry(ZipArchive zip, string name, byte[] data)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(data);
    }

    [Fact]
    public async Task CueWithBinsIsOneGame()
    {
        Bin("Road Rash 3D (USA) (Track 1).bin", 10);
        Bin("Road Rash 3D (USA) (Track 2).bin", 5);
        var cue = Cue("Road Rash 3D (USA).cue", "Road Rash 3D (USA) (Track 1).bin", "Road Rash 3D (USA) (Track 2).bin");

        var games = await Load();

        var g = Assert.Single(games);
        Assert.Null(g.Problem);
        Assert.Equal(cue, g.Key);
        Assert.Equal("Road Rash 3D (USA)", g.Name);
        Assert.Equal("Road Rash 3D", g.OplTitle);
        Assert.Equal(VcdHeader.Size + 15L * VcdHeader.SectorSize, g.SizeBytes);
        Assert.Equal("SLUS_007.94", g.Code!.Value.Value);
        Assert.Equal(Path.Combine(Folder, "Road Rash 3D (USA) (Track 1).bin"), Assert.Single(_codeReads));
        var d = Assert.Single(g.Discs);
        Assert.Equal((1, Ps1SourceKind.Cue, cue), (d.Number, d.Kind, d.Path));
        Assert.False(g.MultiDisc);
    }

    [Fact]
    public async Task MultiDiscGroupedInOrder()
    {
        var d2 = CueGame("Final Fantasy VIII (USA) (Disc 2)");
        var d1 = CueGame("Final Fantasy VIII (USA) (Disc 1)");

        var g = Assert.Single(await Load());

        Assert.Null(g.Problem);
        Assert.True(g.MultiDisc);
        Assert.Equal("Final Fantasy VIII (USA)", g.Name);
        Assert.Equal(d1, g.Key);
        Assert.Equal([d1, d2], g.Discs.Select(x => x.Path));
        Assert.Equal([1, 2], g.Discs.Select(x => x.Number));
        Assert.Equal(2 * (VcdHeader.Size + 10L * VcdHeader.SectorSize), g.SizeBytes);
    }

    [Fact]
    public async Task MixedFormatsFormOneGame()
    {
        var zip = Zip("Final Fantasy IX (USA) (Disc 1).zip", z =>
        {
            Entry(z, "FF9 D1.cue", Encoding.ASCII.GetBytes(CueText("FF9 D1.bin")));
            Entry(z, "FF9 D1.bin", new byte[VcdHeader.SectorSize * 7]);
        });
        var cue = CueGame("Final Fantasy IX (USA) (Disc 2)", 3);

        var g = Assert.Single(await Load());

        Assert.Null(g.Problem);
        Assert.Equal(zip, g.Key);
        Assert.Equal([Ps1SourceKind.Zip, Ps1SourceKind.Cue], g.Discs.Select(d => d.Kind));
        Assert.Equal(VcdHeader.Size + 7L * VcdHeader.SectorSize, g.Discs[0].VcdBytes);
        Assert.Equal(VcdHeader.Size + 3L * VcdHeader.SectorSize, g.Discs[1].VcdBytes);
        Assert.Null(g.Code); // read later, while writing
        Assert.Empty(_codeReads);
        Assert.Equal(cue, g.Discs[1].Path);
    }

    [Fact]
    public async Task GapInDiscsIsProblem()
    {
        CueGame("Metal Gear Solid (USA) (Disc 1)");
        CueGame("Metal Gear Solid (USA) (Disc 3)");

        var g = Assert.Single(await Load());

        Assert.Contains("disco 2", g.Problem);
    }

    [Fact]
    public async Task MissingBinIsProblem()
    {
        Cue("Tekken 3 (USA).cue", "Tekken 3 (USA).bin");

        var g = Assert.Single(await Load());

        Assert.Equal("Tekken 3 (USA)", g.Name);
        Assert.Contains("Tekken 3 (USA).bin", g.Problem);
    }

    [Fact]
    public async Task BinWithoutCueIsProblem()
    {
        var bin = Bin("Crash Bandicoot (USA).bin", 4);

        var g = Assert.Single(await Load());

        Assert.Equal(bin, g.Key);
        Assert.Equal("Falta o arquivo .cue deste jogo. Coloque o .cue junto do .bin.", g.Problem);
    }

    private Task<IReadOnlyList<Ps1Game>> Load(string language) =>
        new Ps1Library(IndexFile, FakeCode) { Language = () => language }.LoadAsync(Folder, null, CancellationToken.None);

    [Fact]
    public async Task After_the_language_changes_only_the_files_with_a_problem_are_read_again()
    {
        Bin("Spyro.bin", 4);
        Cue("Spyro.cue", "Spyro.bin");
        File.WriteAllText(Path.Combine(Folder, "lixo.zip"), "isto não é um zip");
        var first = await Load("pt");
        var problem = first.Single(g => g.Key.EndsWith(".zip")).Problem!;
        var saved = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(IndexFile))!;
        foreach (var f in saved["Files"]!.AsArray())
            if (f!["Problem"] is not null) f["Problem"] = "TEXTO ANTIGO";
        File.WriteAllText(IndexFile, saved.ToJsonString());
        var reads = _codeReads.Count;

        Assert.Equal("TEXTO ANTIGO", (await Load("pt")).Single(g => g.Key.EndsWith(".zip")).Problem);   // same language: from the index
        var again = await Load("en");

        Assert.Equal(problem, again.Single(g => g.Key.EndsWith(".zip")).Problem);   // read again
        Assert.Equal(reads, _codeReads.Count);                                     // the good game was not
    }

    [Fact]
    public async Task BinUsedByCueNotListed()
    {
        Bin("Spyro (Track 1).bin", 4);
        Bin("Spyro (Track 2).bin", 4);
        Cue("Spyro.cue", "Spyro (Track 1).bin", "spyro (track 2).BIN");

        var g = Assert.Single(await Load());

        Assert.Null(g.Problem);
    }

    [Fact]
    public async Task ZipWithoutCueIsProblem()
    {
        Zip("Coisas.zip", z => Entry(z, "leia.txt", Encoding.ASCII.GetBytes("oi")));

        var g = Assert.Single(await Load());

        Assert.Equal("Este .zip não tem um jogo de PS1 em .cue/.bin.", g.Problem);
    }

    [Fact]
    public async Task SevenZipIsExplained()
    {
        File.WriteAllBytes(Path.Combine(Folder, "Jogo.7z"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(Folder, "Outro.chd"), [1, 2, 3]);

        var games = await Load();

        Assert.Equal(2, games.Count);
        Assert.Equal("Este formato ainda não é aceito. Extraia o arquivo e deixe o .cue e os .bin na pasta.",
            games.Single(g => g.Key.EndsWith(".7z")).Problem);
        Assert.False(string.IsNullOrEmpty(games.Single(g => g.Key.EndsWith(".chd")).Problem));
    }

    [Fact]
    public async Task VcdAcceptedWhenHeaderValid()
    {
        var header = VcdHeader.Build(CueParser.Parse(CueText("a.bin")), [VcdHeader.SectorSize * 6L]);
        var good = Path.Combine(Folder, "Bom (USA).VCD");
        using (var fs = File.Create(good))
        {
            fs.Write(header);
            fs.Write(new byte[VcdHeader.SectorSize * 6]);
        }
        var bad = Path.Combine(Folder, "Ruim.vcd");
        File.WriteAllBytes(bad, new byte[VcdHeader.Size + VcdHeader.SectorSize]);

        var games = await Load();

        var g = games.Single(x => x.Key == good);
        Assert.Null(g.Problem);
        Assert.Equal("Bom (USA)", g.Name);
        Assert.Equal(Ps1SourceKind.Vcd, g.Discs[0].Kind);
        Assert.Equal(VcdHeader.Size + 6L * VcdHeader.SectorSize, g.SizeBytes);
        Assert.Equal([good], _codeReads);
        Assert.NotNull(games.Single(x => x.Key == bad).Problem);
    }

    [Fact]
    public async Task CacheReusedWhenUnchanged()
    {
        CueGame("Road Rash 3D (USA)");

        var first = await Load();
        var second = await Load();

        Assert.Single(_codeReads);
        Assert.Equal("SLUS_007.94", Assert.Single(second).Code!.Value.Value);
        Assert.Equal(first[0].SizeBytes, second[0].SizeBytes);
        Assert.True(File.Exists(IndexFile));
    }

    [Fact]
    public async Task MoreThanFourDiscsIsProblem()
    {
        for (var n = 1; n <= 5; n++) CueGame($"Jogo Longo (Disc {n})", 1);

        var g = Assert.Single(await Load());

        Assert.Equal(5, g.Discs.Count);
        Assert.Contains("4 discos", g.Problem);
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("[{\"Kind\":0}]")]
    public async Task IndexWithAnEmptyEntryIsReadAgainInsteadOfBreaking(string files)
    {
        CueGame("Jogo (USA)");
        Directory.CreateDirectory(Path.GetDirectoryName(IndexFile)!);
        File.WriteAllText(IndexFile, $"{{\"Version\":2,\"Folder\":{System.Text.Json.JsonSerializer.Serialize(Folder)},\"Files\":{files}}}");

        Assert.Single(await Load());
    }

    [Fact]
    public async Task Wrong_bin_name_is_listed_with_a_note()
    {
        var bin = Bin("Jogo (USA).bin", 6);
        var cue = Cue("Jogo (USA).cue", "C:\\rips\\jogo-renomeado.bin");

        var g = Assert.Single(await Load());   // the .bin is part of the game, not a row "missing .cue"

        Assert.Null(g.Problem);
        Assert.Equal(cue, g.Key);
        Assert.Equal(CueFiles.NoteFor(["Jogo (USA).bin"]), g.Note);
        Assert.Equal(VcdHeader.Size + 6L * VcdHeader.SectorSize, g.SizeBytes);
        Assert.Equal([bin], _codeReads);
    }

    [Fact]
    public async Task Right_names_have_no_note()
    {
        CueGame("Jogo (USA)");
        Assert.Null(Assert.Single(await Load()).Note);
    }

    [Fact]
    public async Task In_doubt_is_a_problem()
    {
        Bin("a.bin", 3);
        Bin("b.bin", 3);
        var cue = Cue("Jogo.cue", "x.bin");

        var games = await Load();

        var g = games.Single(x => x.Key == cue);
        Assert.Equal(CueFiles.UnsureText("x.bin", "Jogo", 1), g.Problem);
        Assert.Null(g.Note);
    }

    [Fact]
    public async Task Wrong_name_inside_a_zip_works()
    {
        Zip("Jogo (USA).zip", z =>
        {
            Entry(z, "Jogo (USA).cue", Encoding.ASCII.GetBytes(CueText("renomeado.bin")));
            Entry(z, "Jogo (USA).bin", new byte[VcdHeader.SectorSize * 7]);
        });

        var g = Assert.Single(await Load());

        Assert.Null(g.Problem);
        Assert.Equal(CueFiles.NoteFor(["Jogo (USA).bin"], inZip: true), g.Note);
        Assert.Equal(VcdHeader.Size + 7L * VcdHeader.SectorSize, g.SizeBytes);
    }

    [Fact]
    public async Task Zip_in_doubt_is_a_problem()
    {
        Zip("Jogo (USA).zip", z =>
        {
            Entry(z, "Jogo (USA).cue", Encoding.ASCII.GetBytes(CueText("renomeado.bin")));
            Entry(z, "a.bin", new byte[VcdHeader.SectorSize * 7]);
            Entry(z, "b.bin", new byte[VcdHeader.SectorSize * 7]);
        });

        Assert.Equal(CueFiles.UnsureText("renomeado.bin", "Jogo (USA)", 1), Assert.Single(await Load()).Problem);
    }

    [Fact]
    public async Task Zip_guesses_its_only_image_only_without_another_sheet()
    {
        Zip("Jogo (USA).zip", z =>
        {
            Entry(z, "Jogo (USA).cue", Encoding.ASCII.GetBytes(CueText("renomeado.bin")));
            Entry(z, "imagem.bin", new byte[VcdHeader.SectorSize * 7]);
        });
        Zip("Outro (USA).zip", z =>
        {
            Entry(z, "Outro (USA).cue", Encoding.ASCII.GetBytes(CueText("renomeado.bin")));
            Entry(z, "Outro (USA).ccd", Encoding.ASCII.GetBytes(CcdParserTests.TwoTracks));
            Entry(z, "imagem.bin", new byte[VcdHeader.SectorSize * 7]);
        });

        var games = await Load();

        var one = games.Single(g => g.Key.EndsWith("Jogo (USA).zip"));
        Assert.Null(one.Problem);
        Assert.Equal(CueFiles.NoteFor(["imagem.bin"], inZip: true), one.Note);
        Assert.Equal(CueFiles.UnsureText("renomeado.bin", "Outro (USA)", 1), games.Single(g => g.Key.EndsWith("Outro (USA).zip")).Problem);
    }

    [Fact]
    public async Task Zip_with_the_same_name_in_two_folders_is_in_doubt()
    {
        Zip("Jogo (USA).zip", z =>
        {
            Entry(z, "Jogo (USA).cue", Encoding.ASCII.GetBytes(CueText("C:/rips/Jogo.bin")));
            Entry(z, "a/Jogo.bin", new byte[VcdHeader.SectorSize * 7]);
            Entry(z, "b/Jogo.bin", new byte[VcdHeader.SectorSize * 9]);
        });

        Assert.Equal(CueFiles.UnsureText("Jogo.bin", "Jogo (USA)", 1), Assert.Single(await Load()).Problem);
    }

    [Fact]
    public async Task Old_index_is_read_again()
    {
        var zip = Zip("Jogo (USA).zip", z =>
        {
            Entry(z, "Jogo (USA).cue", Encoding.ASCII.GetBytes(CueText("renomeado.bin")));
            Entry(z, "Jogo (USA).bin", new byte[VcdHeader.SectorSize * 7]);
        });
        var fi = new FileInfo(zip);
        var entry = new Dictionary<string, object?>
        {
            ["Path"] = zip, ["Kind"] = 1, ["Size"] = fi.Length, ["ModifiedUtc"] = fi.LastWriteTimeUtc, ["VcdBytes"] = 0,
            ["CodeFile"] = null, ["CodeRead"] = false, ["Code"] = null, ["Problem"] = "Este .zip não tem um jogo de PS1 em .cue/.bin.",
            ["Bins"] = null,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(IndexFile)!);
        File.WriteAllText(IndexFile, System.Text.Json.JsonSerializer.Serialize(new { Version = 1, Folder, Files = new[] { entry } }));

        var g = Assert.Single(await Load());

        Assert.Null(g.Problem);
        Assert.Equal(CueFiles.NoteFor(["Jogo (USA).bin"], inZip: true), g.Note);
    }

    [Fact]
    public async Task Note_survives_the_index()
    {
        Bin("Jogo (USA).bin", 6);
        Cue("Jogo (USA).cue", "jogo-renomeado.bin");
        Zip("Outro (USA).zip", z =>
        {
            Entry(z, "Outro (USA).cue", Encoding.ASCII.GetBytes(CueText("renomeado.bin")));
            Entry(z, "Outro (USA).bin", new byte[VcdHeader.SectorSize * 7]);
        });

        await Load();
        IReadOnlyList<Ps1Game> second;
        // The zip is locked: read again it would be "in use"; the note can only come from the index.
        using (new FileStream(Path.Combine(Folder, "Outro (USA).zip"), FileMode.Open, FileAccess.Read, FileShare.None))
            second = await Load();

        Assert.Equal(2, second.Count);
        Assert.Equal(CueFiles.NoteFor(["Jogo (USA).bin"]), second.Single(g => g.Key.EndsWith(".cue")).Note);
        var zip = second.Single(g => g.Key.EndsWith(".zip"));
        Assert.Null(zip.Problem);
        Assert.Equal(CueFiles.NoteFor(["Outro (USA).bin"], inZip: true), zip.Note);
    }

    [Fact]
    public async Task A_corrected_cue_follows_a_bin_that_arrives_with_the_right_name()
    {
        Bin("Jogo (USA).bin", 6);
        Cue("Jogo (USA).cue", "certo.bin");
        Assert.Equal(CueFiles.NoteFor(["Jogo (USA).bin"]), Assert.Single(await Load()).Note);

        Bin("certo.bin", 4);
        var g = (await Load()).Single(x => x.Key.EndsWith(".cue"));

        Assert.Null(g.Note);
        Assert.Equal(VcdHeader.Size + 4L * VcdHeader.SectorSize, g.SizeBytes);
    }

    private string Ccd(string name, string text = CcdParserTests.TwoTracks)
    {
        var path = Path.Combine(Folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task Ccd_and_img_are_one_game()
    {
        var ccd = Ccd("Jogo (USA).ccd");
        var img = Bin("Jogo (USA).img", 20);
        File.WriteAllBytes(Path.Combine(Folder, "Jogo (USA).sub"), new byte[96 * 20]);

        var g = Assert.Single(await Load());

        Assert.Null(g.Problem);
        Assert.Null(g.Note);
        Assert.Equal(ccd, g.Key);
        Assert.Equal(Ps1SourceKind.Cue, Assert.Single(g.Discs).Kind);
        Assert.Equal(VcdHeader.Size + 20L * VcdHeader.SectorSize, g.SizeBytes);
        Assert.Equal([img], _codeReads);
    }

    [Fact]
    public async Task Ccd_with_the_only_img_of_another_name_is_a_problem()
    {
        var ccd = Ccd("Jogo (USA).ccd");
        Bin("imagem.img", 20);

        var games = await Load();

        Assert.Equal(CcdParser.MissingImgText, games.Single(g => g.Key == ccd).Problem);
    }

    [Fact]
    public async Task An_img_never_serves_a_ccd_and_a_leftover_cue()
    {
        var ccd = Ccd("Spyro.ccd");
        var img = Bin("Spyro.img", 20);
        var crash = Cue("Crash.cue", "Crash.bin");

        var games = await Load();

        Assert.Equal(2, games.Count);
        Assert.Null(games.Single(g => g.Key == ccd).Problem);
        Assert.Equal(CueFiles.UnsureText("Crash.bin", "Crash", 1), games.Single(g => g.Key == crash).Problem);
        Assert.Equal([img], _codeReads);
    }

    [Fact]
    public async Task Cue_ccd_and_img_of_one_name_are_one_row()
    {
        Ccd("Jogo.ccd");
        Bin("Jogo.img", 20);
        var cue = Cue("Jogo.cue", "Jogo.bin");

        var g = Assert.Single(await Load());   // the .img is the .ccd's, not a lone file asking for itself

        Assert.Equal(cue, g.Key);
        Assert.Null(g.Problem);
        Assert.Equal(CueFiles.NoteFor(["Jogo.img"]), g.Note);
    }

    [Fact]
    public async Task Cue_ccd_img_and_bin_of_one_name_are_one_row()
    {
        Ccd("Jogo.ccd");
        Bin("Jogo.img", 20);
        var bin = Bin("Jogo.bin", 20);
        var cue = Cue("Jogo.cue", "Jogo.bin");

        var g = Assert.Single(await Load());

        Assert.Equal(cue, g.Key);
        Assert.Null(g.Problem);
        Assert.Null(g.Note);
        Assert.Equal([bin], _codeReads);
    }

    [Fact]
    public async Task A_bin_named_by_two_sheets_is_not_taken_by_the_corrected_one()
    {
        var bin = Bin("Spyro.bin", 20);
        var spyro = Cue("Spyro.cue", "Spyro.bin");
        var crash = Cue("Crash.cue", "C:\\rips\\Spyro.bin");

        var games = await Load();

        Assert.Null(games.Single(g => g.Key == spyro).Problem);
        Assert.Equal(CueFiles.SharedText("Spyro.bin"), games.Single(g => g.Key == crash).Problem);
        Assert.Equal([bin], _codeReads);
    }

    [Fact]
    public async Task Ccd_without_img_is_a_problem()
    {
        Ccd("Jogo (USA).ccd");

        Assert.Equal("Falta o arquivo .img deste jogo. Deixe o .img junto do .ccd, com o mesmo nome.", Assert.Single(await Load()).Problem);
    }

    [Fact]
    public async Task Ccd_without_tracks_is_a_problem_and_keeps_its_img()
    {
        Ccd("Jogo (USA).ccd", "[CloneCD]\nVersion=3\n");
        Bin("Jogo (USA).img", 20);

        Assert.Equal(CcdParser.NoTracksText, Assert.Single(await Load()).Problem);
    }

    [Fact]
    public async Task A_cue_with_the_same_name_wins_and_the_ccd_is_not_listed()
    {
        Ccd("Jogo (USA).ccd");
        Bin("Jogo (USA).img", 20);
        var cue = Cue("Jogo (USA).cue", "Jogo (USA).img");

        var g = Assert.Single(await Load());

        Assert.Equal(cue, g.Key);
        Assert.Null(g.Problem);
    }

    [Fact]
    public async Task A_lone_img_says_what_is_missing()
    {
        var img = Bin("Jogo (USA).img", 4);
        var iso = Path.Combine(Folder, "Outro (USA).iso");
        File.WriteAllBytes(iso, new byte[2048 * 4]);

        var games = await Load();

        Assert.Equal("Para usar um .img de PS1, deixe junto o .ccd ou o .cue com o mesmo nome.", games.Single(g => g.Key == img).Problem);
        Assert.Equal("Imagens .iso de PS1 ainda não são aceitas. Converta o jogo para .cue e .bin e deixe os arquivos na pasta.",
            games.Single(g => g.Key == iso).Problem);
    }

    [Fact]
    public async Task A_cue_too_big_is_a_problem_and_keeps_its_bin()
    {
        var bin = Bin("Jogo.bin", 4);
        var cue = Path.Combine(Folder, "Jogo.cue");
        File.WriteAllBytes(cue, new byte[CueFiles.MaxSheetBytes + 1]);
        Zip("Outro.zip", z =>
        {
            Entry(z, "Outro.cue", new byte[CueFiles.MaxSheetBytes + 1]);
            Entry(z, "Outro.bin", new byte[VcdHeader.SectorSize * 4]);
        });

        var games = await Load();

        Assert.Equal(2, games.Count);   // the .bin is not a row "missing .cue"
        Assert.StartsWith("O .cue deste jogo é grande demais", games.Single(g => g.Key == cue).Problem);
        Assert.StartsWith("O .cue deste jogo é grande demais", games.Single(g => g.Key.EndsWith(".zip")).Problem);
        Assert.DoesNotContain(games, g => g.Key == bin);
    }

    [Fact]
    public async Task MissingFolderThrows() =>
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            new Ps1Library(IndexFile, FakeCode).LoadAsync(Path.Combine(_tmp, "nada"), null, CancellationToken.None));
}
