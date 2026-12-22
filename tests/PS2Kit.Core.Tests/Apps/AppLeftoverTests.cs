using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;
using PS2Kit.Core.Tests.Themes;

namespace PS2Kit.Core.Tests.Apps;

/// <summary>
/// The folder an app creates in the root of the stick (NHDDL's <c>nhddl\</c>): found by the name in its recipe and deleted only
/// when every guard holds, since it is a folder of the user's stick outside <c>APPS</c>.
/// </summary>
public class AppLeftoverTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_dir, "stick");
    private string Leftover => Path.Combine(Root, "nhddl");

    public AppLeftoverTests() => Directory.CreateDirectory(Root);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static AppRecipe Recipe(string? leftover = "nhddl") => new("nhddl", AppKind.App, "NHDDL", "Lista.", "fonte", "NHDDL", "nhddl.elf", null,
        "nhddl.zip", "https://example.test/nhddl.zip", 1, new string('A', 64), "1.2.2", null, ["nhddl.elf"], null,
        Leftover: leftover is null ? null : new AppLeftover(leftover));

    private void Fill(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllText(Path.Combine(folder, "lastTitle.txt"), "x");
        File.WriteAllText(Path.Combine(folder, "sub", "jogo.yaml"), "y");
    }

    [Fact]
    public void No_folder_means_no_leftover() => Assert.Null(AppInstaller.FindLeftover(Root, Recipe()));

    [Fact]
    public void A_recipe_without_leftover_never_finds_one()
    {
        Fill(Leftover);
        Assert.Null(AppInstaller.FindLeftover(Root, Recipe(null)));
        AppInstaller.RemoveLeftover(Root, Recipe(null));
        Assert.True(Directory.Exists(Leftover));
    }

    [Fact]
    public void The_folder_is_found_and_deleted_with_everything_inside()
    {
        Fill(Leftover);
        var found = AppInstaller.FindLeftover(Root, Recipe());
        Assert.NotNull(found);
        Assert.Equal("nhddl", found.Folder);
        Assert.True(found.CanDelete);

        AppInstaller.RemoveLeftover(Root, Recipe());

        Assert.False(Directory.Exists(Leftover));
        Assert.True(Directory.Exists(Root));
    }

    [Fact]
    public void A_folder_with_an_elf_is_never_deleted()
    {
        // NHDDL may also live in nhddl\ at the root: that is an install the user made by hand, not a leftover.
        Fill(Leftover);
        File.WriteAllBytes(Path.Combine(Leftover, "sub", "NHDDL.ELF"), [0x7F, 0x45, 0x4C, 0x46]);

        var found = AppInstaller.FindLeftover(Root, Recipe());
        Assert.NotNull(found);
        Assert.False(found.CanDelete);
        Assert.Throws<StickEditException>(() => AppInstaller.RemoveLeftover(Root, Recipe()));
        Assert.True(File.Exists(Path.Combine(Leftover, "sub", "NHDDL.ELF")));
        Assert.True(File.Exists(Path.Combine(Leftover, "lastTitle.txt")));
    }

    [Fact]
    public void A_folder_that_is_a_link_is_never_deleted()
    {
        var elsewhere = Path.Combine(_dir, "fora");
        Fill(elsewhere);
        Junction.Create(Leftover, elsewhere);

        var found = AppInstaller.FindLeftover(Root, Recipe());
        Assert.NotNull(found);
        Assert.False(found.CanDelete);
        Assert.Throws<StickEditException>(() => AppInstaller.RemoveLeftover(Root, Recipe()));
        Assert.True(File.Exists(Path.Combine(elsewhere, "sub", "jogo.yaml")));
    }

    [Fact]
    public void A_folder_with_a_link_inside_is_never_deleted()
    {
        var elsewhere = Path.Combine(_dir, "fora");
        Fill(elsewhere);
        Fill(Leftover);
        Junction.Create(Path.Combine(Leftover, "atalho"), elsewhere);

        Assert.False(AppInstaller.FindLeftover(Root, Recipe())!.CanDelete);
        Assert.Throws<StickEditException>(() => AppInstaller.RemoveLeftover(Root, Recipe()));
        Assert.True(File.Exists(Path.Combine(elsewhere, "sub", "jogo.yaml")));
    }

    [Fact]
    public void The_app_folder_in_apps_is_not_the_leftover()
    {
        Fill(Path.Combine(Root, "APPS", "NHDDL"));
        Fill(Path.Combine(Root, "APPS", "nhddl"));
        Assert.Null(AppInstaller.FindLeftover(Root, Recipe()));
        AppInstaller.RemoveLeftover(Root, Recipe());
        Assert.True(File.Exists(Path.Combine(Root, "APPS", "NHDDL", "lastTitle.txt")));
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("APPS/NHDDL")]
    [InlineData("a\\b")]
    [InlineData("")]
    [InlineData("C:")]
    [InlineData("../stick")]
    [InlineData("CON")]
    public void A_bad_folder_name_in_the_recipe_deletes_nothing(string name)
    {
        Fill(Path.Combine(Root, "APPS", "NHDDL"));
        Fill(Path.Combine(Root, "a", "b"));
        var before = Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories).Length;

        Assert.Null(AppInstaller.FindLeftover(Root, Recipe(name)));
        AppInstaller.RemoveLeftover(Root, Recipe(name));

        Assert.Equal(before, Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories).Length);
    }

    [Theory]
    [InlineData("DVD")]
    [InlineData("CD")]
    [InlineData("APPS")]
    [InlineData("ART")]
    [InlineData("CFG")]
    [InlineData("VMC")]
    [InlineData("CHT")]
    [InlineData("THM")]
    [InlineData("POPS")]
    [InlineData("LNG")]
    [InlineData("KIT-OPL")]
    [InlineData("dvd")]
    public void A_folder_of_the_opl_is_never_a_leftover(string name)
    {
        Fill(Path.Combine(Root, name));
        Assert.Null(AppInstaller.FindLeftover(Root, Recipe(name)));
        AppInstaller.RemoveLeftover(Root, Recipe(name));
        Assert.True(File.Exists(Path.Combine(Root, name, "lastTitle.txt")));
    }

    [Fact]
    public void A_missing_stick_is_said_so()
    {
        var gone = Path.Combine(_dir, "sumiu");
        var e = Assert.Throws<StickEditException>(() => AppInstaller.RemoveLeftover(gone, Recipe()));
        Assert.Equal(StickGameEdits.StickMissingText, e.Message);
    }

    [Fact]
    public void The_center_finds_and_deletes_by_the_app_id()
    {
        Fill(Leftover);
        var set = new AppRecipeSet([Recipe()]);
        var center = new AppCenter(new Fakes.FakeHttpSource(), Path.Combine(_dir, "cache"), () => DateTimeOffset.UnixEpoch, set);

        Assert.Equal("nhddl", center.FindLeftover(Root, "nhddl")!.Folder);
        center.RemoveLeftover(Root, "nhddl");

        Assert.False(Directory.Exists(Leftover));
        Assert.Null(center.FindLeftover(Root, "nhddl"));
    }

    [Fact]
    public void The_center_turns_a_folder_it_cannot_delete_into_a_message()
    {
        Fill(Leftover);
        var set = new AppRecipeSet([Recipe()]);
        var center = new AppCenter(new Fakes.FakeHttpSource(), Path.Combine(_dir, "cache"), () => DateTimeOffset.UnixEpoch, set);
        using (File.Open(Path.Combine(Leftover, "sub", "jogo.yaml"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var e = Assert.Throws<StickEditException>(() => center.RemoveLeftover(Root, "nhddl"));
            Assert.Equal(AppCenter.LeftoverFailText, e.Message);
        }
    }
}
