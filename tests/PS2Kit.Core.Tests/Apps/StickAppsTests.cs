using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Apps;

namespace PS2Kit.Core.Tests.Apps;

public class StickAppsTests : IDisposable
{
    private static readonly DateTimeOffset D1 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset D2 = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private static IReadOnlyList<AppRecipe> Recipes => AppRecipeSet.LoadDefault().Apps;

    public StickAppsTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private static byte[] Elf(string tag) => [0x7F, 0x45, 0x4C, 0x46, .. Encoding.ASCII.GetBytes(tag)];
    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    private string Folder(string name, string boot, byte[] bytes, string? title = null, bool cfg = true)
    {
        var dir = Path.Combine(_root, "APPS", name);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, boot), bytes);
        if (cfg) File.WriteAllText(Path.Combine(dir, "title.cfg"), $"title={title ?? name}\nboot={boot}\n");
        return dir;
    }

    private static AppVersions Versions(byte[] current, params byte[][] older) => new("opl",
        new KnownVersion("1.2.0", D2, new Dictionary<string, string> { ["OPNPS2LD.ELF"] = Sha(current) }),
        older.Select(o => new KnownVersion("1.1.0", D1, new Dictionary<string, string> { ["OPNPS2LD.ELF"] = Sha(o) })).ToList());

    [Fact]
    public void Current_sum_is_up_to_date_and_older_sum_has_update()
    {
        var neu = Elf("new");
        var old = Elf("old");
        Folder("OPL", "OPNPS2LD.ELF", neu, "Open PS2 Loader");

        var ok = Assert.Single(StickApps.Read(_root, Recipes, [Versions(neu, old)]));
        Assert.Equal(AppState.UpToDate, ok.State);
        Assert.Equal("opl", ok.AppId);
        Assert.Equal("1.2.0", ok.InstalledVersion);
        Assert.Equal(D2, ok.InstalledDate);
        Assert.Equal(Path.Combine(_root, "APPS", "OPL"), ok.Folder);
        Assert.Equal("OPNPS2LD.ELF", ok.Boot);

        Folder("OPL", "OPNPS2LD.ELF", old, "OPL velho");
        var upd = Assert.Single(StickApps.Read(_root, Recipes, [Versions(neu, old)]));
        Assert.Equal(AppState.UpdateAvailable, upd.State);
        Assert.Equal("1.1.0", upd.InstalledVersion);
        Assert.Equal(D1, upd.InstalledDate);
        Assert.Equal("1.2.0", upd.NewVersion);
        Assert.Equal(D2, upd.NewDate);
    }

    [Fact]
    public void The_same_program_in_another_folder_is_the_users_own_app()
    {
        var neu = Elf("new");
        var old = Elf("old");
        Folder("OPL antigo", "OPNPS2LD.ELF", old, "OPL velho");
        Folder("Copia", "OPNPS2LD.ELF", neu, "Cópia do OPL");

        var list = StickApps.Read(_root, Recipes, [Versions(neu, old)]);

        Assert.All(list, a =>
        {
            Assert.Equal(AppState.OwnApp, a.State);
            Assert.Null(a.AppId);
            Assert.Null(a.InstalledVersion);
        });
    }

    [Fact]
    public void Unknown_sum_in_the_recipe_folder_is_unknown_version()
    {
        Folder("OPL", "OPNPS2LD.ELF", Elf("mystery"), "Open PS2 Loader");
        var app = Assert.Single(StickApps.Read(_root, Recipes, [Versions(Elf("a"), Elf("b"))]));
        Assert.Equal(AppState.UnknownVersion, app.State);
        Assert.Equal("opl", app.AppId);
        Assert.Null(app.InstalledVersion);
    }

    [Fact]
    public void Boot_elf_of_another_program_is_own_app()
    {
        Folder("Foo", "BOOT.ELF", Elf("foo"));
        var app = Assert.Single(StickApps.Read(_root, Recipes, []));
        Assert.Equal(AppState.OwnApp, app.State);
        Assert.Null(app.AppId);
        Assert.Equal("Foo", app.Title);
    }

    [Fact]
    public void Ps1_launchers_are_not_listed()
    {
        Folder("Crash", "XX.Crash.ELF", Elf("p"), "Crash");
        Assert.Empty(StickApps.Read(_root, Recipes, []));
    }

    [Fact]
    public void Folders_without_title_cfg_are_skipped()
    {
        Folder("Solto", "BOOT.ELF", Elf("x"), cfg: false);
        Assert.Empty(StickApps.Read(_root, Recipes, []));
        Assert.Empty(StickApps.Read(Path.Combine(_root, "nada"), Recipes, []));
    }

    [Fact]
    public void Conf_apps_lines_outside_apps_are_listed()
    {
        File.WriteAllText(Path.Combine(_root, "conf_apps.cfg"),
            "uLE=mc0:/BOOT/BOOT2.ELF\r\nX=mass0:/APPS/X/X.ELF\r\nY=MASS:/apps/Y/Y.ELF\r\n\r\nlixo\r\n");
        var app = Assert.Single(StickApps.Read(_root, Recipes, []));
        Assert.Equal(AppState.OnlyInConfApps, app.State);
        Assert.Equal("uLE", app.Title);
        Assert.Null(app.Folder);
        Assert.Equal("mc0:/BOOT/BOOT2.ELF", app.Boot);
    }

    [Fact]
    public void List_is_sorted_by_title()
    {
        Folder("b", "BOOT.ELF", Elf("1"), "zeta");
        Folder("a", "BOOT.ELF", Elf("2"), "Alfa");
        Assert.Equal(["Alfa", "zeta"], StickApps.Read(_root, Recipes, []).Select(a => a.Title).ToArray());
    }

    [Fact]
    public void Title_cfg_without_title_falls_back_to_the_folder_name()
    {
        var dir = Folder("Sem Titulo", "BOOT.ELF", Elf("z"), cfg: false);
        File.WriteAllText(Path.Combine(dir, "title.cfg"), "boot=BOOT.ELF\n");
        Assert.Equal("Sem Titulo", Assert.Single(StickApps.Read(_root, Recipes, [])).Title);
    }
}
