using System.Text;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

public class GameSettingsTests
{
    [Fact]
    public void Round_trip_all_fields()
    {
        var s = new GameSettings
        {
            CompatModes = 0x15, Vmc1 = "SLUS_123.45_0", Vmc2 = "generic_1",
            Gsm = Choice3.On, GsmMode = 10, GsmX = -5, GsmY = 7, GsmFieldFix = true,
            Cheats = Choice3.On, CheatsChoose = true,
            Genre = "Ação", Release = "2004", Developer = "Dev", Description = "Texto"
        };
        var f = new OplCfgFile();
        s.ApplyTo(f);
        var back = GameSettings.From(OplCfgFile.Parse(f.ToBytes()));
        Assert.Equal(s, back);
    }

    [Fact]
    public void Gsm_follow_on_off_map_to_keys()
    {
        var f = new OplCfgFile();
        new GameSettings { Gsm = Choice3.On, GsmMode = 10 }.ApplyTo(f);
        Assert.Equal(1, f.GetInt("$GSMSource"));
        Assert.Equal(1, f.GetInt("$EnableGSM"));
        Assert.Equal(10, f.GetInt("$GSMVMode"));
        Assert.Null(f.Get("$GSMXOffset"));

        new GameSettings { Gsm = Choice3.Off, GsmMode = 10 }.ApplyTo(f);
        Assert.Equal(1, f.GetInt("$GSMSource"));
        Assert.Null(f.Get("$EnableGSM"));
        Assert.Null(f.Get("$GSMVMode"));
        Assert.Equal(Choice3.Off, GameSettings.From(f).Gsm);

        new GameSettings().ApplyTo(f);
        Assert.Null(f.Get("$GSMSource"));
        Assert.Equal(Choice3.FollowGeneral, GameSettings.From(f).Gsm);
    }

    [Fact]
    public void Cheats_choose_sets_cheatmode_1()
    {
        var f = new OplCfgFile();
        new GameSettings { Cheats = Choice3.On, CheatsChoose = true }.ApplyTo(f);
        Assert.Equal(1, f.GetInt("$CheatsSource"));
        Assert.Equal(1, f.GetInt("$EnableCheat"));
        Assert.Equal(1, f.GetInt("$CheatMode"));
        new GameSettings { Cheats = Choice3.On }.ApplyTo(f);
        Assert.Null(f.Get("$CheatMode"));
        new GameSettings { Cheats = Choice3.Off, CheatsChoose = true }.ApplyTo(f);
        Assert.Null(f.Get("$EnableCheat"));
        Assert.Null(f.Get("$CheatMode"));
        Assert.Equal(1, f.GetInt("$CheatsSource"));
        Assert.Equal(Choice3.Off, GameSettings.From(f).Cheats);
    }

    [Fact]
    public void Config_source_1_only_when_something_set()
    {
        var f = new OplCfgFile();
        new GameSettings().ApplyTo(f);
        Assert.Null(f.Get("$ConfigSource"));

        new GameSettings { CompatModes = 1 }.ApplyTo(f);
        Assert.Equal("1", f.Get("$ConfigSource"));

        new GameSettings().ApplyTo(f);
        Assert.Null(f.Get("$ConfigSource"));
    }

    [Fact]
    public void Hidden_tuning_key_keeps_config_source()
    {
        var f = OplCfgFile.Parse(Encoding.ASCII.GetBytes("$ConfigSource=1\r\n$DMA=3\r\n"));
        new GameSettings().ApplyTo(f);
        Assert.Equal("1", f.Get("$ConfigSource"));
        Assert.Equal("3", f.Get("$DMA"));
    }

    [Fact]
    public void Compat_bits_over_0x20_are_masked()
    {
        var f = new OplCfgFile();
        new GameSettings { CompatModes = 0xFF }.ApplyTo(f);
        Assert.Equal("63", f.Get("$Compatibility"));
        Assert.Equal(0x3F, GameSettings.From(f).CompatModes);
    }

    [Fact]
    public void Info_fields_lose_line_breaks()
    {
        var f = new OplCfgFile();
        new GameSettings { Description = "a\r\nb\nc" }.ApplyTo(f);
        Assert.Equal("a  b c", f.Get("Description"));
        Assert.Null(f.Get("$ConfigSource"));
    }

    [Fact]
    public void Gsm_has_29_modes_ntsc_first()
    {
        Assert.Equal(29, GameSettings.GsmModeNames.Count);
        Assert.Equal("NTSC", GameSettings.GsmModeNames[0]);
        Assert.Equal("VGA 1280x1024p @75Hz", GameSettings.GsmModeNames[28]);
    }

    [Fact]
    public void Six_modes_with_hints()
    {
        Assert.Equal(6, GameSettings.Modes.Count);
        Assert.Equal(new[] { 1, 2, 4, 8, 16, 32 }, GameSettings.Modes.Select(m => m.Bit).ToArray());
        Assert.All(GameSettings.Modes, m => Assert.False(string.IsNullOrWhiteSpace(m.Hint)));
        Assert.Equal("Modo 4 – Pular vídeos", GameSettings.Modes[3].Name);
    }
}
