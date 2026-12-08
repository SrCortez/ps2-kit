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
        File.WriteAllText(IndexFile, $"{{\"Version\":1,\"Folder\":{System.Text.Json.JsonSerializer.Serialize(Folder)},\"Files\":{files}}}");

        Assert.Single(await Load());
    }

    [Fact]
    public async Task MissingFolderThrows() =>
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            new Ps1Library(IndexFile, FakeCode).LoadAsync(Path.Combine(_tmp, "nada"), null, CancellationToken.None));
}
