using PS2Kit.App.Services;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Zso;

namespace PS2Kit.App.Tests;

/// <summary>How the real backend answers when it looks for a game in the library folder (temp folders only).</summary>
public sealed class GamesBackendLibraryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-backend-lib-" + Guid.NewGuid().ToString("N"));
    private static readonly GameCode Code = new("SLUS_215.03");

    public GamesBackendLibraryTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static GamesBackend Backend(Func<string?> folder, Func<string, CancellationToken, Task<IReadOnlyList<LibraryGame>>>? load) =>
        new(null!, null!, null!, null!, folder, load);

    [Fact]
    public async Task No_folder_configured_is_just_not_found()
    {
        var b = Backend(() => null, (_, _) => Task.FromResult<IReadOnlyList<LibraryGame>>([]));
        Assert.Null(await b.FindInLibraryAsync(_dir, StickGame(Path.Combine(_dir, "x.iso"), 1), default));
    }

    [Fact]
    public async Task Missing_folder_says_to_connect_the_library_drive()
    {
        var gone = Path.Combine(_dir, "nao-existe");
        var b = Backend(() => gone, (_, _) => Task.FromResult<IReadOnlyList<LibraryGame>>([]));
        var e = await Assert.ThrowsAsync<StickEditException>(() => b.FindInLibraryAsync(_dir, StickGame(Path.Combine(_dir, "x.iso"), 1), default));
        Assert.Equal(Strings.Hash_LibraryMissing, e.Message);
    }

    [Fact]
    public async Task Any_loading_failure_surfaces_the_library_read_failed_text()
    {
        var b = Backend(() => _dir, (_, _) => throw new InvalidOperationException("index broken"));
        var e = await Assert.ThrowsAsync<StickEditException>(() => b.FindInLibraryAsync(_dir, StickGame(Path.Combine(_dir, "x.iso"), 1), default));
        Assert.Equal(Strings.Hash_LibraryReadFailed, e.Message);
    }

    [Fact]
    public async Task Cancellation_is_not_turned_into_a_message()
    {
        var b = Backend(() => _dir, (_, _) => throw new OperationCanceledException());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b.FindInLibraryAsync(_dir, StickGame(Path.Combine(_dir, "x.iso"), 1), default));
    }

    private static InstalledGame StickGame(string path, long size) =>
        new(Code, "God Hand", GameStorage.IsoDvd, path, size, []);

    private static LibraryGame InLibrary(string path) =>
        new(path, Path.GetFileName(path), new FileInfo(path).Length, DateTime.UtcNow, Code, DiscMedia.DVD, null);

    private string Iso(string name, int blocks)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[blocks * 2048]);
        return path;
    }

    private async Task<string> Zso(string iso, string name)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var input = File.OpenRead(iso))
        await using (var output = File.Create(path))
            await ZsoWriter.WriteAsync(input, output, 4_294_967_295L, null, CancellationToken.None);
        return path;
    }

    private GamesBackend WithLibrary(params string[] files) =>
        Backend(() => _dir, (_, _) => Task.FromResult<IReadOnlyList<LibraryGame>>([.. files.Select(InLibrary)]));

    [Fact]
    public async Task Iso_on_the_stick_finds_the_zso_of_the_library()
    {
        // Achado no teste real de 06/12/2026: o Bomberman do acervo é .zso e foi gravado como ISO; não era achado.
        var stick = Iso(Path.Combine("pen", "game.iso"), 40);
        var libZso = await Zso(stick, Path.Combine("acervo", "game.zso"));
        Assert.NotEqual(new FileInfo(stick).Length, new FileInfo(libZso).Length);

        var found = await WithLibrary(libZso).FindInLibraryAsync(_dir, StickGame(stick, new FileInfo(stick).Length), default);

        Assert.Equal(libZso, found);
    }

    [Fact]
    public async Task Zso_on_the_stick_finds_the_iso_of_the_library()
    {
        var libIso = Iso(Path.Combine("acervo", "game.iso"), 40);
        var stickZso = await Zso(libIso, Path.Combine("pen", "game.zso"));

        var found = await WithLibrary(libIso).FindInLibraryAsync(_dir, StickGame(stickZso, new FileInfo(stickZso).Length), default);

        Assert.Equal(libIso, found);
    }

    [Fact]
    public async Task Same_code_with_another_image_size_is_not_the_match()
    {
        var stick = Iso(Path.Combine("pen", "game.iso"), 40);
        var other = Iso(Path.Combine("acervo", "patch.iso"), 41);

        Assert.Null(await WithLibrary(other).FindInLibraryAsync(_dir, StickGame(stick, new FileInfo(stick).Length), default));
    }
}
