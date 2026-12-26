using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Apps;

/// <summary>The cover beside an app in the OPL list: where it goes, when it is left alone, and that it never breaks an install.</summary>
public class AppCoversTests : IDisposable
{
    private const string LogoUrl = "https://raw.githubusercontent.com/exemplo/app/abc/logo.png";
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-capas-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "stick");
    private string Cache => Path.Combine(_dir, "cache");

    public AppCoversTests() => Directory.CreateDirectory(Stick);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private sealed class FakeMaker : IAppCoverMaker
    {
        public List<AppCoverRequest> Asked { get; } = new();
        public bool Fails { get; set; }
        public void Make(AppCoverRequest request, string targetPath)
        {
            Asked.Add(request);
            if (Fails) throw new IOException("sem desenho");
            File.WriteAllText(targetPath, "capa de " + request.Title);
        }
    }

    private static AppLogo Logo(byte[] body, IReadOnlyList<int>? crop = null) =>
        new(LogoUrl, body.Length, Convert.ToHexString(SHA256.HashData(body)), crop);

    [Fact]
    public async Task The_cover_goes_to_ART_under_the_name_of_the_boot_file_with_the_logo_from_the_source()
    {
        var body = Encoding.ASCII.GetBytes("imagem do app");
        var http = new FakeHttpSource().Respond(LogoUrl, 200, body);
        var maker = new FakeMaker();

        Assert.True(await new AppCovers(http, Cache, maker).TryWriteAsync(Stick, "Meu App", "MEU.ELF", Logo(body, [1, 2, 3, 4]), default));

        Assert.Equal("capa de Meu App", File.ReadAllText(Path.Combine(Stick, "ART", "MEU.ELF_COV.png")));
        var asked = Assert.Single(maker.Asked);
        Assert.Equal(body, File.ReadAllBytes(asked.LogoPath!));
        Assert.Equal([1, 2, 3, 4], asked.Crop!);
        Assert.Empty(Directory.GetFiles(Path.Combine(Stick, "ART"), "*.part"));

        // The second time the logo comes from this computer: nothing is asked of the source.
        File.Delete(Path.Combine(Stick, "ART", "MEU.ELF_COV.png"));
        Assert.True(await new AppCovers(FakeHttpSource.Offline(), Cache, maker).TryWriteAsync(Stick, "Meu App", "MEU.ELF", Logo(body), default));
        Assert.NotNull(maker.Asked[1].LogoPath);
    }

    [Fact]
    public async Task A_cover_that_is_already_there_is_never_replaced()
    {
        Directory.CreateDirectory(Path.Combine(Stick, "ART"));
        var mine = Path.Combine(Stick, "ART", "MEU.ELF_COV.png");
        File.WriteAllText(mine, "a que eu escolhi");
        var maker = new FakeMaker();

        Assert.False(await new AppCovers(new FakeHttpSource(), Cache, maker).TryWriteAsync(Stick, "Meu App", "MEU.ELF", null, default));

        Assert.Equal("a que eu escolhi", File.ReadAllText(mine));
        Assert.Empty(maker.Asked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_logo_that_cannot_be_had_or_is_another_file_gives_a_cover_with_only_the_name(bool otherFile)
    {
        var body = Encoding.ASCII.GetBytes("imagem do app");
        var http = otherFile ? new FakeHttpSource().Respond(LogoUrl, 200, Encoding.ASCII.GetBytes("outra coisa!!")) : FakeHttpSource.Offline();
        var maker = new FakeMaker();

        Assert.True(await new AppCovers(http, Cache, maker).TryWriteAsync(Stick, "Meu App", "MEU.ELF", Logo(body), default));

        Assert.Null(Assert.Single(maker.Asked).LogoPath);
        Assert.False(Directory.Exists(Path.Combine(Cache, "logos")) && Directory.GetFiles(Path.Combine(Cache, "logos")).Length > 0);
    }

    [Fact]
    public async Task A_drawing_that_fails_writes_nothing_and_is_not_an_error()
    {
        var maker = new FakeMaker { Fails = true };

        Assert.False(await new AppCovers(new FakeHttpSource(), Cache, maker).TryWriteAsync(Stick, "Meu App", "MEU.ELF", null, default));

        Assert.Empty(Directory.GetFiles(Path.Combine(Stick, "ART")));
    }

    [Fact]
    public async Task A_name_that_leaves_the_stick_is_refused()
    {
        var maker = new FakeMaker();
        Assert.False(await new AppCovers(new FakeHttpSource(), Cache, maker).TryWriteAsync(Stick, "Meu App", @"..\..\fora.ELF", null, default));
        Assert.Empty(maker.Asked);
    }

    [Fact]
    public async Task Installing_a_program_of_the_computer_writes_its_cover_and_removing_it_takes_the_cover_away()
    {
        var elf = Path.Combine(_dir, "meu jogo.elf");
        File.WriteAllBytes(elf, [0x7F, 0x45, 0x4C, 0x46, 1, 2, 3]);
        var maker = new FakeMaker();
        var center = new AppCenter(new FakeHttpSource(), Path.Combine(Cache, "apps"), () => Now, covers: maker);

        await center.InstallLocalAsync(Stick, elf, "Meu Jogo", default);

        var cover = Assert.Single(Directory.GetFiles(Path.Combine(Stick, "ART")));
        Assert.EndsWith("_COV.png", cover);
        var folder = Assert.Single(Directory.GetDirectories(Path.Combine(Stick, "APPS")));
        var boot = Path.GetFileName(Directory.GetFiles(folder).Single(f => !f.EndsWith("title.cfg")));
        Assert.Equal(boot + "_COV.png", Path.GetFileName(cover));
        Assert.Equal("Meu Jogo", Assert.Single(maker.Asked).Title);

        var snap = await center.ReadAsync(Stick, false, false, default);
        center.Remove(Stick, Assert.Single(snap.OnStick));
        Assert.Empty(Directory.GetFiles(Path.Combine(Stick, "ART")));
    }

    [Fact]
    public void The_logos_of_the_catalog_are_fixed_to_one_commit_of_the_official_source()
    {
        var withLogo = AppRecipeSet.LoadDefault().Apps.Where(a => a.Logo is not null).ToList();
        Assert.Contains(withLogo, a => a.Id == "opl");
        Assert.All(withLogo, a =>
        {
            Assert.Equal(AppKind.App, a.Kind);
            Assert.NotNull(a.Boot);
            Assert.Matches("^https://raw\\.githubusercontent\\.com/[^/]+/[^/]+/[0-9a-f]{40}/", a.Logo!.Url);
            Assert.Matches("^[0-9A-F]{64}$", a.Logo.Sha256);
            Assert.InRange(a.Logo.Size, 1, 4L * 1024 * 1024);
            Assert.True(a.Logo.Crop is null || (a.Logo.Crop.Count == 4 && a.Logo.Crop.All(n => n >= 0)));
        });
    }
}
