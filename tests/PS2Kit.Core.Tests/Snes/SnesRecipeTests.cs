using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.About;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Snes;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Snes;

/// <summary>The emulator recipe, the copy fetched for the games, and the stick's games kept out of the plain Apps list.</summary>
public sealed class SnesRecipeTests : IDisposable
{
    private const string Url = "https://example.invalid/snes9x-ps2-r9.elf";
    private static readonly byte[] FakeElf = [0x7F, 0x45, 0x4C, 0x46, .. Encoding.ASCII.GetBytes("emulador de teste")];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-snesrecipe-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "stick");

    public SnesRecipeTests() => Directory.CreateDirectory(Stick);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    private static AppRecipeSet Recipes() => new([
        new AppRecipe("snes9x", AppKind.App, "Snes9x (Super Nintendo)", "resumo", "github.com/x/y (licença z)", "Snes9x", "snes9x-ps2-r9.elf",
            null, "snes9x-ps2-r9.elf", Url, FakeElf.Length, Sha(FakeElf), "r9", null, ["snes9x-ps2-r9.elf"], null),
    ]);

    private AppCenter Center(FakeHttpSource http, bool on) =>
        new(http, Path.Combine(_dir, "cache"), () => DateTimeOffset.UtcNow, Recipes(), superNintendo: on);

    /// <summary>While the section is hidden, a Snes9x the person put there is their own app, as it was before.</summary>
    [Theory]
    [InlineData(false, AppState.OwnApp)]
    [InlineData(true, AppState.UnknownVersion)]
    public async Task A_snes9x_put_by_hand_is_the_persons_app_while_hidden(bool on, AppState expected)
    {
        var dir = Path.Combine(_dir, "stick", "APPS", "Snes9x");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "snes9x-ps2-r9.elf"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(dir, "title.cfg"), "title=Snes9x\nboot=snes9x-ps2-r9.elf\n");
        var center = Center(new FakeHttpSource(), on);
        var read = await center.ReadAsync(Path.Combine(_dir, "stick"), false, false, CancellationToken.None);
        Assert.Equal(expected, Assert.Single(read.OnStick).State);
    }

    [Fact]
    public void The_snes9x_recipe_is_fixed_and_has_a_checksum()
    {
        var r = AppRecipeSet.LoadDefault().Get("snes9x");
        Assert.Null(r.ReleaseApi);
        Assert.Matches("^[0-9A-F]{64}$", r.Sha256);
        Assert.Equal(5108656, r.Size);
        Assert.Equal("28E61974C87D99FDECFB55EAADFC787B9FFADB6A8C5490270AC987405ABD0EDE", r.Sha256);
        Assert.StartsWith("https://github.com/MrSlopster/snes9x-ps2/releases/download/ps2-r9/", r.Url);
        Assert.Contains(r.Sha256!, SnesEmulator.KnownSha256(AppRecipeSet.LoadDefault()));
    }

    [Fact]
    public async Task GetFileAsync_gives_the_checked_file()
    {
        var http = new FakeHttpSource().Respond(Url, 200, FakeElf);
        var path = await Center(http, on: true).GetFileAsync("snes9x", "snes9x-ps2-r9.elf", CancellationToken.None);
        Assert.Equal(FakeElf, await File.ReadAllBytesAsync(path));
        Assert.StartsWith(Path.Combine(_dir, "cache"), path);
    }

    [Fact]
    public async Task While_hidden_the_emulator_is_not_in_the_catalog_and_cannot_be_fetched()
    {
        var http = new FakeHttpSource().Respond(Url, 200, FakeElf);
        var off = Center(http, on: false);
        Assert.DoesNotContain(off.Catalog, r => r.Id == "snes9x");
        await Assert.ThrowsAsync<InvalidOperationException>(() => off.GetFileAsync("snes9x", "snes9x-ps2-r9.elf", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => off.InstallAsync(Stick, "snes9x", false, CancellationToken.None));
        Assert.Equal(0, http.GetCalls);
        Assert.Contains(Center(http, on: true).Catalog, r => r.Id == "snes9x");
        Assert.DoesNotContain(Credits.Downloaded(withSuperNintendo: false), c => c.What.Contains("Snes9x"));
        Assert.Contains(Credits.Downloaded(), c => c.What.Contains("Snes9x"));
    }

    private void Game(string folder, string boot, byte[] elf, string argv1)
    {
        var dir = Path.Combine(Stick, "APPS", folder);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, boot), elf);
        File.WriteAllText(Path.Combine(dir, "title.cfg"), $"title={folder}\nboot={boot}\nargv1={argv1}\n");
    }

    [Fact]
    public async Task Our_games_leave_the_plain_list_and_hand_made_ones_stay()
    {
        Game("SNES - Teste", "SN_TESTE.ELF", FakeElf, "mass:/SNES/teste.sfc");                      // ours, by every rule
        Game("SNES - Teste 2", "SN_TESTE2.ELF", FakeElf, "mass0:/SNES/teste.sfc");                 // another device
        Game("SNES - Teste 3", "SN_TESTE3.ELF", FakeElf, "mass:/SNES/Jogo de Teste (USA).sfc");    // a name we never write
        Game("SNES - Outro", "SN_OUTRO.ELF", [1, 2, 3], "mass:/SNES/outro.sfc");                   // not the emulator
        Game("Snes9x", "snes9x-ps2-r9.elf", FakeElf, "");                                           // simple mode: a plain app

        var on = await Center(new FakeHttpSource(), on: true).ReadAsync(Stick, false, false, CancellationToken.None);
        Assert.Equal(new[] { "SNES - Outro", "SNES - Teste 2", "SNES - Teste 3", "Snes9x" }, on.OnStick.Select(a => Path.GetFileName(a.Folder!)).Order(StringComparer.Ordinal).ToArray());

        var off = await Center(new FakeHttpSource(), on: false).ReadAsync(Stick, false, false, CancellationToken.None);
        Assert.Equal(5, off.OnStick.Count);

        var ours = Assert.Single(SnesOnStick.Read(Stick, SnesEmulator.KnownSha256(Recipes())));
        Assert.Equal("SN_TESTE.ELF", ours.ElfName);
        Assert.Equal(Path.Combine(Stick, "SNES", "teste.sfc"), ours.RomPath);
    }
}
