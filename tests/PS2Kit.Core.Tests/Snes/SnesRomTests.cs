using System.IO.Compression;
using System.Text;
using PS2Kit.Core.Packages;
using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

public sealed class SnesRomTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-snesrom-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Reads_the_LoROM_title()
    {
        var path = SnesTestRoms.Write(_dir, "a.sfc", SnesTestRoms.LoRom("TESTE LOROM"));
        var rom = SnesRom.Read(path);
        Assert.Equal("TESTE LOROM", rom.HeaderTitle);
        Assert.False(rom.CopierHeader);
        Assert.Equal(32 * 1024, rom.RomBytes);
        Assert.Null(rom.Problem);
        Assert.Equal("a.sfc", rom.FileName);
    }

    [Fact]
    public void Reads_the_HiROM_title()
    {
        var path = SnesTestRoms.Write(_dir, "b.smc", SnesTestRoms.HiRom("TESTE HIROM"));
        Assert.Equal("TESTE HIROM", SnesRom.Read(path).HeaderTitle);
    }

    [Fact]
    public void Skips_the_copier_header()
    {
        var plain = SnesTestRoms.HiRom("COM CABECALHO");
        var path = SnesTestRoms.Write(_dir, "c.smc", SnesTestRoms.WithCopierHeader(plain));
        var rom = SnesRom.Read(path);
        Assert.True(rom.CopierHeader);
        Assert.Equal(65536, rom.RomBytes);
        Assert.Equal("COM CABECALHO", rom.HeaderTitle);
        Assert.Equal(65536 + 512, rom.FileBytes);
    }

    [Fact]
    public void Crc32_is_the_one_of_the_rom_without_header()
    {
        var plain = SnesTestRoms.LoRom("CRC");
        var a = SnesRom.Read(SnesTestRoms.Write(_dir, "a.sfc", plain));
        var b = SnesRom.Read(SnesTestRoms.Write(_dir, "b.smc", SnesTestRoms.WithCopierHeader(plain)));
        Assert.Equal(a.Crc32, b.Crc32);
        Assert.Equal(Crc32.Compute(plain), a.Crc32);
        Assert.Equal(0xCBF43926u, Crc32.Compute(new MemoryStream(Encoding.ASCII.GetBytes("123456789"))));
    }

    [Fact]
    public void A_zip_with_one_rom_is_read()
    {
        var path = SnesTestRoms.Zip(_dir, "jogo.zip", ("pasta/Jogo (USA).sfc", SnesTestRoms.LoRom("NO ZIP")), ("leia.txt", [1, 2, 3]));
        var rom = SnesRom.Read(path);
        Assert.Null(rom.Problem);
        Assert.Equal("Jogo (USA).sfc", rom.EntryInZip);
        Assert.Equal("NO ZIP", rom.HeaderTitle);
        Assert.Equal(".sfc", rom.RomExtension);
    }

    [Fact]
    public void A_zip_with_two_roms_has_a_problem()
    {
        var path = SnesTestRoms.Zip(_dir, "dois.zip", ("a.sfc", SnesTestRoms.LoRom("A")), ("b.smc", SnesTestRoms.LoRom("B")));
        var rom = SnesRom.Read(path);
        Assert.Equal(SnesRom.ZipManyRomsText, rom.Problem);
        Assert.Contains("um jogo", rom.Problem);
    }

    [Fact]
    public void A_zip_without_rom_has_a_problem()
    {
        var path = SnesTestRoms.Zip(_dir, "nada.zip", ("leia.txt", [1, 2, 3]));
        Assert.Equal(SnesRom.ZipNoRomText, SnesRom.Read(path).Problem);
    }

    [Fact]
    public void A_damaged_zip_has_a_problem()
    {
        var path = SnesTestRoms.Write(_dir, "ruim.zip", [0x50, 0x4B, 3, 4, 9, 9, 9]);
        Assert.Equal(SnesRom.BadZipText, SnesRom.Read(path).Problem);
    }

    [Fact]
    public void An_unreadable_title_is_null()
    {
        var bytes = SnesTestRoms.LoRom("XXXXXXXXXXXXXXXXXXXXX");
        for (var i = 0; i < 21; i++) bytes[0x7FC0 + i] = 0xB1;   // katakana bytes: outside 0x20-0x7E
        var rom = SnesRom.Read(SnesTestRoms.Write(_dir, "k.sfc", bytes));
        Assert.Null(rom.HeaderTitle);
        Assert.Null(rom.Problem);
    }

    [Fact]
    public void A_tiny_file_has_a_problem()
    {
        var rom = SnesRom.Read(SnesTestRoms.Write(_dir, "t.sfc", new byte[100]));
        Assert.Equal(SnesRom.TooSmallText, rom.Problem);
    }

    [Fact]
    public void A_huge_file_has_a_problem_without_being_read_whole()
    {
        var path = Path.Combine(_dir, "g.sfc");
        Directory.CreateDirectory(_dir);
        using (var f = File.Create(path)) f.SetLength(SnesRom.MaxRomBytes + 1024);
        Assert.Equal(SnesRom.TooBigText, SnesRom.Read(path).Problem);
    }

    [Fact]
    public void A_zip_bomb_is_refused()
    {
        // The entry says nothing true about its size until it is read: reading stops past the limit.
        var path = Path.Combine(_dir, "bomba.zip");
        Directory.CreateDirectory(_dir);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("bomba.sfc", CompressionLevel.SmallestSize).Open())
        {
            var zeros = new byte[1024 * 1024];
            for (var i = 0; i < SnesRom.MaxRomBytes / zeros.Length + 2; i++) s.Write(zeros);
        }
        Assert.True(new FileInfo(path).Length < 1024 * 1024);
        Assert.Equal(SnesRom.TooBigText, SnesRom.Read(path).Problem);
    }

    [Fact]
    public void The_bytes_are_the_file_unchanged_and_a_change_is_seen()
    {
        var bytes = SnesTestRoms.WithCopierHeader(SnesTestRoms.LoRom("BYTES"));
        var path = SnesTestRoms.Write(_dir, "x.smc", bytes);
        var rom = SnesRom.Read(path);
        Assert.Equal(bytes, SnesRom.LoadFile(rom));
        Assert.Equal(bytes[512..], SnesRom.LoadRom(rom));

        bytes[1000] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
        Assert.Throws<IOException>(() => SnesRom.LoadFile(rom));
    }

    [Fact]
    public void Scan_lists_the_roms_and_leaves_out_jma_others_and_big_bin()
    {
        SnesTestRoms.Write(_dir, "a.sfc", SnesTestRoms.LoRom("A"));
        SnesTestRoms.Write(_dir, "b.SMC", SnesTestRoms.LoRom("B"));
        SnesTestRoms.Write(_dir, "c.jma", SnesTestRoms.LoRom("C"));
        SnesTestRoms.Write(_dir, "d.txt", [1]);
        SnesTestRoms.Write(_dir, "e.bin", SnesTestRoms.LoRom("E"));
        var big = Path.Combine(_dir, "ps1.bin");
        using (var f = File.Create(big)) f.SetLength(SnesRom.MaxRomBytes + 2048);

        var names = SnesRom.Scan(_dir).Select(r => r.FileName).ToList();
        Assert.Equal(["a.sfc", "b.SMC", "e.bin"], names);
    }

    [Fact]
    public void Scan_of_a_missing_folder_is_empty()
    {
        Assert.Empty(SnesRom.Scan(Path.Combine(_dir, "nao-existe")));
    }

    [Fact]
    public void Scan_goes_into_the_subfolders_only_when_asked()
    {
        SnesTestRoms.Write(_dir, "a.sfc", SnesTestRoms.LoRom("A"));
        Directory.CreateDirectory(Path.Combine(_dir, "EUA", "RPG"));
        SnesTestRoms.Write(Path.Combine(_dir, "EUA", "RPG"), "b.sfc", SnesTestRoms.LoRom("B"));

        Assert.Equal(["a.sfc"], SnesRom.Scan(_dir).Select(r => r.FileName));
        Assert.Equal(["a.sfc", "b.sfc"], SnesRom.Scan(_dir, subfolders: true).Select(r => r.FileName));
    }

    [Fact]
    public void Scan_with_a_cache_gives_the_same_and_does_not_open_an_unchanged_file_again()
    {
        var a = SnesTestRoms.Write(_dir, "a.sfc", SnesTestRoms.LoRom("A"));
        SnesTestRoms.Write(_dir, "b.sfc", SnesTestRoms.LoRom("B"));
        var file = Path.Combine(_dir, "cache", "roms.json");
        var plain = SnesRom.Scan(_dir);

        Assert.Equal(plain, SnesRom.Scan(_dir, cache: new SnesRomCache(file)));
        Assert.True(File.Exists(file));

        // Locked for reading: only what was remembered can answer. A new cache object proves it came from the file.
        using (new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(plain, SnesRom.Scan(_dir, cache: new SnesRomCache(file)));
    }

    [Fact]
    public void Cache_reads_again_a_file_that_changed_and_survives_a_broken_cache_file()
    {
        var a = SnesTestRoms.Write(_dir, "a.sfc", SnesTestRoms.LoRom("A"));
        var file = Path.Combine(_dir, "roms.json");
        var first = SnesRom.Scan(_dir, cache: new SnesRomCache(file)).Single();

        File.WriteAllBytes(a, SnesTestRoms.LoRom("OUTRO JOGO"));
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(5));
        var second = SnesRom.Scan(_dir, cache: new SnesRomCache(file)).Single(r => r.FileName == "a.sfc");
        Assert.NotEqual(first.Crc32, second.Crc32);

        File.WriteAllText(file, "{ quebrado");
        Assert.Equal(second, SnesRom.Scan(_dir, cache: new SnesRomCache(file)).Single(r => r.FileName == "a.sfc"));
    }

    [Fact]
    public void Scan_stops_when_cancelled()
    {
        SnesTestRoms.Write(_dir, "a.sfc", SnesTestRoms.LoRom("A"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => SnesRom.Scan(_dir, ct: cts.Token));
    }
}
