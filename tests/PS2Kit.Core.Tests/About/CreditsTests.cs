using PS2Kit.Core.About;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.About;

public class CreditsTests
{
    [Fact]
    public void Every_registered_source_has_a_credit_line()
    {
        var urls = new List<string> { TitleDatabase.DefaultUrl };
        foreach (var a in AppRecipeSet.LoadDefault().Apps) urls.Add(a.ReleaseApi ?? a.Url!);
        var art = ArtSourceConfig.LoadDefault();
        urls.Add(art.FullSetPattern);
        urls.Add(art.FrontFallbackPattern);
        urls.Add(art.Ps1FullSetPattern!);
        if (CheatSourceConfig.LoadDefault() is { Enabled: true } cheats) urls.Add(cheats.WidePattern);
        urls.AddRange(Ps1AssetConfig.LoadDefault().Assets.Select(a => a.Url));

        var credited = Credits.Downloaded().Select(l => l.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Independent of Credits.RepositoryOf: owner/repo straight from the raw URL text.
        var pattern = new System.Text.RegularExpressions.Regex(
            @"^https://(?:raw\.githubusercontent\.com|api\.github\.com/repos|github\.com)/(?<o>[^/]+)/(?<r>[^/]+)");
        foreach (var url in urls)
        {
            var m = pattern.Match(url);
            Assert.True(m.Success, url);
            Assert.Contains($"github.com/{m.Groups["o"].Value}/{m.Groups["r"].Value}", credited);
        }
        // The covers of other consoles: one repository per console, so the credit names the organisation.
        Assert.StartsWith("https://raw.githubusercontent.com/libretro-thumbnails/{repo}/", art.OtherConsoleCoverPattern);
        Assert.StartsWith("https://api.github.com/repos/libretro-thumbnails/{repo}/", art.OtherConsoleIndexPattern);
        Assert.Contains(OtherConsoleOrganisation, credited);
        Assert.Equal(credited.Count, Credits.Downloaded().Count);
    }

    /// <summary>The only credit that is an organisation and not one repository (<c>OtherConsoleCoverPattern</c>).</summary>
    private const string OtherConsoleOrganisation = "github.com/libretro-thumbnails";

    [Fact]
    public void The_covers_of_other_consoles_are_credited_to_the_organisation()
    {
        var line = Assert.Single(Credits.Downloaded(), l => l.Address == OtherConsoleOrganisation);
        Assert.Equal("libretro-thumbnails", line.Owner);
        Assert.Equal("capas de jogos de outros consoles", line.What);
        Assert.Null(Credits.OrganisationOf("https://raw.githubusercontent.com/libretro-thumbnails/Nintendo_-_Nintendo_64/master/x.png"));
    }

    [Fact]
    public void The_site_of_the_themes_has_a_credit_line() =>
        Assert.Contains(Credits.Downloaded(), l => l.Address == PS2Kit.Core.Themes.ThemeCatalog.Address.Host);

    [Fact]
    public void No_credit_line_has_an_empty_field()
    {
        foreach (var l in Credits.Downloaded().Concat(Credits.Bundled()))
        {
            Assert.False(string.IsNullOrWhiteSpace(l.What));
            Assert.False(string.IsNullOrWhiteSpace(l.Owner));
            Assert.False(string.IsNullOrWhiteSpace(l.Address));
            Assert.False(string.IsNullOrWhiteSpace(l.License));
        }
    }

    [Fact]
    public void Credits_show_repositories_not_file_urls()
    {
        foreach (var l in Credits.Downloaded().Concat(Credits.Bundled()))
        {
            Assert.DoesNotContain("raw.githubusercontent", l.Address);
            Assert.DoesNotContain("/releases/", l.Address);
            Assert.DoesNotContain("api.github.com", l.Address);
            if (l.Address == "themelabps.pages.dev") continue;
            // One named exception: the covers of other consoles come from one repository per console of one organisation.
            Assert.Equal(l.Address == OtherConsoleOrganisation ? 2 : 3, l.Address.Split('/').Length);
        }
    }

    [Fact]
    public void SharpCompress_says_it_also_opens_the_games() =>
        Assert.Contains(Credits.Bundled(), l => l.What == "SharpCompress (abre os arquivos .7z dos apps e dos jogos)");

    [Fact]
    public void Bundled_lists_the_libraries_that_ship_with_the_program()
    {
        var all = string.Join("\n", Credits.Bundled().Select(l => l.What));
        foreach (var name in new[] { "FatFs", "CommunityToolkit.Mvvm", "SharpCompress", "System.Management", ".NET" })
            Assert.Contains(name, all);
        Assert.Equal(
            new[]
            {
                "github.com/CommunityToolkit/dotnet", "github.com/abbrev/fatfs", "github.com/adamhathcock/sharpcompress",
                "github.com/dotnet/dotnet", "github.com/dotnet/dotnet", "github.com/dotnet/wpf",
            },
            Credits.Bundled().Select(l => l.Address).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Pops_file_is_credited_to_sony_and_same_repository_is_one_line()
    {
        var lines = Credits.Downloaded();
        var pops = Assert.Single(lines, l => l.Address == "github.com/AnimMouse/POPS-binaries");
        Assert.Equal("Sony", pops.Owner);
        Assert.Equal("arquivo da Sony, baixado da fonte e nunca embutido", pops.License);
        Assert.Single(lines, l => l.Address == "github.com/IceWeedo/PS2BBL-OpenTuna-Update-Pack");
        var opl = Assert.Single(lines, l => l.Address == "github.com/ps2homebrew/Open-PS2-Loader");
        Assert.Equal("AFL-3.0", opl.License);
    }

    [Fact]
    public void A_package_downloaded_from_another_repository_credits_its_own_project()
    {
        // Neutrino comes from the release of NHDDL (the pair its author recommends), but the credit goes to Neutrino's project.
        var part = new AppRecipe("motor", AppKind.Part, "Motor", "Abre.", "github.com/outro/motor (licença AFL-3.0)", "Tela", null, null,
            "motor.7z", "https://github.com/autor/tela/releases/download/v1.0/motor.7z", 1, new string('A', 64), "2.0", null, ["motor.elf"], null);
        Assert.Equal(new CreditLine("Motor", "outro", "github.com/outro/motor", "AFL-3.0"), Credits.ForApp(part));

        var app = part with { Id = "tela", Kind = AppKind.App, Title = "Tela", Source = "github.com/autor/tela (licença MIT)" };
        Assert.Equal(new CreditLine("Tela", "autor", "github.com/autor/tela", "MIT"), Credits.ForApp(app));
    }
}
