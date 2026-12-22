using System.Text;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;

namespace PS2Kit.Core.Tests.Apps;

public class AppInstallerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_dir, "stick");
    private string Pkg => Path.Combine(_dir, "pkg");
    private static AppRecipe Recipe(string id) => AppRecipeSet.LoadDefault().Get(id);

    public AppInstallerTests()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Pkg);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static byte[] Elf(string tag) => [0x7F, 0x45, 0x4C, 0x46, .. Encoding.ASCII.GetBytes(tag)];

    private AppPackage Package(AppRecipe recipe, Func<string, byte[]> content, string version = "1.2.0")
    {
        var files = new Dictionary<string, string>();
        foreach (var n in recipe.Files)
        {
            var p = Path.Combine(Pkg, recipe.Id + "-" + n);
            File.WriteAllBytes(p, content(n));
            files[n] = p;
        }
        return new AppPackage(recipe.Id, version, null, files, false);
    }

    private AppPackage OplPackage(string tag = "v1") => Package(Recipe("opl"), _ => Elf(tag));

    private static string Text(string path) => Encoding.UTF8.GetString(File.ReadAllBytes(path));

    [Fact]
    public async Task Opl_goes_to_apps_opl_with_title_cfg()
    {
        var folder = await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage(), default);

        Assert.Equal(Path.Combine(Root, "APPS", "OPL"), folder);
        Assert.Equal(Elf("v1"), File.ReadAllBytes(Path.Combine(folder, "OPNPS2LD.ELF")));
        var cfg = File.ReadAllBytes(Path.Combine(folder, "title.cfg"));
        Assert.Equal(Encoding.ASCII.GetBytes("title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n"), cfg);
        Assert.Empty(Directory.GetFiles(Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Language_goes_to_lng()
    {
        var recipe = Recipe("opl-lang");
        var pkg = Package(recipe, n => Encoding.UTF8.GetBytes("conteudo " + n));
        await AppInstaller.InstallAsync(Root, recipe, pkg, default);

        Assert.Equal("conteudo lang_Portuguese_BR.lng", Text(Path.Combine(Root, "LNG", "lang_Portuguese_BR.lng")));
        Assert.True(File.Exists(Path.Combine(Root, "LNG", "font_Portuguese_BR.ttf")));
        Assert.False(Directory.Exists(Path.Combine(Root, "APPS")));
        Assert.Empty(Directory.GetFiles(Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Cheat_device_ini_boots_the_opl()
    {
        var recipe = Recipe("cheatdevice");
        var pkg = Package(recipe, n => n == "CheatDevicePS2.ini"
            ? Encoding.UTF8.GetBytes("[CheatDevicePS2]\r\ndatabaseReadOnly = CheatDatabase.zip\r\ndatabaseReadWrite = \r\nboot1 = mass:BOOT/BOOT.ELF\r\n")
            : Elf("cd"));
        var folder = await AppInstaller.InstallAsync(Root, recipe, pkg, default);

        Assert.Equal("[CheatDevicePS2]\r\ndatabaseReadOnly = CheatDatabase.zip\r\ndatabaseReadWrite = \r\nboot1 = mass:APPS/OPL/OPNPS2LD.ELF\r\n",
            Text(Path.Combine(folder, "CheatDevicePS2.ini")));
        Assert.Equal("title=Cheat Device\nboot=cheatdevice.elf\n", Text(Path.Combine(folder, "title.cfg")));
    }

    [Fact]
    public async Task Reinstall_keeps_user_files()
    {
        var folder = await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage("v1"), default);
        File.WriteAllText(Path.Combine(folder, "meu.txt"), "meu");
        await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage("v2"), default);

        Assert.Equal("meu", File.ReadAllText(Path.Combine(folder, "meu.txt")));
        Assert.Equal(Elf("v2"), File.ReadAllBytes(Path.Combine(folder, "OPNPS2LD.ELF")));
    }

    [Fact]
    public async Task Conf_apps_gets_one_line_and_keeps_the_rest()
    {
        var conf = Path.Combine(Root, "conf_apps.cfg");
        File.WriteAllText(conf, "Outro=mass0:/APPS/X/X.ELF\r\n");
        await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage(), default);
        Assert.Equal("Outro=mass0:/APPS/X/X.ELF\r\nOpen PS2 Loader=mass0:/APPS/OPL/OPNPS2LD.ELF\r\n", Text(conf));

        await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage("v2"), default);
        Assert.Equal("Outro=mass0:/APPS/X/X.ELF\r\nOpen PS2 Loader=mass0:/APPS/OPL/OPNPS2LD.ELF\r\n", Text(conf));
    }

    [Fact]
    public async Task Conf_apps_without_final_newline_gets_a_break_first()
    {
        var conf = Path.Combine(Root, "conf_apps.cfg");
        File.WriteAllText(conf, "Outro=mass0:/APPS/X/X.ELF");
        await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage(), default);
        Assert.Equal("Outro=mass0:/APPS/X/X.ELF\r\nOpen PS2 Loader=mass0:/APPS/OPL/OPNPS2LD.ELF\r\n", Text(conf));
    }

    [Fact]
    public async Task No_conf_apps_means_none_is_created()
    {
        await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage(), default);
        Assert.False(File.Exists(Path.Combine(Root, "conf_apps.cfg")));
    }

    [Fact]
    public async Task Local_elf_is_checked_and_gets_its_folder()
    {
        var bad = Path.Combine(Pkg, "nao.elf");
        File.WriteAllText(bad, "MZ isto nao e ELF");
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => AppInstaller.InstallLocalAsync(Root, bad, "SNES Station", default));
        Assert.Equal("Este arquivo não é um programa do PS2 (ELF). Escolha outro arquivo.", e.Message);
        Assert.False(Directory.Exists(Path.Combine(Root, "APPS")));

        var elf = Path.Combine(Pkg, "snes.elf");
        File.WriteAllBytes(elf, Elf("snes"));
        var folder = await AppInstaller.InstallLocalAsync(Root, elf, "SNES Station", default);
        Assert.Equal(Path.Combine(Root, "APPS", "SNES Station"), folder);
        Assert.Equal(Elf("snes"), File.ReadAllBytes(Path.Combine(folder, "snes.elf")));
        Assert.Equal("title=SNES Station\nboot=snes.elf\n", Text(Path.Combine(folder, "title.cfg")));

        var other = Path.Combine(Pkg, "outro.elf");
        File.WriteAllBytes(other, Elf("outro"));
        var second = await AppInstaller.InstallLocalAsync(Root, other, "SNES Station", default);
        Assert.Equal(Path.Combine(Root, "APPS", "SNES Station (2)"), second);

        var again = await AppInstaller.InstallLocalAsync(Root, elf, "SNES Station", default);
        Assert.Equal(folder, again);
    }

    [Fact]
    public async Task Local_bad_name_is_refused_before_writing()
    {
        var elf = Path.Combine(Pkg, "a.elf");
        File.WriteAllBytes(elf, Elf("a"));
        var e = await Assert.ThrowsAsync<StickEditException>(() => AppInstaller.InstallLocalAsync(Root, elf, "???", default));
        Assert.Equal("Use um nome com letras ou números.", e.Message);
        Assert.False(Directory.Exists(Path.Combine(Root, "APPS")));
    }

    [Fact]
    public async Task Remove_deletes_folder_and_its_conf_line()
    {
        var conf = Path.Combine(Root, "conf_apps.cfg");
        File.WriteAllText(conf, "Outro=mass0:/APPS/X/X.ELF\r\n");
        var folder = await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage(), default);
        Assert.Contains("OPL/OPNPS2LD.ELF", Text(conf));

        var app = StickApps.Read(Root, AppRecipeSet.LoadDefault().Apps, []).Single(a => a.Folder == folder);
        AppInstaller.Remove(Root, app);

        Assert.False(Directory.Exists(folder));
        Assert.Equal("Outro=mass0:/APPS/X/X.ELF\r\n", Text(conf));
    }

    [Fact]
    public void Remove_conf_only_line_keeps_the_others()
    {
        var conf = Path.Combine(Root, "conf_apps.cfg");
        File.WriteAllText(conf, "uLE=mc0:/BOOT/BOOT2.ELF\nB=mc0:/B.ELF\n");
        var app = new StickApp("uLE", null, "mc0:/BOOT/BOOT2.ELF", AppState.OnlyInConfApps, null, null, null, null, null);
        AppInstaller.Remove(Root, app);
        Assert.Equal("B=mc0:/B.ELF\n", Text(conf));
    }

    [Fact]
    public void Remove_refuses_a_folder_outside_apps()
    {
        var outside = Path.Combine(Root, "Jogos");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "a.txt"), "a");
        var app = new StickApp("x", outside, "a.txt", AppState.OwnApp, null, null, null, null, null);
        Assert.Throws<StickEditException>(() => AppInstaller.Remove(Root, app));
        Assert.True(File.Exists(Path.Combine(outside, "a.txt")));

        var elsewhere = Path.Combine(_dir, "fora");
        Directory.CreateDirectory(elsewhere);
        Assert.Throws<StickEditException>(() => AppInstaller.Remove(Root,
            app with { Folder = elsewhere }));
        Assert.True(Directory.Exists(elsewhere));
    }

    [Fact]
    public async Task Missing_root_throws_stick_missing()
    {
        var gone = Path.Combine(_dir, "sumiu");
        var e = await Assert.ThrowsAsync<StickEditException>(() => AppInstaller.InstallAsync(gone, Recipe("opl"), OplPackage(), default));
        Assert.Equal(StickGameEdits.StickMissingText, e.Message);
        var elf = Path.Combine(Pkg, "a.elf");
        File.WriteAllBytes(elf, Elf("a"));
        var e2 = await Assert.ThrowsAsync<StickEditException>(() => AppInstaller.InstallLocalAsync(gone, elf, "Meu app", default));
        Assert.Equal(StickGameEdits.StickMissingText, e2.Message);
        var app = new StickApp("x", Path.Combine(gone, "APPS", "X"), "X.ELF", AppState.OwnApp, null, null, null, null, null);
        Assert.Equal(StickGameEdits.StickMissingText, Assert.Throws<StickEditException>(() => AppInstaller.Remove(gone, app)).Message);
        Assert.False(Directory.Exists(gone));
    }

    [Fact]
    public async Task Title_cfg_is_written_atomically_without_bom()
    {
        var folder = await AppInstaller.InstallAsync(Root, Recipe("opl"), OplPackage(), default);
        Assert.False(File.Exists(Path.Combine(folder, "title.cfg.part")));
        var bytes = File.ReadAllBytes(Path.Combine(folder, "title.cfg"));
        Assert.Equal(Encoding.UTF8.GetBytes("title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n"), bytes);

        var elf = Path.Combine(Pkg, "a.elf");
        File.WriteAllBytes(elf, Elf("a"));
        var local = await AppInstaller.InstallLocalAsync(Root, elf, "Meu Ápp", default);
        Assert.Empty(Directory.GetFiles(Root, "*.part", SearchOption.AllDirectories));
        Assert.Equal(Encoding.UTF8.GetBytes("title=Meu Ápp\nboot=a.elf\n"), File.ReadAllBytes(Path.Combine(local, "title.cfg")));
    }

    [Fact]
    public async Task Incomplete_package_writes_nothing()
    {
        var recipe = Recipe("opl-lang");
        var files = new Dictionary<string, string>();
        var p = Path.Combine(Pkg, "so-um.lng");
        File.WriteAllText(p, "x");
        files[recipe.Files[0]] = p;
        var e = await Assert.ThrowsAsync<AppDownloadException>(() =>
            AppInstaller.InstallAsync(Root, recipe, new AppPackage(recipe.Id, "1", null, files, false), default));
        Assert.Contains("incompleto", e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(Root));
    }

    [Fact]
    public async Task Local_app_file_name_on_the_stick_is_ascii_safe_but_the_title_stays_as_typed()
    {
        var elf = Path.Combine(Pkg, "Meu Jogo Ótimo.ELF");
        File.WriteAllBytes(elf, Elf("a"));

        var folder = await AppInstaller.InstallLocalAsync(Root, elf, "Meu Jogo Ótimo", default);

        Assert.True(File.Exists(Path.Combine(folder, "Meu_Jogo_Otimo.ELF")));
        Assert.Equal(Encoding.UTF8.GetBytes("title=Meu Jogo Ótimo\nboot=Meu_Jogo_Otimo.ELF\n"), File.ReadAllBytes(Path.Combine(folder, "title.cfg")));
        Assert.Single(Directory.GetFiles(folder, "*.ELF"));
    }

    [Theory]
    [InlineData("OPL")]
    [InlineData("wlaunchelf")]
    [InlineData("CheatDevice")]
    public async Task Local_app_never_reuses_a_catalog_folder(string name)
    {
        var elf = Path.Combine(Pkg, "a.elf");
        File.WriteAllBytes(elf, Elf("a"));
        var folder = await AppInstaller.InstallLocalAsync(Root, elf, name, default);
        Assert.EndsWith(" (2)", folder);
        Assert.False(Directory.Exists(Path.Combine(Root, "APPS", name)));
    }

    // ---- recipe names with a folder ("config/a.toml")

    private static AppRecipe Foldered() => new("motor", AppKind.App, "Motor", "Abre.", "fonte", "Motor", "motor.elf", null, "motor.zip",
        "https://example.test/motor.zip", 1, new string('A', 64), "1.0", null, ["motor.elf", "config/a.toml", "modules/b.irx"], null);

    private AppPackage FolderedPackage(AppRecipe recipe, params string[] missing)
    {
        var files = new Dictionary<string, string>();
        foreach (var n in recipe.Files)
        {
            var p = Path.Combine(Pkg, "cache", n.Replace('/', Path.DirectorySeparatorChar));
            if (!missing.Contains(n))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllBytes(p, n.EndsWith(".elf", StringComparison.Ordinal) ? Elf(n) : Encoding.ASCII.GetBytes("conteudo " + n));
            }
            files[n] = p;
        }
        return new AppPackage(recipe.Id, "1.0", null, files, false);
    }

    [Fact]
    public async Task Files_with_a_folder_go_to_that_folder_and_title_cfg_is_last()
    {
        var recipe = Foldered();
        var folder = await AppInstaller.InstallAsync(Root, recipe, FolderedPackage(recipe), default);

        Assert.Equal(Path.Combine(Root, "APPS", "Motor"), folder);
        Assert.Equal("conteudo config/a.toml", Text(Path.Combine(folder, "config", "a.toml")));
        Assert.Equal("conteudo modules/b.irx", Text(Path.Combine(folder, "modules", "b.irx")));
        Assert.Equal(Elf("motor.elf"), File.ReadAllBytes(Path.Combine(folder, "motor.elf")));
        Assert.Equal("title=Motor\nboot=motor.elf\n", Text(Path.Combine(folder, "title.cfg")));
        Assert.Empty(Directory.GetFiles(Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task When_a_file_in_a_folder_fails_there_is_no_title_cfg()
    {
        // title.cfg is written after every file: an install cut in the middle never shows in the OPL as a half app.
        var recipe = Foldered();
        await Assert.ThrowsAnyAsync<IOException>(() => AppInstaller.InstallAsync(Root, recipe, FolderedPackage(recipe, "modules/b.irx"), default));
        var folder = Path.Combine(Root, "APPS", "Motor");
        Assert.True(File.Exists(Path.Combine(folder, "config", "a.toml")));
        Assert.False(File.Exists(Path.Combine(folder, "title.cfg")));
    }

    [Theory]
    [InlineData("../fora.elf")]
    [InlineData("config/../../fora.elf")]
    [InlineData("a/b/c.toml")]
    public async Task A_bad_name_in_the_recipe_writes_nothing(string name)
    {
        var recipe = Foldered() with { Files = ["motor.elf", name] };
        var pkg = new AppPackage(recipe.Id, "1.0", null,
            recipe.Files.ToDictionary(n => n, n => { var p = Path.Combine(Pkg, Guid.NewGuid().ToString("N")); File.WriteAllBytes(p, Elf("x")); return p; }), false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AppInstaller.InstallAsync(Root, recipe, pkg, default));
        Assert.Empty(Directory.GetFileSystemEntries(Root));
        Assert.Empty(Directory.GetFiles(_dir, "fora.elf", SearchOption.AllDirectories));
    }
}
