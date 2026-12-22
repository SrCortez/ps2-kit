using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Apps;

/// <summary>
/// An app that takes another package along (<see cref="AppRecipe.With"/>, a <see cref="AppKind.Part"/>), like NHDDL takes Neutrino:
/// both are downloaded and checked before anything is written, the part goes first and the app's title.cfg last.
/// </summary>
public class AppCompanionTests : IDisposable
{
    private const string TelaUrl = "https://github.com/autor/tela/releases/download/v1.0/tela.zip";
    private const string MotorUrl = "https://github.com/autor/tela/releases/download/v1.0/motor.zip";
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static readonly byte[] TelaZip = Zip(("tela-1.0/tela.elf", Elf("tela")), ("tela-1.0/README.md", [1]));
    private static readonly byte[] MotorZip = Zip(("motor.elf", Elf("motor")), ("config/a.toml", Encoding.ASCII.GetBytes("a=1")),
        ("udpfs_server/servidor.py", [2]));

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "stick");
    private string Cache => Path.Combine(_dir, "cache", "apps");
    private string Folder => Path.Combine(Stick, "APPS", "Tela");

    public AppCompanionTests() => Directory.CreateDirectory(Stick);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static byte[] Elf(string tag) => [0x7F, 0x45, 0x4C, 0x46, .. Encoding.ASCII.GetBytes(tag)];
    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    private static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (n, d) in entries)
            {
                using var s = z.CreateEntry(n).Open();
                s.Write(d);
            }
        }
        return ms.ToArray();
    }

    private static AppRecipeSet Recipes() => new(
    [
        new AppRecipe("tela", AppKind.App, "Tela", "Mostra a lista.", "github.com/autor/tela (licença AFL-3.0)", "Tela", "tela.elf", null,
            "tela.zip", TelaUrl, TelaZip.Length, Sha(TelaZip), "1.0", null, ["tela.elf"], null, With: "motor"),
        new AppRecipe("motor", AppKind.Part, "Motor", "Abre o jogo.", "github.com/outro/motor (licença AFL-3.0)", "Tela", null, null,
            "motor.zip", MotorUrl, MotorZip.Length, Sha(MotorZip), "2.0", null, ["motor.elf", "config/a.toml"], null),
    ]);

    private static FakeHttpSource Published() => new FakeHttpSource().Respond(TelaUrl, 200, TelaZip).Respond(MotorUrl, 200, MotorZip);

    private AppCenter Center(FakeHttpSource http) => new(http, Cache, () => Now, Recipes());

    private sealed class Recorder : IProgress<double>
    {
        public List<double> Values { get; } = new();
        public void Report(double value) { lock (Values) Values.Add(value); }
    }

    [Fact]
    public async Task Both_packages_go_to_the_same_folder()
    {
        await Center(Published()).InstallAsync(Stick, "tela", false, default);

        Assert.Equal(Elf("tela"), File.ReadAllBytes(Path.Combine(Folder, "tela.elf")));
        Assert.Equal(Elf("motor"), File.ReadAllBytes(Path.Combine(Folder, "motor.elf")));
        Assert.Equal("a=1", File.ReadAllText(Path.Combine(Folder, "config", "a.toml")));
        Assert.Equal("title=Tela\nboot=tela.elf\n", File.ReadAllText(Path.Combine(Folder, "title.cfg")));
        Assert.False(File.Exists(Path.Combine(Folder, "README.md")));
        Assert.False(Directory.Exists(Path.Combine(Folder, "udpfs_server")));
        Assert.Equal(["Tela"], Directory.GetDirectories(Path.Combine(Stick, "APPS")).Select(d => Path.GetFileName(d)!).ToArray());
        Assert.Empty(Directory.GetFiles(Stick, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task The_result_names_both()
    {
        var text = await Center(Published()).InstallAsync(Stick, "tela", false, default);
        Assert.Equal("Instalei o Tela (1.0) no pendrive. O Motor (2.0) foi junto, na mesma pasta.", text);
    }

    [Fact]
    public async Task When_the_companion_fails_nothing_is_written()
    {
        var http = new FakeHttpSource().Respond(TelaUrl, 200, TelaZip).ThrowFor(MotorUrl);
        await Assert.ThrowsAsync<AppDownloadException>(() => Center(http).InstallAsync(Stick, "tela", false, default));
        Assert.False(Directory.Exists(Path.Combine(Stick, "APPS")));
    }

    [Fact]
    public async Task When_the_companion_changed_at_the_source_nothing_is_written()
    {
        var other = Zip(("motor.elf", Elf("outro")), ("config/a.toml", [3]));
        var http = new FakeHttpSource().Respond(TelaUrl, 200, TelaZip).Respond(MotorUrl, 200, other);
        var e = await Assert.ThrowsAsync<AppDownloadException>(() => Center(http).InstallAsync(Stick, "tela", false, default));
        Assert.StartsWith("O arquivo motor.zip baixado não é o esperado e foi apagado.", e.Message);
        Assert.False(Directory.Exists(Path.Combine(Stick, "APPS")));
    }

    [Fact]
    public async Task When_the_app_itself_fails_the_companion_is_not_written_either()
    {
        var http = new FakeHttpSource().ThrowFor(TelaUrl).Respond(MotorUrl, 200, MotorZip);
        await Assert.ThrowsAsync<AppDownloadException>(() => Center(http).InstallAsync(Stick, "tela", false, default));
        Assert.False(Directory.Exists(Path.Combine(Stick, "APPS")));
    }

    [Fact]
    public void The_companion_is_not_in_the_catalog() =>
        Assert.Equal(["tela"], Center(Published()).Catalog.Select(r => r.Id).ToArray());

    [Fact]
    public async Task The_companion_cannot_be_installed_alone()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Center(Published()).InstallAsync(Stick, "motor", false, default));
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task A_with_that_is_not_a_part_is_refused_before_anything_is_downloaded()
    {
        var set = new AppRecipeSet([Recipes().Get("tela") with { With = "tela" }]);
        var http = Published();
        await Assert.ThrowsAsync<InvalidOperationException>(() => new AppCenter(http, Cache, () => Now, set).InstallAsync(Stick, "tela", false, default));
        Assert.Equal(0, http.GetCalls);
        Assert.Empty(Directory.GetFileSystemEntries(Stick));
    }

    [Fact]
    public async Task The_installed_app_shows_as_up_to_date_after_reading_again()
    {
        var center = Center(Published());
        await center.InstallAsync(Stick, "tela", false, default);

        var snap = await center.ReadAsync(Stick, false, false, default);

        var app = Assert.Single(snap.OnStick);
        Assert.Equal("tela", app.AppId);
        Assert.Equal(AppState.UpToDate, app.State);
        Assert.Equal("1.0", app.InstalledVersion);
        Assert.True(Assert.Single(snap.Catalog).OnStick);
    }

    [Fact]
    public async Task Removing_the_app_takes_the_companion_along()
    {
        var center = Center(Published());
        await center.InstallAsync(Stick, "tela", false, default);
        var app = Assert.Single((await center.ReadAsync(Stick, false, false, default)).OnStick);

        center.Remove(Stick, app);

        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public async Task Progress_never_goes_back_and_ends_in_one()
    {
        var progress = new Recorder();
        await Center(Published()).InstallAsync(Stick, "tela", false, default, progress);

        Assert.NotEmpty(progress.Values);
        for (var i = 1; i < progress.Values.Count; i++) Assert.True(progress.Values[i] >= progress.Values[i - 1], string.Join(" ", progress.Values));
        Assert.Equal(1, progress.Values[^1]);
        Assert.Contains(progress.Values, v => v is > 0.4 and < 0.6);   // the app ends half way, then the companion goes on
    }

    [Fact]
    public async Task Without_internet_the_copies_of_this_computer_are_used()
    {
        await Center(Published()).InstallAsync(Stick, "tela", false, default);
        Directory.Delete(Path.Combine(Stick, "APPS"), true);

        // Both are fixed by checksum: the copies already checked on this computer are the same files, so nothing is asked of the network.
        var offline = FakeHttpSource.Offline();
        var text = await Center(offline).InstallAsync(Stick, "tela", false, default);

        Assert.Equal(0, offline.GetCalls);
        Assert.Equal("Instalei o Tela (1.0) no pendrive. O Motor (2.0) foi junto, na mesma pasta.", text);
        Assert.Equal(Elf("motor"), File.ReadAllBytes(Path.Combine(Folder, "motor.elf")));
        Assert.True(File.Exists(Path.Combine(Folder, "title.cfg")));
    }
}
