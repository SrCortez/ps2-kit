using System.Text;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

public class OldCfgUpgradeTests
{
    private static OplCfgFile Make(string text) => OplCfgFile.Parse(Encoding.ASCII.GetBytes(text));

    [Fact]
    public void Skip_videos_becomes_mode_4()
    {
        var f = Make("$GSMSkipVideos=1\r\n$Compatibility=1\r\n");
        Assert.True(OldCfgUpgrade.Needs(f));
        Assert.True(OldCfgUpgrade.Apply(f));
        Assert.Equal("9", f.Get("$Compatibility"));
        Assert.Null(f.Get("$GSMSkipVideos"));
    }

    [Fact]
    public void Skip_videos_without_compat_creates_it()
    {
        var f = Make("$GSMSkipVideos=1\r\n");
        OldCfgUpgrade.Apply(f);
        Assert.Equal("8", f.Get("$Compatibility"));
    }

    [Fact]
    public void Skip_videos_zero_is_just_removed()
    {
        var f = Make("$GSMSkipVideos=0\r\n$Compatibility=1\r\n");
        Assert.True(OldCfgUpgrade.Apply(f));
        Assert.Equal("1", f.Get("$Compatibility"));
        Assert.Null(f.Get("$GSMSkipVideos"));
    }

    [Fact]
    public void Callback_timer_is_removed()
    {
        var f = Make("$CallbackTimer=5\r\n$DMA=3\r\n");
        Assert.True(OldCfgUpgrade.Needs(f));
        Assert.True(OldCfgUpgrade.Apply(f));
        Assert.Null(f.Get("$CallbackTimer"));
        Assert.Equal("3", f.Get("$DMA"));
    }

    [Fact]
    public void High_bits_are_masked()
    {
        var f = Make("$Compatibility=193\r\n");
        Assert.True(OldCfgUpgrade.Needs(f));
        Assert.True(OldCfgUpgrade.Apply(f));
        Assert.Equal("1", f.Get("$Compatibility"));
    }

    [Fact]
    public void Current_file_needs_nothing()
    {
        var f = Make("$ConfigSource=1\r\n$Compatibility=9\r\n$VMC_0=x\r\n");
        Assert.False(OldCfgUpgrade.Needs(f));
        Assert.False(OldCfgUpgrade.Apply(f));
    }
}
