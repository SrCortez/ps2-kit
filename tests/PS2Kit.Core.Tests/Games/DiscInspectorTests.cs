using System.Text;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Games;

public sealed class DiscInspectorTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    private static byte[] Bytes(string s) => Encoding.ASCII.GetBytes(s);

    [Theory]
    [InlineData("BOOT2 = cdrom0:\\SLUS_203.12;1\r\nVER = 1.00\r\n", "SLUS_203.12")]
    [InlineData("boot2=cdrom0:\\slus_203.12;1\n", "SLUS_203.12")]
    [InlineData("BOOT2\t=\tcdrom0:\\GAME\\SCES_500.51;1", "SCES_500.51")]
    [InlineData("BOOT2 = cdrom0:\\SLPM_663.74", "SLPM_663.74")]
    public void Parses_boot2(string cnf, string expected) =>
        Assert.Equal(expected, SystemCnf.ParseBoot2(cnf)!.Value.Value);

    [Fact]
    public void Boot2_without_code_returns_null() => Assert.Null(SystemCnf.ParseBoot2("BOOT2 = cdrom0:\\GAME.ELF;1"));

    [Fact]
    public void Detects_ps1_boot()
    {
        Assert.True(SystemCnf.HasPs1Boot("BOOT = cdrom:\\SLUS_005.94;1\r\n"));
        Assert.False(SystemCnf.HasPs1Boot("BOOT2 = cdrom0:\\SLUS_203.12;1"));
    }

    [Fact]
    public void GameCode_accepts_dashed_and_formats_both_ways()
    {
        Assert.True(GameCode.TryParse("SLUS-20312", out var c));
        Assert.Equal("SLUS_203.12", c.Value);
        Assert.Equal("SLUS-20312", c.Dashed);
        Assert.True(GameCode.TryParse("slus_203.12", out var c2));
        Assert.Equal(c, c2);
        Assert.False(GameCode.TryParse("hello", out _));
    }

    [Fact]
    public void Ps1_disc_is_rejected()
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Bytes("BOOT = cdrom:\\SLUS_005.94;1\r\n")).Build(_tmp);
        var ex = Assert.Throws<NotPs2GameException>(() => DiscInspector.Inspect(iso));
        Assert.Equal("Este arquivo é um jogo de PS1, não de PS2. Jogos de PS1 entram pela tela Atualizar pendrive.", ex.Message);
    }

    [Fact]
    public void Missing_system_cnf_is_rejected()
    {
        var iso = new TestIsoBuilder().AddRootFile("OTHER.TXT", Bytes("x")).Build(_tmp);
        var ex = Assert.Throws<NotPs2GameException>(() => DiscInspector.Inspect(iso));
        Assert.Equal("Não achei o SYSTEM.CNF: esta ISO não parece ser de um jogo de PS2.", ex.Message);
    }

    [Fact]
    public void Unparsable_boot2_is_rejected_with_guidance()
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Bytes("VER = 1.00\r\n")).Build(_tmp);
        var ex = Assert.Throws<NotPs2GameException>(() => DiscInspector.Inspect(iso));
        Assert.Contains("BOOT2", ex.Message);
    }

    [Fact]
    public void Small_iso_is_cd_big_is_dvd()
    {
        var small = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Bytes("BOOT2 = cdrom0:\\SLUS_203.12;1")).Build(_tmp);
        var info = DiscInspector.Inspect(small);
        Assert.Equal(DiscMedia.CD, info.Media);
        Assert.Equal(new GameCode("SLUS_203.12"), info.Code);
        Assert.Equal(new FileInfo(small).Length, info.SizeBytes);

        SetLength(small, 734_003_200);
        Assert.Equal(DiscMedia.CD, DiscInspector.Inspect(small).Media);
        SetLength(small, 734_003_201);
        Assert.Equal(DiscMedia.DVD, DiscInspector.Inspect(small).Media);
    }

    private static void SetLength(string path, long len)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Write);
        fs.SetLength(len);
    }

    [Fact]
    public void Missing_boot_elf_is_reported()
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Bytes("BOOT2 = cdrom0:\\SLUS_203.12;1")).Build(_tmp);
        Assert.False(DiscInspector.Inspect(iso).BootElfFound);
    }

    [Fact]
    public void Boot_elf_found_in_root_and_in_subfolder()
    {
        var root = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Bytes("BOOT2 = cdrom0:\\SLUS_203.12;1"))
            .AddRootFile("SLUS_203.12", Bytes("ELF")).Build(_tmp);
        Assert.True(DiscInspector.Inspect(root).BootElfFound);

        var sub = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Bytes("BOOT2 = cdrom0:\\GAME\\SCES_500.51;1"))
            .AddFile("GAME", "SCES_500.51", Bytes("ELF")).Build(_tmp);
        var info = DiscInspector.Inspect(sub);
        Assert.True(info.BootElfFound);
        Assert.Equal(sub, info.IsoPath);
    }

    [Fact]
    public void Tolerates_bom_and_nul_padding()
    {
        Assert.Equal("SLUS_203.12", SystemCnf.ParseBoot2("﻿BOOT2 = cdrom0:\\SLUS_203.12;1")!.Value.Value);
        Assert.Equal("SLUS_203.12", SystemCnf.ParseBoot2("BOOT2 = cdrom0:\\SLUS_203.12\0\0\0")!.Value.Value);
        Assert.True(SystemCnf.HasPs1Boot("﻿BOOT = cdrom:\\SLUS_005.94;1"));
    }

    [Fact]
    public void Inspect_reads_bom_prefixed_system_cnf()
    {
        var cnf = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Bytes("BOOT2 = cdrom0:\\SLUS_203.12;1\0\0")).ToArray();
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", cnf).Build(_tmp);
        Assert.Equal("SLUS_203.12", DiscInspector.Inspect(iso).Code.Value);
    }

    [Fact]
    public void Default_game_code_does_not_throw()
    {
        var c = default(GameCode);
        Assert.Equal("", c.Dashed);
        Assert.Equal("", c.ToString());
    }

    [Fact]
    public void Non_iso_file_throws_invalid_iso()
    {
        Directory.CreateDirectory(_tmp);
        var f = Path.Combine(_tmp, "x.iso");
        File.WriteAllBytes(f, new byte[100]);
        Assert.Throws<PS2Kit.Core.Iso.InvalidIsoException>(() => DiscInspector.Inspect(f));
    }
}
