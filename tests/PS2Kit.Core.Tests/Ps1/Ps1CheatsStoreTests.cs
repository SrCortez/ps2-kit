using System.Text;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1CheatsStoreTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-ps1cheats-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_tmp, "pendrive");
    private string Pops => Path.Combine(Root, "POPS");

    public Ps1CheatsStoreTests() => Directory.CreateDirectory(Pops);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private static readonly Ps1Settings Smooth = Ps1Settings.Empty with { Smooth = true };

    /// <summary>The VCDs of a game, each with its folder and memory card, as the installer leaves them.</summary>
    private InstalledGame Game(string name, int discs = 1)
    {
        for (var n = 1; n <= discs; n++)
        {
            var stem = discs == 1 ? name : $"D{n}_{name}";
            File.WriteAllBytes(Path.Combine(Pops, stem + ".VCD"), new byte[100]);
            Directory.CreateDirectory(Path.Combine(Pops, stem));
            if (n == 1) File.WriteAllBytes(Path.Combine(Pops, stem, "SLOT0.VMC"), [1, 2, 3]);
        }
        return Ps1OnStick.Scan(Root).Single(g => g.Title == name);
    }

    private string Cheats(string stem) => Path.Combine(Pops, stem, "CHEATS.TXT");

    [Fact]
    public void No_file_is_empty()
    {
        var c = Ps1CheatsStore.Load(Root, Game("Crash"));
        Assert.Equal(new Ps1Config(Ps1Settings.Empty, false, false, false), c);
    }

    [Fact]
    public void Load_reads_the_file_of_disc_1()
    {
        var g = Game("Crash");
        File.WriteAllText(Cheats("Crash"), "$SAFEMODE\r\n$HDTVFIX\r\n// nota\r\n");
        Assert.Equal(Ps1Settings.Empty with { HdTvFix = true, Other = "// nota" }, Ps1CheatsStore.Load(Root, g).Settings);
    }

    [Fact]
    public void Save_writes_crlf_without_bom()
    {
        var g = Game("Crash");
        Ps1CheatsStore.Save(Root, g, Smooth with { Other = "// ção" });
        Assert.Equal(Encoding.UTF8.GetBytes("$SAFEMODE\r\n$SMOOTH\r\n// ção\r\n"), File.ReadAllBytes(Cheats("Crash")));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Save_keeps_the_line_ending_of_the_file(string end)
    {
        var g = Game("Crash");
        File.WriteAllText(Cheats("Crash"), "$SAFEMODE" + end + "// a" + end);
        Ps1CheatsStore.Save(Root, g, Ps1CheatsStore.Load(Root, g).Settings with { Smooth = true });
        Assert.Equal("$SAFEMODE" + end + "$SMOOTH" + end + "// a" + end, File.ReadAllText(Cheats("Crash")));
    }

    [Fact]
    public void Save_keeps_latin1_when_the_file_was_latin1()
    {
        var g = Game("Crash");
        File.WriteAllBytes(Cheats("Crash"), Encoding.Latin1.GetBytes("// configuração\r\n"));
        var loaded = Ps1CheatsStore.Load(Root, g).Settings;
        Assert.Equal("// configuração", loaded.Other);

        Ps1CheatsStore.Save(Root, g, loaded with { Smooth = true });

        Assert.Equal(Encoding.Latin1.GetBytes("$SAFEMODE\r\n$SMOOTH\r\n// configuração\r\n"), File.ReadAllBytes(Cheats("Crash")));
    }

    [Fact]
    public void Latin1_turns_utf8_when_a_letter_does_not_fit()
    {
        var g = Game("Crash");
        File.WriteAllBytes(Cheats("Crash"), Encoding.Latin1.GetBytes("// configuração\r\n"));
        Ps1CheatsStore.Save(Root, g, Ps1Settings.Empty with { Other = "// configuração €" });
        Assert.Equal(Encoding.UTF8.GetBytes("// configuração €\r\n"), File.ReadAllBytes(Cheats("Crash")));   // only the free field changed: no $SAFEMODE added
    }

    [Fact]
    public void Three_discs_get_the_same_file()
    {
        var g = Game("FF7", 3);
        Ps1CheatsStore.Save(Root, g, Smooth);
        var expected = Encoding.UTF8.GetBytes("$SAFEMODE\r\n$SMOOTH\r\n");
        foreach (var n in new[] { 1, 2, 3 }) Assert.Equal(expected, File.ReadAllBytes(Cheats($"D{n}_FF7")));
        var c = Ps1CheatsStore.Load(Root, g);
        Assert.False(c.OptionsDiffer);
        Assert.False(c.LinesDiffer);
    }

    [Fact]
    public void Different_discs_are_reported()
    {
        var g = Game("FF7", 2);
        File.WriteAllText(Cheats("D1_FF7"), "$SAFEMODE\r\n$SMOOTH\r\n");
        var c = Ps1CheatsStore.Load(Root, g);
        Assert.True(c.OptionsDiffer);
        Assert.False(c.LinesDiffer);
        Assert.True(c.Settings.Smooth);

        File.WriteAllText(Cheats("D2_FF7"), "$SMOOTH // do disco 2\r\n// nota\r\n");
        c = Ps1CheatsStore.Load(Root, g);
        Assert.False(c.OptionsDiffer);
        Assert.True(c.LinesDiffer);
    }

    [Fact]
    public void Each_disc_keeps_its_own_lines_and_gets_the_options()
    {
        var g = Game("FF7", 2);
        File.WriteAllText(Cheats("D1_FF7"), "$SAFEMODE\r\n// disco 1\r\n");
        File.WriteAllText(Cheats("D2_FF7"), "$SAFEMODE\n$HDTVFIX\n$80012345 0001\n");
        var c = Ps1CheatsStore.Load(Root, g);
        Assert.True(c.OptionsDiffer);
        Assert.True(c.LinesDiffer);

        Ps1CheatsStore.Save(Root, g, c.Settings with { Smooth = true, Other = "// disco 1, editado" });

        Assert.Equal("$SAFEMODE\r\n$SMOOTH\r\n// disco 1, editado\r\n", File.ReadAllText(Cheats("D1_FF7")));
        Assert.Equal("$SAFEMODE\n$SMOOTH\n$80012345 0001\n", File.ReadAllText(Cheats("D2_FF7")));
    }

    [Fact]
    public void Equal_lines_are_edited_on_every_disc()
    {
        var g = Game("FF7", 2);
        File.WriteAllText(Cheats("D1_FF7"), "$SAFEMODE\r\n// nota\r\n");
        File.WriteAllText(Cheats("D2_FF7"), "$SAFEMODE\r\n$HDTVFIX\r\n// nota\r\n");
        var c = Ps1CheatsStore.Load(Root, g);
        Assert.False(c.LinesDiffer);

        Ps1CheatsStore.Save(Root, g, c.Settings with { Other = "// nota nova" });

        Assert.Equal("$SAFEMODE\r\n// nota nova\r\n", File.ReadAllText(Cheats("D1_FF7")));
        Assert.Equal("$SAFEMODE\r\n// nota nova\r\n", File.ReadAllText(Cheats("D2_FF7")));
    }

    [Fact]
    public void Global_file_is_reported_and_never_touched()
    {
        var g = Game("Crash");
        var global = Path.Combine(Pops, "CHEATS.TXT");
        File.WriteAllText(global, "$SAFEMODE\r\n");
        var stamp = File.GetLastWriteTimeUtc(global);

        Assert.True(Ps1CheatsStore.Load(Root, g).HasGlobal);
        Ps1CheatsStore.Save(Root, g, Smooth);
        Ps1CheatsStore.Save(Root, g, Ps1Settings.Empty);

        Assert.Equal("$SAFEMODE\r\n", File.ReadAllText(global));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(global));
        Assert.False(File.Exists(global + ".bak"));
    }

    [Fact]
    public void A_vcd_without_a_name_never_reaches_the_global_file()
    {
        File.WriteAllBytes(Path.Combine(Pops, ".VCD"), new byte[100]);
        var g = Assert.Single(Ps1OnStick.Scan(Root));

        Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth));

        Assert.False(File.Exists(Path.Combine(Pops, "CHEATS.TXT")));
    }

    [Fact]
    public void Previous_file_becomes_bak()
    {
        var g = Game("Crash");
        File.WriteAllText(Cheats("Crash"), "$SAFEMODE\r\n$HDTVFIX\r\n");
        Ps1CheatsStore.Save(Root, g, Smooth);
        Assert.Equal("$SAFEMODE\r\n$HDTVFIX\r\n", File.ReadAllText(Cheats("Crash") + ".bak"));
        Assert.Equal("$SAFEMODE\r\n$SMOOTH\r\n", File.ReadAllText(Cheats("Crash")));
        Assert.False(File.Exists(Cheats("Crash") + ".part"));
    }

    [Fact]
    public void The_bak_keeps_the_first_file()
    {
        var g = Game("Crash");
        File.WriteAllText(Cheats("Crash"), "// feito à mão\r\n$HDTVFIX\r\n");

        Ps1CheatsStore.Save(Root, g, Ps1CheatsStore.Load(Root, g).Settings with { Smooth = true });
        Ps1CheatsStore.Save(Root, g, Ps1CheatsStore.Load(Root, g).Settings with { Smooth = false, FixImage = true });

        Assert.Equal("// feito à mão\r\n$HDTVFIX\r\n", File.ReadAllText(Cheats("Crash") + ".bak"));
    }

    [Fact]
    public void Nothing_left_deletes_the_file_and_keeps_bak()
    {
        var g = Game("FF7", 2);
        Ps1CheatsStore.Save(Root, g, Smooth);
        Ps1CheatsStore.Save(Root, g, Ps1Settings.Empty);
        foreach (var stem in new[] { "D1_FF7", "D2_FF7" })
        {
            Assert.False(File.Exists(Cheats(stem)));
            Assert.Equal("$SAFEMODE\r\n$SMOOTH\r\n", File.ReadAllText(Cheats(stem) + ".bak"));
        }
    }

    [Fact]
    public void Same_content_writes_nothing()
    {
        var g = Game("Crash");
        File.WriteAllText(Cheats("Crash"), "$SAFEMODE\r\n$SMOOTH\r\n");
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Cheats("Crash"), old);

        Ps1CheatsStore.Save(Root, g, Smooth);

        Assert.Equal(old, File.GetLastWriteTimeUtc(Cheats("Crash")));
        Assert.False(File.Exists(Cheats("Crash") + ".bak"));
    }

    [Fact]
    public void Backup_failure_changes_nothing()
    {
        var g = Game("FF7", 2);
        File.WriteAllText(Cheats("D1_FF7"), "$SAFEMODE\r\n$HDTVFIX\r\n");
        File.WriteAllText(Cheats("D2_FF7"), "$SAFEMODE\r\n$HDTVFIX\r\n");
        Directory.CreateDirectory(Cheats("D2_FF7") + ".bak");   // the copy of disc 2 cannot be written

        var e = Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth));

        Assert.Equal("Não consegui guardar a cópia da configuração antiga, então não mudei nada. Confira se o pendrive tem espaço e não está travado para escrita.", e.Message);
        Assert.Equal("$SAFEMODE\r\n$HDTVFIX\r\n", File.ReadAllText(Cheats("D1_FF7")));
        Assert.Equal("$SAFEMODE\r\n$HDTVFIX\r\n", File.ReadAllText(Cheats("D2_FF7")));
        Assert.False(File.Exists(Cheats("D1_FF7") + ".bak"));   // the copy made in this try is taken back
    }

    [Fact]
    public void Backup_failure_keeps_an_older_bak()
    {
        var g = Game("FF7", 2);
        File.WriteAllText(Cheats("D1_FF7"), "$SAFEMODE\r\n$HDTVFIX\r\n");
        File.WriteAllText(Cheats("D1_FF7") + ".bak", "// o primeiro\r\n");
        File.WriteAllText(Cheats("D2_FF7"), "$SAFEMODE\r\n$HDTVFIX\r\n");
        Directory.CreateDirectory(Cheats("D2_FF7") + ".bak");

        Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth));

        Assert.Equal("// o primeiro\r\n", File.ReadAllText(Cheats("D1_FF7") + ".bak"));
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    public void Utf16_is_read_and_written_back_in_utf16(string name)
    {
        var encoding = Encoding.GetEncoding(name);
        var g = Game("Crash");
        File.WriteAllBytes(Cheats("Crash"), [.. encoding.GetPreamble(), .. encoding.GetBytes("// ção\r\n")]);

        var loaded = Ps1CheatsStore.Load(Root, g).Settings;
        Assert.Equal("// ção", loaded.Other);
        Ps1CheatsStore.Save(Root, g, loaded with { Smooth = true });

        Assert.Equal([.. encoding.GetPreamble(), .. encoding.GetBytes("$SAFEMODE\r\n$SMOOTH\r\n// ção\r\n")], File.ReadAllBytes(Cheats("Crash")));
    }

    [Fact]
    public void A_text_that_is_not_understood_is_refused_and_untouched()
    {
        var g = Game("Crash");
        var bytes = Encoding.Unicode.GetBytes("$SMOOTH\r\n");   // UTF-16 without its mark
        File.WriteAllBytes(Cheats("Crash"), bytes);

        var e = Assert.Throws<StickEditException>(() => Ps1CheatsStore.Load(Root, g));
        Assert.Equal("O CHEATS.TXT deste jogo (pasta POPS\\Crash) não está num formato de texto que eu entenda. Abra-o no Bloco de Notas, salve como UTF-8 e tente de novo; não mudei nada.", e.Message);
        Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth));
        Assert.Equal(bytes, File.ReadAllBytes(Cheats("Crash")));
        Assert.False(File.Exists(Cheats("Crash") + ".bak"));
    }

    [Fact]
    public void Too_big_on_another_disc_is_refused()
    {
        var g = Game("FF7", 2);
        File.WriteAllBytes(Cheats("D2_FF7"), new byte[Ps1CheatsFile.MaxBytes + 1]);

        var e = Assert.Throws<StickEditException>(() => Ps1CheatsStore.Load(Root, g));
        Assert.Contains("POPS\\D2_FF7", e.Message);
        Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth));
        Assert.False(File.Exists(Cheats("D1_FF7")));
        Assert.Equal(Ps1CheatsFile.MaxBytes + 1, new FileInfo(Cheats("D2_FF7")).Length);
    }

    [Fact]
    public void One_disc_failing_is_named()
    {
        var g = Game("FF7", 3);
        Directory.CreateDirectory(Cheats("D2_FF7"));   // a folder where the file of disc 2 should go

        var e = Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth));

        Assert.Equal("Gravei a configuração, menos no disco 2. Confira o pendrive e salve de novo.", e.Message);
        Assert.True(File.Exists(Cheats("D1_FF7")));
        Assert.True(File.Exists(Cheats("D3_FF7")));   // the next disc is still written
        Assert.False(File.Exists(Path.Combine(Pops, "D2_FF7", "CHEATS.TXT.part")));
    }

    [Fact]
    public void Every_disc_failing_is_no_success_at_all()
    {
        var g = Game("Crash");
        Directory.CreateDirectory(Cheats("Crash"));

        var e = Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth));

        Assert.DoesNotContain("Gravei", e.Message);
    }

    [Fact]
    public void Too_big_is_refused()
    {
        var g = Game("Crash");
        File.WriteAllBytes(Cheats("Crash"), new byte[Ps1CheatsFile.MaxBytes + 1]);

        var e = Assert.Throws<StickEditException>(() => Ps1CheatsStore.Load(Root, g));

        Assert.Equal("O CHEATS.TXT deste jogo é grande demais para ser de configuração. Confira o arquivo na pasta POPS\\Crash do pendrive; não mudei nada.", e.Message);
    }

    [Fact]
    public void Missing_game()
    {
        var g = Game("Crash");
        File.Delete(Path.Combine(Pops, "Crash.VCD"));
        Assert.Equal(StickGameEdits.MissingGameText, Assert.Throws<StickEditException>(() => Ps1CheatsStore.Load(Root, g)).Message);
        Assert.Equal(StickGameEdits.MissingGameText, Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth)).Message);
    }

    [Fact]
    public void Missing_stick()
    {
        var g = Game("Crash");
        Directory.Delete(Root, true);
        Assert.Equal(StickGameEdits.StickMissingText, Assert.Throws<StickEditException>(() => Ps1CheatsStore.Load(Root, g)).Message);
        Assert.Equal(StickGameEdits.StickMissingText, Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth)).Message);
    }

    [Fact]
    public void A_setting_that_cannot_be_saved_is_refused()
    {
        var g = Game("Crash");
        var e = Assert.Throws<StickEditException>(() => Ps1CheatsStore.Save(Root, g, Smooth with { Sound = null }));
        Assert.Contains("mais de um modo", e.Message);
        Assert.False(File.Exists(Cheats("Crash")));
    }

    [Fact]
    public void Memory_cards_are_untouched()
    {
        var g = Game("Crash");
        var vmc = Path.Combine(Pops, "Crash", "SLOT0.VMC");
        var stamp = File.GetLastWriteTimeUtc(vmc);

        Ps1CheatsStore.Save(Root, g, Smooth);
        Ps1CheatsStore.Save(Root, g, Ps1Settings.Empty);

        Assert.Equal([1, 2, 3], File.ReadAllBytes(vmc));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(vmc));
        Assert.Equal(["CHEATS.TXT.bak", "SLOT0.VMC"], Directory.GetFiles(Path.Combine(Pops, "Crash")).Select(Path.GetFileName).Order());
    }
}
