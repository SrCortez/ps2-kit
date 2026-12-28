using System.IO.Compression;
using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1InstallerTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-ps1inst-" + Guid.NewGuid().ToString("N"));
    private string Src => Path.Combine(_tmp, "src");
    private string Root => Path.Combine(_tmp, "drive");
    private string Pops => Path.Combine(Root, "POPS");
    private readonly Ps1AssetSet _assets;
    private static readonly GameCode Code = new("SLUS_007.94");

    public Ps1InstallerTests()
    {
        Directory.CreateDirectory(Src);
        Directory.CreateDirectory(Root);
        var dir = Path.Combine(_tmp, "dados");
        Directory.CreateDirectory(dir);
        string Asset(string name)
        {
            var p = Path.Combine(dir, name);
            File.WriteAllText(p, "conteudo de " + name);
            return p;
        }
        _assets = new Ps1AssetSet(Asset("POPSTARTER.ELF"), Asset("POPS_IOX.PAK"), Asset("usbd.irx"), Asset("usbhdfsd.irx"));
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { /* best effort */ } }

    private sealed class SyncProgress(Action<CopyProgress> a) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) => a(value);
    }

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

    /// <summary>BIN bytes: whole sectors, each filled with its own byte so the order can be checked.</summary>
    private static byte[] BinBytes(int sectors, byte seed)
    {
        var b = new byte[VcdHeader.SectorSize * sectors];
        for (var i = 0; i < b.Length; i++) b[i] = (byte)(seed + i / VcdHeader.SectorSize);
        return b;
    }

    /// <summary>A .cue with one BIN per entry of <paramref name="sectors"/>; returns the disc and the bytes the VCD must have.</summary>
    private (Ps1Disc Disc, byte[] Vcd) CueDisc(string baseName, int number, params int[] sectors)
    {
        var names = sectors.Select((_, i) => sectors.Length == 1 ? baseName + ".bin" : $"{baseName} (Track {i + 1}).bin").ToArray();
        var bins = sectors.Select((s, i) => BinBytes(s, (byte)(0x10 * (i + 1)))).ToList();
        for (var i = 0; i < names.Length; i++) File.WriteAllBytes(Path.Combine(Src, names[i]), bins[i]);
        var cuePath = Path.Combine(Src, baseName + ".cue");
        var text = CueText(names);
        File.WriteAllText(cuePath, text);
        var header = VcdHeader.Build(CueParser.Parse(text), bins.Select(b => (long)b.Length).ToList());
        var vcd = header.Concat(bins.SelectMany(b => b)).ToArray();
        return (new Ps1Disc(number, Ps1SourceKind.Cue, cuePath, vcd.Length, DateTime.UtcNow), vcd);
    }

    private static Ps1Game Game(string name, GameCode? code, params Ps1Disc[] discs) =>
        new(discs[0].Path, name, Ps1Names.OplTitle(name), discs, code, null);

    private Task<Ps1Written> Install(Ps1Game g, Func<string, int>? countExtents = null, IProgress<CopyProgress>? progress = null) =>
        Ps1Installer.InstallAsync(g, Root, _assets, countExtents ?? (_ => 1), progress, CancellationToken.None);

    [Fact]
    public async Task SingleDiscLayout()
    {
        var (disc, vcd) = CueDisc("Game (USA)", 1, 10, 3);
        var reports = new List<CopyProgress>();
        var r = await Install(Game("Game (USA)", Code, disc), progress: new SyncProgress(reports.Add));

        var vcdPath = Path.Combine(Pops, "Game (USA).VCD");
        var written = File.ReadAllBytes(vcdPath);
        Assert.Equal(vcd.Length, written.Length);
        Assert.Equal(vcd[..VcdHeader.Size], written[..VcdHeader.Size]);
        Assert.Equal(vcd, written);
        Assert.False(File.Exists(vcdPath + ".part"));

        Assert.Equal(BlankVmc.Create(), File.ReadAllBytes(Path.Combine(Pops, "Game (USA)", "SLOT0.VMC")));
        Assert.Equal(BlankVmc.Create(), File.ReadAllBytes(Path.Combine(Pops, "Game (USA)", "SLOT1.VMC")));
        Assert.False(File.Exists(Path.Combine(Pops, "Game (USA)", "DISCS.TXT")));
        Assert.False(File.Exists(Path.Combine(Pops, "Game (USA)", "VMCDIR.TXT")));

        var apps = Path.Combine(Root, "APPS", "Game");
        Assert.Equal(File.ReadAllBytes(_assets.PopStarter), File.ReadAllBytes(Path.Combine(apps, "XX.Game (USA).ELF")));
        Assert.Equal(Encoding.UTF8.GetBytes("title=Game\nboot=XX.Game (USA).ELF\n"), File.ReadAllBytes(Path.Combine(apps, "title.cfg")));

        Assert.Equal(new Ps1Written("XX.Game (USA).ELF", apps, Code, false), r);
        Assert.NotEmpty(reports);
        // First the conversion, then the read-back of the VCD from the drive.
        var converting = reports.Where(p => p.Stage == "Convertendo o jogo").ToList();
        Assert.NotEmpty(converting);
        Assert.All(reports.Except(converting), p => Assert.Equal("Conferindo o que foi gravado", p.Stage));
        Assert.All(reports, p => Assert.Equal(vcd.Length, p.BytesTotal));
        Assert.Equal(vcd.Length, converting[^1].BytesDone);
        Assert.Equal("Conferindo o que foi gravado", reports[^1].Stage);
        Assert.Equal(vcd.Length, reports[^1].BytesDone);
    }

    [Fact]
    public async Task TitleCfgKeepsAccentsWithoutBom()
    {
        var (disc, _) = CueDisc("Pelé (Brazil)", 1, 2);
        var r = await Install(Game("Pelé (Brazil)", Code, disc));
        Assert.Equal("XX.Pele (Brazil).ELF", r.ElfName);
        var cfg = File.ReadAllBytes(Path.Combine(Root, "APPS", "Pele", "title.cfg"));
        Assert.Equal(new UTF8Encoding(false).GetBytes("title=Pelé\nboot=XX.Pele (Brazil).ELF\n"), cfg);
    }

    [Fact]
    public async Task MultiDiscLayout()
    {
        var (d1, vcd1) = CueDisc("Game (Disc 1)", 1, 4);
        var (d2, vcd2) = CueDisc("Game (Disc 2)", 2, 5);
        var r = await Install(Game("Game", Code, d1, d2));

        Assert.Equal(vcd1, File.ReadAllBytes(Path.Combine(Pops, "D1_Game.VCD")));
        Assert.Equal(vcd2, File.ReadAllBytes(Path.Combine(Pops, "D2_Game.VCD")));
        foreach (var folder in new[] { "D1_Game", "D2_Game" })
        {
            Assert.Equal(Encoding.ASCII.GetBytes("D1_Game.VCD\nD2_Game.VCD\n\n\n"), File.ReadAllBytes(Path.Combine(Pops, folder, "DISCS.TXT")));
            Assert.Equal(Encoding.ASCII.GetBytes("D1_Game\n"), File.ReadAllBytes(Path.Combine(Pops, folder, "VMCDIR.TXT")));
        }
        Assert.True(File.Exists(Path.Combine(Pops, "D1_Game", "SLOT0.VMC")));
        Assert.True(File.Exists(Path.Combine(Pops, "D1_Game", "SLOT1.VMC")));
        Assert.False(File.Exists(Path.Combine(Pops, "D2_Game", "SLOT0.VMC")));
        Assert.False(File.Exists(Path.Combine(Pops, "D2_Game", "SLOT1.VMC")));

        Assert.Equal("XX.D1_Game.ELF", r.ElfName);
        Assert.Equal([Path.Combine(Root, "APPS", "Game")], Directory.GetDirectories(Path.Combine(Root, "APPS")));
        Assert.True(File.Exists(Path.Combine(Root, "APPS", "Game", "XX.D1_Game.ELF")));
        Assert.Equal("title=Game\nboot=XX.D1_Game.ELF\n", File.ReadAllText(Path.Combine(Root, "APPS", "Game", "title.cfg")));
    }

    [Fact]
    public async Task ZipDiscStreamed()
    {
        // A real ISO with SYSTEM.CNF in raw sectors, so the code is read from inside the zip.
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes("BOOT = cdrom:\\SLUS_012.34;1\r\n"))
            .Build(Path.Combine(_tmp, "iso"));
        var bin = Ps1CodeTests.ToRaw(File.ReadAllBytes(iso));
        var audio = BinBytes(3, 0x70);
        var text = CueText("Zipped (USA) (Track 1).bin", "Zipped (USA) (Track 2).bin");
        var zipPath = Path.Combine(Src, "Zipped (USA).zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            void Put(string name, byte[] data)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(data);
            }
            Put("Zipped (USA).cue", Encoding.ASCII.GetBytes(text));
            Put("Zipped (USA) (Track 2).bin", audio);
            Put("Zipped (USA) (Track 1).bin", bin);
        }
        var header = VcdHeader.Build(CueParser.Parse(text), [bin.Length, audio.Length]);
        var expected = header.Concat(bin).Concat(audio).ToArray();
        var disc = new Ps1Disc(1, Ps1SourceKind.Zip, zipPath, expected.Length, DateTime.UtcNow);

        var r = await Install(Game("Zipped (USA)", null, disc));

        Assert.Equal(expected, File.ReadAllBytes(Path.Combine(Pops, "Zipped (USA).VCD")));
        Assert.Equal(new GameCode("SLUS_012.34"), r.Code);
        Assert.Single(Directory.GetFiles(Src)); // nothing extracted next to the zip
    }

    [Fact]
    public async Task DamagedZipSaysSo()
    {
        var zipPath = Path.Combine(Src, "Broken (USA).zip");
        File.WriteAllBytes(zipPath, BinBytes(1, 0x55));
        var disc = new Ps1Disc(1, Ps1SourceKind.Zip, zipPath, VcdHeader.Size + 2352, DateTime.UtcNow);

        var e = await Assert.ThrowsAsync<IOException>(() => Install(Game("Broken (USA)", Code, disc)));
        Assert.Contains("baixe de novo", e.Message);
        Assert.Empty(Directory.GetFiles(Pops));
    }

    [Fact]
    public async Task Corrected_cue_writes_the_same_vcd()
    {
        var (disc, vcd) = CueDisc("Game (USA)", 1, 10, 3);
        File.WriteAllText(disc.Path, CueText("C:\\rips\\faixa-a.bin", "faixa-b.bin"));   // names of another computer

        await Install(Game("Game (USA)", Code, disc));

        Assert.Equal(vcd, File.ReadAllBytes(Path.Combine(Pops, "Game (USA).VCD")));
    }

    [Fact]
    public async Task Cue_in_doubt_is_refused_with_the_list_text()
    {
        var (disc, _) = CueDisc("Game (USA)", 1, 4);
        File.WriteAllText(disc.Path, CueText("outro.bin"));
        File.Move(Path.Combine(Src, "Game (USA).bin"), Path.Combine(Src, "Primeiro.bin"));   // no name like the .cue's
        File.WriteAllBytes(Path.Combine(Src, "Segundo.bin"), BinBytes(4, 1));

        var e = await Assert.ThrowsAsync<Ps1FormatException>(() => Install(Game("Game (USA)", Code, disc)));

        Assert.Equal(CueFiles.UnsureText("outro.bin", "Game (USA)", 1), e.Message);
        Assert.Empty(Directory.GetFiles(Pops));
    }

    [Fact]
    public async Task Corrected_cue_still_gives_the_code()
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes("BOOT = cdrom:\\SCUS_944.26;1\r\n"))
            .Build(Path.Combine(_tmp, "iso"));
        var bin = Ps1CodeTests.ToRaw(File.ReadAllBytes(iso));
        File.WriteAllBytes(Path.Combine(Src, "Coded.bin"), bin);
        var cue = Path.Combine(Src, "Coded.cue");
        File.WriteAllText(cue, CueText("D:\\jogos\\nome antigo.bin"));
        var disc = new Ps1Disc(1, Ps1SourceKind.Cue, cue, VcdHeader.Size + bin.Length, DateTime.UtcNow);

        var r = await Install(Game("Coded", null, disc));
        Assert.Equal(new GameCode("SCUS_944.26"), r.Code);
    }

    [Fact]
    public async Task Corrected_zip_writes_the_same_vcd()
    {
        var data = BinBytes(6, 0x30);
        var audio = BinBytes(3, 0x70);
        var right = CueText("Zipped (USA) (Track 1).bin", "Zipped (USA) (Track 2).bin");
        var zipPath = Path.Combine(Src, "Zipped (USA).zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            void Put(string name, byte[] bytes)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(bytes);
            }
            Put("Zipped (USA).cue", Encoding.ASCII.GetBytes(CueText("t1.bin", "t2.bin")));
            Put("Zipped (USA) (Track 2).bin", audio);
            Put("Zipped (USA) (Track 1).bin", data);
        }
        var expected = VcdHeader.Build(CueParser.Parse(right), [data.Length, audio.Length]).Concat(data).Concat(audio).ToArray();
        var disc = new Ps1Disc(1, Ps1SourceKind.Zip, zipPath, expected.Length, DateTime.UtcNow);

        await Install(Game("Zipped (USA)", Code, disc));

        Assert.Equal(expected, File.ReadAllBytes(Path.Combine(Pops, "Zipped (USA).VCD")));
    }

    /// <summary>A zip with one game (a .cue and one .bin) and the disc the list would have made of it.</summary>
    private Ps1Disc ZipDisc(string name, CompressionLevel level = CompressionLevel.Optimal)
    {
        var bin = BinBytes(6, 0x30);
        var text = CueText(name + ".bin");
        var zipPath = Path.Combine(Src, name + ".zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using (var s = zip.CreateEntry(name + ".cue").Open()) s.Write(Encoding.ASCII.GetBytes(text));
            using (var s = zip.CreateEntry(name + ".bin", level).Open()) s.Write(bin);
        }
        return new Ps1Disc(1, Ps1SourceKind.Zip, zipPath, VcdHeader.Size + bin.Length, DateTime.UtcNow);
    }

    [Fact]
    public async Task Zip_swapped_for_one_without_the_game_says_to_refresh()
    {
        var disc = ZipDisc("Swapped (USA)");
        File.Delete(disc.Path);
        using (var zip = ZipFile.Open(disc.Path, ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("leia.txt").Open())
            s.Write("oi"u8);

        var e = await Assert.ThrowsAsync<IOException>(() => Install(Game("Swapped (USA)", Code, disc)));

        Assert.Contains("Atualize a lista", e.Message);
        Assert.Empty(Directory.GetFiles(Pops));
    }

    [Fact]
    public async Task Zip_with_a_broken_list_of_files_says_so()
    {
        var disc = ZipDisc("Cut (USA)");
        var bytes = File.ReadAllBytes(disc.Path);
        File.WriteAllBytes(disc.Path, bytes[..^30]);   // the end of the central directory is gone

        var e = await Assert.ThrowsAsync<IOException>(() => Install(Game("Cut (USA)", Code, disc)));

        Assert.Contains("baixe de novo", e.Message);
        Assert.Empty(Directory.GetFiles(Pops));
    }

    [Fact]
    public async Task Zip_with_damaged_data_says_so()
    {
        var disc = ZipDisc("Damaged (USA)", CompressionLevel.NoCompression);
        var bytes = File.ReadAllBytes(disc.Path);
        var at = IndexOf(bytes, BinBytes(6, 0x30)[..64]);
        Assert.True(at > 0);
        bytes[at + 5000] ^= 0xFF;   // the data no longer matches its CRC
        File.WriteAllBytes(disc.Path, bytes);

        var e = await Assert.ThrowsAsync<IOException>(() => Install(Game("Damaged (USA)", Code, disc)));

        Assert.Contains("baixe de novo", e.Message);
        Assert.Empty(Directory.GetFiles(Pops));
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        return -1;
    }

    [Fact]
    public async Task Ccd_gives_the_same_vcd_as_the_cue()
    {
        // One image with a data track (sectors 0 to 11) and a music track (pause at 10, start at 12), as in the .ccd.
        var img = BinBytes(20, 0x40);
        var cueText = "FILE \"Same.bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n" +
                      "  TRACK 02 AUDIO\r\n    INDEX 00 00:00:10\r\n    INDEX 01 00:00:12\r\n";
        var expected = VcdHeader.Build(CueParser.Parse(cueText), [img.Length]).Concat(img).ToArray();

        var ccdFolder = Path.Combine(Src, "ccd");
        Directory.CreateDirectory(ccdFolder);
        File.WriteAllBytes(Path.Combine(ccdFolder, "Same.img"), img);
        var ccd = Path.Combine(ccdFolder, "Same.ccd");
        File.WriteAllText(ccd, CcdParserTests.TwoTracks);
        var disc = new Ps1Disc(1, Ps1SourceKind.Cue, ccd, expected.Length, DateTime.UtcNow);

        await Install(Game("Same", Code, disc));

        Assert.Equal(expected, File.ReadAllBytes(Path.Combine(Pops, "Same.VCD")));
    }

    [Fact]
    public async Task VcdSourceCopiedAsIs()
    {
        var (_, vcd) = CueDisc("Ready (USA)", 1, 6);
        var vcdSrc = Path.Combine(Src, "Ready (USA).vcd");
        File.WriteAllBytes(vcdSrc, vcd);
        var disc = new Ps1Disc(1, Ps1SourceKind.Vcd, vcdSrc, vcd.Length, DateTime.UtcNow);

        await Install(Game("Ready (USA)", Code, disc));

        Assert.Equal(vcd, File.ReadAllBytes(Path.Combine(Pops, "Ready (USA).VCD")));
    }

    [Fact]
    public async Task CodeReadFromBinWhenMissing()
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes("BOOT = cdrom:\\SCUS_944.26;1\r\n"))
            .Build(Path.Combine(_tmp, "iso"));
        var bin = Ps1CodeTests.ToRaw(File.ReadAllBytes(iso));
        File.WriteAllBytes(Path.Combine(Src, "Coded.bin"), bin);
        var cue = Path.Combine(Src, "Coded.cue");
        File.WriteAllText(cue, CueText("Coded.bin"));
        var disc = new Ps1Disc(1, Ps1SourceKind.Cue, cue, VcdHeader.Size + bin.Length, DateTime.UtcNow);

        var r = await Install(Game("Coded", null, disc));
        Assert.Equal(new GameCode("SCUS_944.26"), r.Code);
    }

    [Fact]
    public async Task ResumeRewritesPartAndKeepsComplete()
    {
        var (d1, vcd1) = CueDisc("Game (Disc 1)", 1, 4);
        var (d2, vcd2) = CueDisc("Game (Disc 2)", 2, 5);
        Directory.CreateDirectory(Pops);
        // Disc 1 already complete (same length, different bytes: it must not be rewritten).
        var done = Path.Combine(Pops, "D1_Game.VCD");
        File.WriteAllBytes(done, Enumerable.Repeat((byte)0xEE, vcd1.Length).ToArray());
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(done, old);
        // Disc 2 left half-written.
        File.WriteAllBytes(Path.Combine(Pops, "D2_Game.VCD.part"), new byte[123]);

        var reports = new List<CopyProgress>();
        await Install(Game("Game", Code, d1, d2), progress: new SyncProgress(reports.Add));

        Assert.Equal(old, File.GetLastWriteTimeUtc(done));
        Assert.All(File.ReadAllBytes(done), b => Assert.Equal(0xEE, b));
        Assert.Equal(vcd2, File.ReadAllBytes(Path.Combine(Pops, "D2_Game.VCD")));
        Assert.False(File.Exists(Path.Combine(Pops, "D2_Game.VCD.part")));
        Assert.Equal(vcd1.Length + vcd2.Length, reports.Last(p => p.Stage == "Convertendo o jogo").BytesDone);
    }

    [Fact]
    public async Task WrongLengthVcdIsRewritten()
    {
        var (disc, vcd) = CueDisc("Game (USA)", 1, 3);
        Directory.CreateDirectory(Pops);
        File.WriteAllBytes(Path.Combine(Pops, "Game (USA).VCD"), new byte[10]);
        await Install(Game("Game (USA)", Code, disc));
        Assert.Equal(vcd, File.ReadAllBytes(Path.Combine(Pops, "Game (USA).VCD")));
    }

    [Fact]
    public async Task ChangedSourceFailsAndLeavesNoPart()
    {
        var (disc, _) = CueDisc("Game (USA)", 1, 3);
        File.WriteAllBytes(Path.Combine(Src, "Game (USA).bin"), BinBytes(4, 1)); // grew after the list was read
        var e = await Assert.ThrowsAsync<IOException>(() => Install(Game("Game (USA)", Code, disc)));
        Assert.Contains("Atualize a lista", e.Message);
        Assert.False(File.Exists(Path.Combine(Pops, "Game (USA).VCD")));
        Assert.False(File.Exists(Path.Combine(Pops, "Game (USA).VCD.part")));
    }

    [Fact]
    public async Task ReplacesWrongPopstarterOnly()
    {
        Directory.CreateDirectory(Pops);
        var elf = Path.Combine(Pops, "POPSTARTER.ELF");
        var pak = Path.Combine(Pops, "POPS_IOX.PAK");
        File.WriteAllText(elf, "versao antiga");
        File.Copy(_assets.PopsIox, pak);
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(elf, old);
        File.SetLastWriteTimeUtc(pak, old);

        await Ps1Installer.WriteSharedAsync(Root, _assets, exFat: false, CancellationToken.None);

        Assert.Equal(File.ReadAllBytes(_assets.PopStarter), File.ReadAllBytes(elf));
        Assert.NotEqual(old, File.GetLastWriteTimeUtc(elf));
        Assert.Equal(File.ReadAllBytes(_assets.PopsIox), File.ReadAllBytes(pak));
        Assert.Equal(old, File.GetLastWriteTimeUtc(pak));
    }

    [Fact]
    public async Task FixedFilesGoThroughAPartFileSoAFailedCopyNeverCutsTheFinalName()
    {
        Directory.CreateDirectory(Pops);
        var elf = Path.Combine(Pops, "POPSTARTER.ELF");
        File.WriteAllText(elf, "versao antiga");
        // The copy cannot even start: a folder sits where the temporary file goes.
        Directory.CreateDirectory(elf + ".part");

        await Assert.ThrowsAnyAsync<Exception>(() => Ps1Installer.WriteSharedAsync(Root, _assets, exFat: false, CancellationToken.None));

        Assert.Equal("versao antiga", File.ReadAllText(elf));
    }

    [Fact]
    public async Task FixedFilesLeaveNoPartFileAndReplaceALeftoverOne()
    {
        Directory.CreateDirectory(Pops);
        var elf = Path.Combine(Pops, "POPSTARTER.ELF");
        File.WriteAllText(elf, "cortado");
        File.WriteAllText(elf + ".part", "sobra de uma gravação interrompida, bem maior que o arquivo certo");

        await Ps1Installer.WriteSharedAsync(Root, _assets, exFat: true, CancellationToken.None);

        Assert.Equal(File.ReadAllBytes(_assets.PopStarter), File.ReadAllBytes(elf));
        Assert.Empty(Directory.GetFiles(Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ExFatAddsPopstarterFolder()
    {
        await Ps1Installer.WriteSharedAsync(Root, _assets, exFat: true, CancellationToken.None);
        Assert.Equal(File.ReadAllBytes(_assets.PopStarter), File.ReadAllBytes(Path.Combine(Pops, "POPSTARTER.ELF")));
        Assert.Equal(File.ReadAllBytes(_assets.PopsIox), File.ReadAllBytes(Path.Combine(Pops, "POPS_IOX.PAK")));
        Assert.Equal(File.ReadAllBytes(_assets.UsbdIrx), File.ReadAllBytes(Path.Combine(Root, "POPSTARTER", "usbd.irx")));
        Assert.Equal(File.ReadAllBytes(_assets.UsbhdfsdIrx), File.ReadAllBytes(Path.Combine(Root, "POPSTARTER", "usbhdfsd.irx")));
    }

    [Fact]
    public async Task Fat32HasNoPopstarterFolder()
    {
        await Ps1Installer.WriteSharedAsync(Root, _assets, exFat: false, CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(Pops, "POPSTARTER.ELF")));
        Assert.True(File.Exists(Path.Combine(Pops, "POPS_IOX.PAK")));
        Assert.False(Directory.Exists(Path.Combine(Root, "POPSTARTER")));
    }

    [Fact]
    public async Task FragmentedReported()
    {
        var (d1, _) = CueDisc("Game (Disc 1)", 1, 2);
        var (d2, _) = CueDisc("Game (Disc 2)", 2, 2);
        var asked = new List<string>();
        var r = await Install(Game("Game", Code, d1, d2), p =>
        {
            asked.Add(p);
            return p.EndsWith("D2_Game.VCD", StringComparison.Ordinal) ? 2 : 1;
        });
        Assert.True(r.Fragmented);
        Assert.Equal([Path.Combine(Pops, "D1_Game.VCD"), Path.Combine(Pops, "D2_Game.VCD")], asked);
    }

    [Fact]
    public async Task FragmentationCheckFailureIsNotFragmented()
    {
        var (disc, _) = CueDisc("Game (USA)", 1, 2);
        var r = await Install(Game("Game (USA)", Code, disc), _ => throw new IOException("sem acesso"));
        Assert.False(r.Fragmented);
    }

    [Fact]
    public async Task ExistingVmcKept()
    {
        var (disc, _) = CueDisc("Game (USA)", 1, 2);
        var folder = Path.Combine(Pops, "Game (USA)");
        Directory.CreateDirectory(folder);
        var saved = Enumerable.Repeat((byte)0x5A, BlankVmc.Size).ToArray();   // a full card, maybe with saves
        File.WriteAllBytes(Path.Combine(folder, "SLOT0.VMC"), saved);

        await Install(Game("Game (USA)", Code, disc));

        Assert.Equal(saved, File.ReadAllBytes(Path.Combine(folder, "SLOT0.VMC")));
        Assert.Equal(BlankVmc.Create(), File.ReadAllBytes(Path.Combine(folder, "SLOT1.VMC")));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public async Task LargerVmcKept()
    {
        var (disc, _) = CueDisc("Game (USA)", 1, 2);
        var folder = Path.Combine(Pops, "Game (USA)");
        Directory.CreateDirectory(folder);
        var big = Enumerable.Repeat((byte)0x33, BlankVmc.Size * 2).ToArray();   // never shrink a card that holds more
        File.WriteAllBytes(Path.Combine(folder, "SLOT1.VMC"), big);

        await Install(Game("Game (USA)", Code, disc));

        Assert.Equal(big, File.ReadAllBytes(Path.Combine(folder, "SLOT1.VMC")));
    }

    [Fact]
    public async Task ShortVmcReplaced()
    {
        var (disc, _) = CueDisc("Game (USA)", 1, 2);
        var folder = Path.Combine(Pops, "Game (USA)");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "SLOT0.VMC"), "cortado");   // a card cut short by a crash

        await Install(Game("Game (USA)", Code, disc));

        Assert.Equal(BlankVmc.Create(), File.ReadAllBytes(Path.Combine(folder, "SLOT0.VMC")));
        Assert.Equal(BlankVmc.Create(), File.ReadAllBytes(Path.Combine(folder, "SLOT1.VMC")));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public async Task AppsFolderTakenGetsSuffix()
    {
        var (disc, _) = CueDisc("Game (USA)", 1, 2);
        var taken = Path.Combine(Root, "APPS", "Game");
        Directory.CreateDirectory(taken);
        File.WriteAllText(Path.Combine(taken, "title.cfg"), "title=Outro\nboot=outro.elf\n");

        var r = await Install(Game("Game (USA)", Code, disc));

        var second = Path.Combine(Root, "APPS", "Game (2)");
        Assert.Equal(second, r.AppsFolder);
        Assert.True(File.Exists(Path.Combine(second, "XX.Game (USA).ELF")));
        Assert.Equal("title=Outro\nboot=outro.elf\n", File.ReadAllText(Path.Combine(taken, "title.cfg")));

        // Installing again reuses the folder that already holds this launcher.
        var again = await Install(Game("Game (USA)", Code, disc));
        Assert.Equal(second, again.AppsFolder);
        Assert.False(Directory.Exists(Path.Combine(Root, "APPS", "Game (3)")));
    }
}
