using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

public sealed class SnesSavesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-snessaves-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "stick");
    private string Backup => SnesSaves.BackupDir(Path.Combine(_dir, "dados"));
    private static readonly DateTime When = new(2026, 12, 17, 9, 8, 7);

    public SnesSavesTests() => Directory.CreateDirectory(Path.Combine(Stick, "SNES"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private SnesInstalled Game(string title, string rom, byte[]? save = null)
    {
        var romPath = Path.Combine(Stick, "SNES", rom);
        File.WriteAllBytes(romPath, [1, 2, 3]);
        if (save is not null) File.WriteAllBytes(Path.ChangeExtension(romPath, ".srm"), save);
        return new SnesInstalled(title, Path.Combine(Stick, "APPS", "SNES - " + title), "SN_X.ELF", romPath,
            save is null ? null : Path.ChangeExtension(romPath, ".srm"));
    }

    [Fact]
    public void The_folder_is_beside_the_program_data()
    {
        Assert.Equal(Path.Combine(_dir, "dados", "saves-snes"), Backup);
    }

    [Fact]
    public void Backup_copies_each_srm_with_name_and_date()
    {
        var copies = SnesSaves.Backup([Game("Zelda: A Link", "zelda.sfc", [7, 7]), Game("Mario", "mario.sfc", [8])], Backup, When);
        Assert.Equal(["Zelda A Link - 2026-12-17 09-08-07 - zelda.srm", "Mario - 2026-12-17 09-08-07 - mario.srm"],
            copies.Select(c => Path.GetFileName(c)!).ToArray());
        Assert.Equal([7, 7], File.ReadAllBytes(copies[0]));
    }

    [Fact]
    public void Backup_never_overwrites_an_earlier_copy()
    {
        var game = Game("Mario", "mario.sfc", [1]);
        var first = Assert.Single(SnesSaves.Backup([game], Backup, When));
        File.WriteAllBytes(Path.ChangeExtension(game.RomPath, ".srm"), [2]);
        var second = Assert.Single(SnesSaves.Backup([game], Backup, When));
        Assert.NotEqual(first, second);
        Assert.Equal([1], File.ReadAllBytes(first));
        Assert.Equal([2], File.ReadAllBytes(second));
    }

    [Fact]
    public void Restore_keeps_the_current_srm_before_replacing()
    {
        var game = Game("Mario", "mario.sfc", [5, 5, 5]);
        var old = Path.Combine(_dir, "guardado.srm");
        File.WriteAllBytes(old, [9]);

        var kept = SnesSaves.Restore(old, game, Backup, When);

        Assert.Equal([5, 5, 5], File.ReadAllBytes(kept!));
        Assert.Equal([9], File.ReadAllBytes(Path.ChangeExtension(game.RomPath, ".srm")));
        Assert.Empty(Directory.GetFiles(Path.Combine(Stick, "SNES"), "*.part"));
    }

    [Fact]
    public void Restore_without_save_on_the_stick_writes_the_snes9x_name()
    {
        var game = Game("Mario", "mario.sfc");
        var old = Path.Combine(_dir, "guardado.srm");
        File.WriteAllBytes(old, [4]);
        Assert.Null(SnesSaves.Restore(old, game, Backup, When));
        Assert.Equal([4], File.ReadAllBytes(Path.Combine(Stick, "SNES", "mario.srm")));
    }

    [Fact]
    public void Restore_refuses_what_is_not_a_save()
    {
        var game = Game("Mario", "mario.sfc", [1]);
        var huge = Path.Combine(_dir, "grande.srm");
        using (var f = File.Create(huge)) f.SetLength(SnesSaves.MaxSaveBytes + 1);
        Assert.Throws<IOException>(() => SnesSaves.Restore(huge, game, Backup, When));
        Assert.Equal([1], File.ReadAllBytes(Path.ChangeExtension(game.RomPath, ".srm")));
    }

    [Fact]
    public void A_game_without_save_is_skipped()
    {
        Assert.Empty(SnesSaves.Backup([Game("Sem save", "sem.sfc")], Backup, When));
    }
}
