using PS2Kit.Core.Apps;

namespace PS2Kit.Core.Tests.Apps;

public class AppRecipesTests
{
    [Fact]
    public void Default_recipes_load_in_the_catalog_order()
    {
        var set = AppRecipeSet.LoadDefault();
        Assert.Equal(["opl", "opl-lang", "opl-lang-es", "wlaunchelf", "wlaunchelf-isr", "nhddl", "neutrino", "cheatdevice", "snes9x"], set.Apps.Select(a => a.Id).ToArray());
        var cheat = set.Get("cheatdevice");
        Assert.Equal(1699985, cheat.Size);
        Assert.Equal("3B3D8DA8247A099EE3200F46F78BB556019FD31F197144C819915188E30B7F84", cheat.Sha256);
        Assert.Equal(AppKind.Language, set.Get("opl-lang").Kind);
        // Spanish is the same package of the OPL project, checked the same way: only the files taken from it change.
        var (pt, es) = (set.Get("opl-lang"), set.Get("opl-lang-es"));
        Assert.Equal(pt with { Id = es.Id, Title = es.Title, Files = es.Files }, es with { Files = es.Files });
        Assert.Equal([OplLanguage.Spanish.LngFile, OplLanguage.Spanish.FontFile], es.Files);
        Assert.Equal([OplLanguage.Portuguese.LngFile, OplLanguage.Portuguese.FontFile], pt.Files);
        Assert.Equal(OplLanguage.Spanish, OplLanguage.For("es"));
        Assert.Equal(OplLanguage.Portuguese, OplLanguage.For("pt"));
        Assert.Equal(OplLanguage.Portuguese, OplLanguage.For("en"));
        Assert.True(OplLanguage.Offered("pt"));
        Assert.True(OplLanguage.Offered("es"));
        Assert.False(OplLanguage.Offered("en"));   // the OPL already starts in English
        Assert.Equal("opl-lang", OplLanguage.Current.RecipeId);   // the tests run in Portuguese
        Assert.Equal("mass:APPS/OPL/OPNPS2LD.ELF", cheat.Ini!.Value);
    }

    [Fact]
    public void Release_urls_use_the_latest_tag()
    {
        foreach (var a in AppRecipeSet.LoadDefault().Apps.Where(a => a.ReleaseApi is not null))
            Assert.EndsWith("/releases/tags/latest", a.ReleaseApi);
    }

