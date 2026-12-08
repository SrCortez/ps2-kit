using PS2Kit.Core.Apps;

namespace PS2Kit.Core.Tests.Apps;

public class AppRecipesTests
{
    [Fact]
    public void Default_recipes_load_with_the_four_ids()
    {
        var set = AppRecipeSet.LoadDefault();
        Assert.Equal(["opl", "opl-lang", "wlaunchelf", "cheatdevice"], set.Apps.Select(a => a.Id).ToArray());
        var cheat = set.Get("cheatdevice");
        Assert.Equal(1699985, cheat.Size);
        Assert.Equal("3B3D8DA8247A099EE3200F46F78BB556019FD31F197144C819915188E30B7F84", cheat.Sha256);
        Assert.Equal(AppKind.Language, set.Get("opl-lang").Kind);
        Assert.Equal("mass:APPS/OPL/OPNPS2LD.ELF", cheat.Ini!.Value);
    }

    [Fact]
    public void Release_urls_use_the_latest_tag()
    {
        foreach (var a in AppRecipeSet.LoadDefault().Apps.Where(a => a.ReleaseApi is not null))
            Assert.EndsWith("/releases/tags/latest", a.ReleaseApi);
    }
}
