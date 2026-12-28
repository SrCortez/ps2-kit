using System.Text;
using PS2Kit.Core.Client;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.GameConfig;

public sealed class GameConfigStoreTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-gcs-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly GameConfigStore _store = new(new VmcStore(_ => 1));
    private static readonly GameCode Code = new("SLUS_215.03");

    public GameConfigStoreTests()
    {
        _root = Path.Combine(_tmp, "stick");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { /* best effort */ }
    }

    private string Cfg => Path.Combine(_root, "CFG", "SLUS_215.03.cfg");
    private string Cht => Path.Combine(_root, "CHT", "SLUS_215.03.cht");

    private void WriteCfg(string text)
    {
        Directory.CreateDirectory(Path.Combine(_root, "CFG"));
        File.WriteAllBytes(Cfg, Encoding.UTF8.GetBytes(text));
    }

    [Fact]
    public void Save_keeps_hidden_keys_of_the_real_file()
    {
        WriteCfg("$DMA=3\r\n$PadEmuSettings=256\r\nFoo=bar\r\n");
        _store.Save(_root, Code, new GameSettings { CompatModes = 1 });
        var f = OplCfgFile.Parse(File.ReadAllBytes(Cfg));
        Assert.Equal("3", f.Get("$DMA"));
        Assert.Equal("256", f.Get("$PadEmuSettings"));
        Assert.Equal("bar", f.Get("Foo"));
        Assert.Equal("1", f.Get("$Compatibility"));
        Assert.Equal("1", f.Get("$ConfigSource"));
        Assert.Equal(["$DMA", "$PadEmuSettings", "Foo"], f.Entries.Take(3).Select(e => e.Key).ToArray());
        Assert.Empty(Directory.GetFiles(_tmp, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public void Load_converts_old_skip_videos_into_mode_8_and_reports_old_keys()
    {
        WriteCfg("$GSMSkipVideos=1\r\n");
        var d = _store.Load(_root, Code);
        Assert.NotEqual(0, d.Settings.CompatModes & 8);
        Assert.True(d.HadOldKeys);
    }

    [Fact]
    public void Save_of_a_loaded_old_file_keeps_mode_8_without_opening_the_window()
    {
        WriteCfg("$GSMSkipVideos=1\r\n");
        _store.Save(_root, Code, _store.Load(_root, Code).Settings);
        var f = OplCfgFile.Parse(File.ReadAllBytes(Cfg));
        Assert.Equal("8", f.Get("$Compatibility"));
        Assert.Null(f.Get("$GSMSkipVideos"));
    }

    [Fact]
    public void Save_converts_old_keys()
    {
        WriteCfg("$GSMSkipVideos=1\r\n$CallbackTimer=5\r\n$Compatibility=0\r\n");
        _store.Save(_root, Code, new GameSettings { CompatModes = 2 });
        var f = OplCfgFile.Parse(File.ReadAllBytes(Cfg));
        Assert.Null(f.Get("$GSMSkipVideos"));
        Assert.Null(f.Get("$CallbackTimer"));
    }

    [Fact]
    public void Save_with_nothing_left_deletes_file()
    {
        _store.Save(_root, Code, new GameSettings { CompatModes = 1 });
        Assert.True(File.Exists(Cfg));
        _store.Save(_root, Code, new GameSettings());
        Assert.False(File.Exists(Cfg));
    }

    [Fact]
    public void Save_with_stick_gone_writes_nothing()
    {
        Directory.Delete(_root, true);
        var ex = Assert.Throws<StickEditException>(() => _store.Save(_root, Code, new GameSettings { CompatModes = 1 }));
        Assert.Equal(StickGameEdits.StickMissingText, ex.Message);
        Assert.Empty(Directory.GetFiles(_tmp, "*", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public void Load_missing_file_is_empty()
    {
        var d = _store.Load(_root, Code);
        Assert.False(d.Exists);
        Assert.Equal(new GameSettings(), d.Settings);
        Assert.Equal(0, d.CheatCount);
        Assert.False(d.HadOldKeys);
    }

    [Fact]
    public void Load_reads_old_key_flag()
    {
        WriteCfg("$GSMSkipVideos=1\r\n$Compatibility=0\r\n");
        var d = _store.Load(_root, Code);
        Assert.True(d.Exists);
        Assert.True(d.HadOldKeys);
    }

    [Fact]
    public void Cheats_round_trip_and_empty_deletes()
    {
        Assert.Empty(_store.LoadCheats(_root, Code).Cheats);
        var list = new List<Cheat> { new("Infinite Health", ["1234ABCD 00000001"]) };
        _store.SaveCheats(_root, Code, "Game", list);
        var back = _store.LoadCheats(_root, Code);
        Assert.Single(back.Cheats);
        Assert.Equal("Infinite Health", back.Cheats[0].Name);
        Assert.Equal(1, _store.Load(_root, Code).CheatCount);
        _store.SaveCheats(_root, Code, "Game", []);
        Assert.False(File.Exists(Cht));
    }

    private static List<Cheat> OneCheat(string code) => [new("Vida", [code])];

    [Fact]
    public void Saving_or_deleting_keeps_the_previous_file()
    {
        _store.SaveCheats(_root, Code, "Game", OneCheat("1234ABCD 00000001"));
        Assert.False(File.Exists(Cht + ".bak")); // nothing was there before
        var first = File.ReadAllBytes(Cht);

        _store.SaveCheats(_root, Code, "Game", OneCheat("1234ABCD 00000002"));
        Assert.Equal(first, File.ReadAllBytes(Cht + ".bak"));
        var second = File.ReadAllBytes(Cht);

        _store.SaveCheats(_root, Code, "Game", OneCheat("1234ABCD 00000002")); // the same again: the copy stays
        Assert.Equal(first, File.ReadAllBytes(Cht + ".bak"));

        _store.SaveCheats(_root, Code, "Game", []);
        Assert.False(File.Exists(Cht));
        Assert.Equal(second, File.ReadAllBytes(Cht + ".bak"));
        Assert.Empty(Directory.GetFiles(_tmp, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public void When_the_copy_fails_nothing_changes()
    {
        _store.SaveCheats(_root, Code, "Game", OneCheat("1234ABCD 00000001"));
        var first = File.ReadAllBytes(Cht);
        Directory.CreateDirectory(Cht + ".bak");
        foreach (var list in new[] { OneCheat("1234ABCD 00000002"), [] })
        {
            var e = Assert.Throws<StickEditException>(() => _store.SaveCheats(_root, Code, "Game", list));
            Assert.Equal(GameConfigStore.BackupFailedText, e.Message);
            Assert.Equal(first, File.ReadAllBytes(Cht));
        }
        Assert.Empty(Directory.GetFiles(_tmp, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public void Comments_of_the_user_file_survive_an_edit_and_go_away_with_the_codes()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Cht)!);
        File.WriteAllText(Cht, "Vida\n// by Fulano\n1234ABCD 00000001 // energia\n");
        var c = _store.LoadCheats(_root, Code).Cheats.Single();

        _store.SaveCheats(_root, Code, "Game", [c with { Codes = [.. c.Codes, "1234ABCD 00000009"] }]);
        var text = File.ReadAllText(Cht);
        Assert.Contains("Vida\r\n// by Fulano\r\n1234ABCD 00000001 // energia\r\n1234ABCD 00000009\r\n", text);

        _store.SaveCheats(_root, Code, "Game", [c with { Codes = ["55555555 00000001"] }]);
        Assert.DoesNotContain("Fulano", File.ReadAllText(Cht));
    }

    [Fact]
    public void Cheats_problem_is_refused_without_writing()
    {
        var bad = new List<Cheat> { new("", ["zz"]) };
        Assert.NotNull(CheatFile.Problem(bad));
        var ex = Assert.Throws<StickEditException>(() => _store.SaveCheats(_root, Code, "Game", bad));
        Assert.Equal(CheatFile.Problem(bad), ex.Message);
        Assert.False(File.Exists(Cht));
        Assert.False(Directory.Exists(Path.Combine(_root, "CHT")));
    }

    [Fact]
    public void FindOld_and_UpgradeAll()
    {
        WriteCfg("$GSMSkipVideos=1\r\n");
        File.WriteAllBytes(Path.Combine(_root, "CFG", "SLUS_200.00.cfg"), Encoding.UTF8.GetBytes("$Compatibility=1\r\n"));
        File.WriteAllBytes(Path.Combine(_root, "CFG", "junk.cfg"), Encoding.UTF8.GetBytes("$Compatibility=255\r\n"));
        var old = _store.FindOld(_root);
        Assert.Equal([Code], old);
        Assert.Equal(1, _store.UpgradeAll(_root, old));
        Assert.Empty(_store.FindOld(_root));
        Assert.Equal(0, _store.UpgradeAll(_root, old));
    }

    [Fact]
    public void Remove_deletes_the_cfg()
    {
        WriteCfg("$Compatibility=1\r\n");
        _store.Remove(_root, Code);
        Assert.False(File.Exists(Cfg));
        _store.Remove(_root, Code);
    }

    [Fact]
    public void A_setting_the_drive_did_not_keep_is_refused_and_the_old_file_stays()
    {
        WriteCfg("$Compatibility=2\r\n");
        var before = File.ReadAllBytes(Cfg);
        PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = path => { var b = File.ReadAllBytes(path); b[0] ^= 0xFF; return new MemoryStream(b); };
        try
        {
            var e = Assert.Throws<StickEditException>(() => _store.Save(_root, Code, new GameSettings { CompatModes = 1 }));
            Assert.Equal(PS2Kit.Core.Copy.WriteNotKeptException.Text, e.Message);
        }
        finally { PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = null; }
        Assert.Equal(before, File.ReadAllBytes(Cfg));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "CFG"), "*.part"));
    }
}