    [Fact]
    public void Isr_recipe_boots_the_very_file_it_downloads()
    {
        // AppCenter.VersionsOf recognises a loose file by its checksum only when Asset and Boot have the same name.
        var set = AppRecipeSet.LoadDefault();
        var isr = set.Get("wlaunchelf-isr");
        Assert.Equal(AppKind.App, isr.Kind);
        Assert.Equal(isr.Asset, isr.Boot);
        Assert.Equal([isr.Asset], isr.Files);
        Assert.Equal("BOOT-EXFAT.ELF", isr.Asset);
        Assert.NotEqual(set.Get("wlaunchelf").Folder, isr.Folder, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(356052, isr.Tested!.Size);
        Assert.Equal("2254D5684904D42088421FC6EF6CF46299FAA8C85E5764A3789DE7108180A6D7", isr.Tested.Sha256);
    }

    [Fact]
    public void App_folders_and_ids_are_unique()
    {
        var set = AppRecipeSet.LoadDefault();
        var ids = set.Apps.Select(a => a.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var folders = set.Apps.Where(a => a.Kind == AppKind.App).Select(a => a.Folder).ToList();
        Assert.Equal(folders.Count, folders.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_recipe_file_is_a_safe_path()
    {
        foreach (var recipe in AppRecipeSet.LoadDefault().Apps)
        {
            Assert.NotEmpty(recipe.Files);
            foreach (var name in recipe.Files) Assert.True(AppNames.CheckRecipePath(name) is null, $"{recipe.Id}: {name}");
        }
    }

    [Fact]
    public void Neutrino_goes_with_nhddl_and_brings_what_the_usb_mode_needs()
    {
        var set = AppRecipeSet.LoadDefault();
        var nhddl = set.Get("nhddl");
        var neutrino = set.Get(nhddl.With!);
        Assert.Equal("neutrino", neutrino.Id);
        Assert.Equal(AppKind.Part, neutrino.Kind);
        Assert.Equal(nhddl.Folder, neutrino.Folder);
        Assert.Null(neutrino.Boot);
        Assert.Equal(["nhddl.elf"], nhddl.Files);
        Assert.Equal("nhddl.elf", nhddl.Boot);
        Assert.Equal("nhddl", nhddl.Leftover!.Folder);
        foreach (var f in new[] { "neutrino.elf", "version.txt", "config/system.toml", "config/compat.toml", "config/bsd-usb.toml", "config/i_bdm.toml",
            "config/bsdfs-exfat.toml", "config/emu-dvd-file.toml", "modules/ee_core.elf", "modules/usbmass_bd_mini.irx", "modules/bdmfs_fatfs.irx" })
            Assert.Contains(f, neutrino.Files);
        // The whole package as listed on 17/12/2026, without README.md and the PC program udpfs_server/.
        Assert.Equal(68, neutrino.Files.Count);
        Assert.Equal(27, neutrino.Files.Count(f => f.StartsWith("config/", StringComparison.Ordinal) && f.EndsWith(".toml", StringComparison.Ordinal)));
        Assert.Equal(39, neutrino.Files.Count(f => f.StartsWith("modules/", StringComparison.Ordinal)));
        Assert.DoesNotContain(neutrino.Files, f => f.StartsWith("udpfs_server", StringComparison.OrdinalIgnoreCase) || f == "README.md");
    }

    [Fact]
    public void Nhddl_and_neutrino_are_the_pair_of_the_same_release()
    {
        var set = AppRecipeSet.LoadDefault();
        var nhddl = set.Get("nhddl");
        var neutrino = set.Get("neutrino");
        Assert.Equal("https://github.com/pcm720/nhddl/releases/download/v1.2.2/nhddl-v1.2.2.zip", nhddl.Url);
        Assert.Equal(363443, nhddl.Size);
        Assert.Equal("784469248B1767EB324DA4504C704413EA797A8C06AF564AF2AFA50529CACB04", nhddl.Sha256);
        Assert.Equal("https://github.com/pcm720/nhddl/releases/download/v1.2.2/neutrino_v1.8.0-35-g7b6e14b.7z", neutrino.Url);
        Assert.Equal(206797, neutrino.Size);
        Assert.Equal("D43289CCF1B89007FBCFB487C1BEB355D81638C3EFE90C756F1DA0EFEBE6A56E", neutrino.Sha256);
        Assert.Equal("1.2.2", nhddl.Version);
        Assert.Equal("1.8.0-35", neutrino.Version);
    }

    [Fact]
    public void Every_with_points_to_a_part()
    {
        var set = AppRecipeSet.LoadDefault();
        foreach (var app in set.Apps.Where(a => a.With is not null))
        {
            var part = set.Get(app.With!);
            Assert.Equal(AppKind.Part, part.Kind);
            Assert.Equal(app.Folder, part.Folder);
        }
        // and every part goes with exactly one app
        foreach (var part in set.Apps.Where(a => a.Kind == AppKind.Part))
            Assert.Single(set.Apps, a => part.Id.Equals(a.With, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void No_recipe_lists_the_same_file_twice()
    {
        var set = AppRecipeSet.LoadDefault();
        foreach (var recipe in set.Apps)
            Assert.Equal(recipe.Files.Count, recipe.Files.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // an app and its part write into one folder: no file of one may be a file of the other (title.cfg included)
        foreach (var app in set.Apps.Where(a => a.With is not null))
        {
            var both = app.Files.Concat(set.Get(app.With!).Files).Append("title.cfg").ToList();
            Assert.Equal(both.Count, both.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    [Fact]
    public void Fixed_recipes_have_address_size_checksum_and_version()
    {
        foreach (var recipe in AppRecipeSet.LoadDefault().Apps.Where(a => a.ReleaseApi is null))
        {
            Assert.True(ReleaseClient.IsGitHubDownload(new Uri(recipe.Url!)), recipe.Id);
            Assert.EndsWith("/" + recipe.Asset, recipe.Url);
            Assert.True(recipe.Size > 0, recipe.Id);
            Assert.Matches("^[0-9A-F]{64}$", recipe.Sha256);
            Assert.False(string.IsNullOrWhiteSpace(recipe.Version), recipe.Id);
        }
    }
}
