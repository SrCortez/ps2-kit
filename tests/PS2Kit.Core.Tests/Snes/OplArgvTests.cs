using PS2Kit.Core.Apps;
using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

public sealed class OplArgvTests
{
    private static StickApp App(string title, AppState state, string? id, string boot = "OPNPS2LD.ELF") =>
        new(title, @"E:\APPS\" + title, boot, state, id, null, null, null, null);

    [Theory]
    [InlineData(AppState.UpToDate)]
    [InlineData(AppState.NewerThanTested)]
    public void The_kits_opl_up_to_date_is_ready(AppState state) =>
        Assert.Equal(OplArgvState.Ready, OplArgv.Check([App("Open PS2 Loader", state, "opl")]));

    [Fact]
    public void An_old_opl_of_the_kit_is_unknown() =>
        Assert.Equal(OplArgvState.OplUnknown, OplArgv.Check([App("Open PS2 Loader", AppState.UpdateAvailable, "opl")]));

    [Theory]
    [InlineData(AppState.OwnApp, null)]
    [InlineData(AppState.UnknownVersion, "opl")]
    public void The_persons_own_opl_is_unknown(AppState state, string? id) =>
        Assert.Equal(OplArgvState.OplUnknown, OplArgv.Check([App("OPL", state, id)]));

    [Fact]
    public void Without_opl_it_is_missing()
    {
        Assert.Equal(OplArgvState.OplMissing, OplArgv.Check([]));
        Assert.Equal(OplArgvState.OplMissing, OplArgv.Check([App("wLaunchELF", AppState.UpToDate, "wlaunchelf", "BOOT.ELF")]));
    }

    [Fact]
    public void The_texts_say_what_to_do()
    {
        Assert.Contains("instale o Open PS2 Loader", OplArgv.MissingText);
        Assert.Contains("Modo simples", OplArgv.MissingText);
        Assert.Contains("atualize o Open PS2 Loader", OplArgv.UnknownText);
        Assert.Contains("Modo simples", OplArgv.UnknownText);
        Assert.Null(OplArgv.TextOf(OplArgvState.Ready));
        Assert.Equal(OplArgv.UnknownText, OplArgv.TextOf(OplArgvState.OplUnknown));
    }
}
