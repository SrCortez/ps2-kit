using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Games;

public sealed class SystemCnfTests
{
    [Theory]
    [InlineData("BOOT = cdrom:\\SLUS_007.94;1\r\nTCB = 4\r\n", "SLUS_007.94")]
    [InlineData("boot=cdrom:\\slus_007.94;1\n", "SLUS_007.94")]
    [InlineData("BOOT\t=\tcdrom:\\SCES_012.34", "SCES_012.34")]
    public void ParseBootPs1(string cnf, string expected) =>
        Assert.Equal(expected, SystemCnf.ParseBoot(cnf)!.Value.Value);

    [Fact]
    public void ParseBootPs1IgnoresBoot2AndMissingCode()
    {
        Assert.Null(SystemCnf.ParseBoot("BOOT2 = cdrom0:\\SLUS_203.12;1"));
        Assert.Null(SystemCnf.ParseBoot("BOOT = cdrom:\\GAME.EXE;1"));
        Assert.Null(SystemCnf.ParseBoot("TCB = 4"));
    }
}
