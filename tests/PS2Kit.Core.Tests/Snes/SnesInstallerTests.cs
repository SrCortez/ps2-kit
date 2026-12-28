using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

/// <summary>Writing and taking off Super Nintendo games on a fake stick (a temporary folder) with a fake emulator of a few bytes.</summary>
public sealed class SnesInstallerTests : IDisposable
{
    private static readonly byte[] FakeElf = [0x7F, 0x45, 0x4C, 0x46, .. Encoding.ASCII.GetBytes("emulador falso")];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-snesinst-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "stick");
    private string Roms => Path.Combine(_dir, "roms");
    private string Saves => Path.Combine(_dir, "saves");
    private string Elf => Path.Combine(_dir, "cache", "snes9x-ps2-r9.elf");
    private IReadOnlySet<string> Known => new HashSet<string> { Convert.ToHexString(SHA256.HashData(FakeElf)) };

    public SnesInstallerTests()
    {
        Directory.CreateDirectory(Stick);
        Directory.CreateDirectory(Path.GetDirectoryName(Elf)!);
        File.WriteAllBytes(Elf, FakeElf);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private SnesGame Game(string file, byte[] bytes, string? title = null)
    {
        var rom = SnesRom.Read(SnesTestRoms.Write(Roms, file, bytes));
        return new SnesGame(rom, title ?? SnesNames.SuggestTitle(rom));
    }

    private Task<SnesInstalled> Install(SnesGame game) => SnesInstaller.InstallAsync(game, Stick, Elf, null, CancellationToken.None);

    private string[] AllFiles() => Directory.GetFiles(Stick, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Stick, f)).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Writes_the_rom_the_elf_and_the_title_cfg()
    {
        var bytes = SnesTestRoms.LoRom("SUPER METROID");
        var done = await Install(Game("Super Metroid (JU) [!].sfc", bytes));

        Assert.Equal("Super Metroid", done.Title);
        Assert.Equal(Path.Combine(Stick, "APPS", "SNES - Super Metroid"), done.AppsFolder);
        Assert.Equal("SN_SUPER_METROID.ELF", done.ElfName);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(Stick, "SNES", "Super_Metroid_JU.sfc")));
        Assert.Equal(FakeElf, File.ReadAllBytes(Path.Combine(done.AppsFolder, "SN_SUPER_METROID.ELF")));
        var cfg = File.ReadAllBytes(Path.Combine(done.AppsFolder, "title.cfg"));
        Assert.Equal("title=Super Metroid\nboot=SN_SUPER_METROID.ELF\nargv1=" + SnesNames.Argv1("Super_Metroid_JU.sfc") + "\n", Encoding.UTF8.GetString(cfg));
        Assert.NotEqual(0xEF, cfg[0]);
        Assert.DoesNotContain(AllFiles(), f => f.EndsWith(".part"));
    }

    [Fact]
    public async Task A_zip_writes_the_rom_inside()
    {
        var bytes = SnesTestRoms.HiRom("ZIPADO");
        var rom = SnesRom.Read(SnesTestRoms.Zip(Roms, "pacote.zip", ("../../fora/Jogo Zipado.smc", bytes)));
        var done = await Install(new SnesGame(rom, "Jogo Zipado"));
        Assert.Equal(bytes, File.ReadAllBytes(done.RomPath));
        Assert.Equal(Path.Combine(Stick, "SNES", "Jogo_Zipado.smc"), done.RomPath);
        Assert.False(Directory.Exists(Path.Combine(_dir, "fora")));
        Assert.Empty(Directory.GetFiles(Path.Combine(Stick, "SNES"), "*.zip"));
    }

    [Fact]
    public async Task The_same_title_twice_never_overwrites()
    {
        var usa = await Install(Game("Super Mario World (USA).sfc", SnesTestRoms.LoRom("SUPER MARIOWORLD", fill: 1)));
        var eur = await Install(Game("Super Mario World (Europe).sfc", SnesTestRoms.LoRom("SUPER MARIOWORLD", fill: 2)));

        Assert.Equal("Super Mario World", usa.Title);
        Assert.Equal("Super Mario World", eur.Title);
        Assert.NotEqual(usa.AppsFolder, eur.AppsFolder);
        Assert.EndsWith("SNES - Super Mario World (2)", eur.AppsFolder);
        Assert.Equal("SN_SUPER_MARIO_WORLD_2.ELF", eur.ElfName);
        Assert.NotEqual(usa.RomPath, eur.RomPath);
        Assert.Equal(2, SnesOnStick.Read(Stick, Known).Count);
    }

    [Fact]
    public async Task Writing_again_does_not_duplicate_and_keeps_the_save()
    {
        var bytes = SnesTestRoms.LoRom("CHRONO TRIGGER");
        var first = await Install(Game("ct.sfc", bytes));
        var srm = Path.ChangeExtension(first.RomPath, ".srm");
        File.WriteAllBytes(srm, [9, 8, 7]);

        var again = await Install(Game("ct.sfc", bytes, "Chrono Trigger (PT)"));

        Assert.Equal(first.AppsFolder, again.AppsFolder);
        Assert.Equal(first.ElfName, again.ElfName);
        Assert.Equal(first.RomPath, again.RomPath);
        Assert.Equal(srm, again.SavePath);
        Assert.Equal([9, 8, 7], File.ReadAllBytes(srm));
        var game = Assert.Single(SnesOnStick.Read(Stick, Known));
        Assert.Equal("Chrono Trigger (PT)", game.Title);
        Assert.Single(Directory.GetFiles(Path.Combine(Stick, "SNES"), "*.sfc"));
    }

    /// <summary>"Jogo.sfc" and "Jogo.smc" would share "Jogo.srm": one would write over the progress of the other.</summary>
    [Fact]
    public async Task Two_roms_never_share_a_save_even_with_another_extension()
    {
        var a = await Install(Game("Jogo.sfc", SnesTestRoms.LoRom("JOGO", fill: 1)));
        var b = await Install(Game("Jogo.smc", SnesTestRoms.LoRom("JOGO", fill: 2)));
        Assert.Empty(SnesOnStick.SaveCandidates(a.RomPath).Intersect(SnesOnStick.SaveCandidates(b.RomPath), StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Removing_keeps_a_save_that_a_rom_put_by_hand_also_uses()
    {
        var game = await Install(Game("Jogo.sfc", SnesTestRoms.LoRom("JOGO")));
        var other = Path.ChangeExtension(game.RomPath, ".smc");
        var save = Path.ChangeExtension(game.RomPath, ".srm");
        File.WriteAllBytes(other, [1, 2]);
        File.WriteAllBytes(save, [7]);

        await SnesInstaller.RemoveAsync(game, Stick, Saves, Known, CancellationToken.None);

        Assert.False(File.Exists(game.RomPath));
        Assert.Equal([7], File.ReadAllBytes(save));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task A_file_put_by_hand_is_never_overwritten()
    {
        Directory.CreateDirectory(Path.Combine(Stick, "SNES"));
        File.WriteAllBytes(Path.Combine(Stick, "SNES", "jogo.sfc"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(Stick, "SNES", "jogo_2.srm"), [4]);             // a save of another ROM name
        Directory.CreateDirectory(Path.Combine(Stick, "APPS", "SNES - Jogo"));            // a folder made by hand
        Directory.CreateDirectory(Path.Combine(Stick, "ART"));
        File.WriteAllBytes(Path.Combine(Stick, "ART", "SN_JOGO.ELF_COV.png"), [5]);      // an old cover

        var done = await Install(Game("jogo.sfc", SnesTestRoms.LoRom("JOGO")));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(Stick, "SNES", "jogo.sfc")));
        Assert.Equal(Path.Combine(Stick, "SNES", "jogo_3.sfc"), done.RomPath);
        Assert.EndsWith("SNES - Jogo (2)", done.AppsFolder);
        Assert.Equal("SN_JOGO_2.ELF", done.ElfName);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(Stick, "APPS", "SNES - Jogo")));
    }

    [Fact]
    public async Task A_full_stick_leaves_nothing_half_written()
    {
        Directory.CreateDirectory(Path.Combine(Stick, "SNES"));
        File.WriteAllBytes(Path.Combine(Stick, "SNES", "antes.sfc"), [1]);
        var before = AllFiles();

        SnesInstaller.CreateForTest.Value = path => path.EndsWith(".ELF.part", StringComparison.OrdinalIgnoreCase)
            ? new FullStream(path)
            : new FileStream(path, FileMode.CreateNew);
        try
        {
            var e = await Assert.ThrowsAsync<SnesFullException>(() => Install(Game("cheio.sfc", SnesTestRoms.LoRom("CHEIO"))));
            Assert.Contains("Libere pelo menos", e.Message);
            Assert.True(e.Missing > 32 * 1024);
        }
        finally
        {
            SnesInstaller.CreateForTest.Value = null;
        }

        Assert.Equal(before, AllFiles());
        Assert.False(Directory.Exists(Path.Combine(Stick, "APPS", "SNES - cheio")));
    }

    [Fact]
    public void BytesNeeded_adds_the_rom_and_the_elf_of_each_game()
    {
        var a = Game("a.sfc", SnesTestRoms.LoRom("A"));
        var b = Game("b.smc", SnesTestRoms.WithCopierHeader(SnesTestRoms.HiRom("B")));
        var perGame = SnesInstaller.BytesNeeded([a], 1000) - a.Rom.FileBytes - 1000;
        Assert.True(perGame is > 0 and <= 512 * 1024);
        Assert.Equal(32 * 1024 + 65536 + 512 + 2 * (1000 + perGame), SnesInstaller.BytesNeeded([a, b], 1000));
    }

    [Fact]
    public async Task Removing_copies_the_save_first_and_takes_off_everything_of_the_game()
    {
        var done = await Install(Game("ct.sfc", SnesTestRoms.LoRom("CHRONO TRIGGER")));
        var srm = Path.ChangeExtension(done.RomPath, ".srm");
        File.WriteAllBytes(srm, [1, 2, 3, 4]);
        Directory.CreateDirectory(Path.Combine(Stick, "ART"));
        File.WriteAllBytes(Path.Combine(Stick, "ART", done.ElfName + "_COV.png"), [7]);
        File.WriteAllBytes(Path.Combine(Stick, "ART", "SLUS_123.45_COV.png"), [8]);
        var game = Assert.Single(SnesOnStick.Read(Stick, Known));

        var copies = await SnesInstaller.RemoveAsync(game, Stick, Saves, Known, CancellationToken.None, new DateTime(2026, 12, 17, 10, 20, 30));

        var copy = Assert.Single(copies);
        Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(copy));
        Assert.Equal("Chrono Trigger - 2026-12-17 10-20-30 - ct.srm", Path.GetFileName(copy));
        Assert.False(Directory.Exists(done.AppsFolder));
        Assert.False(File.Exists(done.RomPath));
        Assert.False(File.Exists(srm));
        Assert.Equal([Path.Combine("ART", "SLUS_123.45_COV.png")], AllFiles());
    }

    [Fact]
    public async Task Removing_keeps_a_rom_another_item_uses_and_refuses_what_is_not_ours()
    {
        var done = await Install(Game("teste.sfc", SnesTestRoms.LoRom("TESTE")));
        File.WriteAllBytes(Path.ChangeExtension(done.RomPath, ".srm"), [5]);
        var other = Path.Combine(Stick, "APPS", "SNES - Teste 2");
        Directory.CreateDirectory(other);
        File.WriteAllBytes(Path.Combine(other, "SN_TESTE2.ELF"), FakeElf);
        File.WriteAllText(Path.Combine(other, "title.cfg"), "title=SNES Teste 2\nboot=SN_TESTE2.ELF\nargv1=mass0:/SNES/teste.sfc\n");

        var fake = new SnesInstalled("Teste 2", other, "SN_TESTE2.ELF", done.RomPath, null);
        await Assert.ThrowsAsync<IOException>(() => SnesInstaller.RemoveAsync(fake, Stick, Saves, Known, CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(other, "title.cfg")));

        var copies = await SnesInstaller.RemoveAsync(done, Stick, Saves, Known, CancellationToken.None);
        Assert.Empty(copies);
        Assert.False(Directory.Exists(done.AppsFolder));
        Assert.True(File.Exists(done.RomPath));
        Assert.True(File.Exists(Path.ChangeExtension(done.RomPath, ".srm")));
    }

    [Fact]
    public async Task A_title_cfg_too_big_to_read_may_use_any_rom()
    {
        var done = await Install(Game("x.sfc", SnesTestRoms.LoRom("X")));
        var other = Path.Combine(Stick, "APPS", "Outro");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "title.cfg"), new string('#', 5000) + "\nargv1=mass:/SNES/x.sfc\n");
        await SnesInstaller.RemoveAsync(done, Stick, Saves, Known, CancellationToken.None);
        Assert.True(File.Exists(done.RomPath));
    }

    [Fact]
    public async Task A_file_left_in_the_folder_keeps_it()
    {
        var done = await Install(Game("x.sfc", SnesTestRoms.LoRom("X")));
        File.WriteAllText(Path.Combine(done.AppsFolder, "notas.txt"), "meu");
        await SnesInstaller.RemoveAsync(done, Stick, Saves, Known, CancellationToken.None);
        Assert.Equal(new[] { "notas.txt" }, Directory.GetFiles(done.AppsFolder).Select(f => Path.GetFileName(f)).ToArray());
    }

    [Fact]
    public async Task SnesOnStick_reads_what_was_written()
    {
        var done = await Install(Game("EarthBound (USA).sfc", SnesTestRoms.HiRom("EARTH BOUND")));
        var game = Assert.Single(SnesOnStick.Read(Stick, Known));
        Assert.Equal(done with { HasCover = false }, game with { HasCover = false });
        Assert.Equal(65536, game.RomBytes);
        Assert.Empty(SnesOnStick.Read(Stick, new HashSet<string> { new string('0', 64) }));
    }

    [Fact]
    public async Task The_simple_mode_writes_only_the_rom_in_the_emulator_folder()
    {
        var bytes = SnesTestRoms.LoRom("SIMPLES");
        var path = await SnesInstaller.InstallSimpleAsync(Game("Simples (USA).sfc", bytes), Stick, CancellationToken.None);
        Assert.Equal(Path.Combine(Stick, "snes9x", "roms", "Simples_USA.sfc"), path);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(Stick, "APPS")));
        Assert.Equal(path, await SnesInstaller.InstallSimpleAsync(Game("Simples (USA).sfc", bytes), Stick, CancellationToken.None));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    /// <summary>A file that fills the stick at the first write.</summary>
    private sealed class FullStream(string path) : FileStream(path, FileMode.CreateNew)
    {
        private static IOException Full() => new("There is not enough space on the disk.", unchecked((int)0x80070070));
        public override void Write(byte[] buffer, int offset, int count) => throw Full();
        public override void Write(ReadOnlySpan<byte> buffer) => throw Full();
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => throw Full();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => throw Full();
    }

    [Fact]
    public async Task A_game_the_drive_did_not_keep_leaves_nothing()
    {
        PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = path => { var b = File.ReadAllBytes(path); b[0] ^= 0xFF; return new MemoryStream(b); };
        try
        {
            await Assert.ThrowsAsync<PS2Kit.Core.Copy.WriteNotKeptException>(() => Install(Game("ruim.sfc", SnesTestRoms.LoRom("RUIM"))));
        }
        finally { PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = null; }
        Assert.Empty(AllFiles());
        Assert.False(Directory.Exists(Path.Combine(Stick, "APPS", "SNES - ruim")));
    }
}
