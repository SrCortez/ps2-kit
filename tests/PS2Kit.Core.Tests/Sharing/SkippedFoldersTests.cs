using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Sharing;

namespace PS2Kit.Core.Tests.Sharing;

/// <summary>A network library left inside (or around) the games folder by an old settings file is never part of the games folder.</summary>
public sealed class SkippedFoldersTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-skip-" + Guid.NewGuid().ToString("N"));

    public SkippedFoldersTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string? NoReal(string path) => null;

    [Fact]
    public void The_library_inside_the_games_folder_is_skipped_by_text_and_by_real_place()
    {
        Assert.Equal([@"D:\Acervo PS2\PS2Rede"], SkippedFolders.In(@"D:\Acervo PS2", @"d:\acervo ps2\PS2Rede\", NoReal));
        Assert.Equal([@"D:\Acervo PS2\Sub"], SkippedFolders.In(@"D:\Acervo PS2\Sub", @"D:\Acervo PS2", NoReal));   // all of it
        Assert.Equal([@"D:\Acervo PS2"], SkippedFolders.In(@"D:\Acervo PS2", @"D:\Acervo PS2", NoReal));
        Assert.Empty(SkippedFolders.In(@"D:\Acervo PS2", @"D:\PS2Rede", NoReal));
        Assert.Empty(SkippedFolders.In(@"D:\Acervo PS2", null, NoReal));

        // X:\ is another letter of D:\Acervo PS2: the library kept as D:\Acervo PS2\Rede is skipped as X:\Rede.
        string? Real(string p) => p.StartsWith(@"X:\", StringComparison.OrdinalIgnoreCase) ? @"D:\Acervo PS2" + p[2..].TrimEnd('\\') : null;
        Assert.Equal([@"X:\Rede"], SkippedFolders.In(@"X:\", @"D:\Acervo PS2\Rede", Real));

        Assert.True(SkippedFolders.Covers([@"D:\Acervo PS2\PS2Rede"], @"D:\Acervo PS2\PS2Rede\DVD\a.iso"));
        Assert.False(SkippedFolders.Covers([@"D:\Acervo PS2\PS2Rede"], @"D:\Acervo PS2\PS2Rede2\a.iso"));
    }

    [Fact]
    public async Task The_listing_of_the_games_folder_leaves_the_library_out()
    {
        var games = Directory.CreateDirectory(Path.Combine(_dir, "Acervo PS2")).FullName;
        var lib = Directory.CreateDirectory(Path.Combine(games, "PS2Rede", "DVD")).Parent!.FullName;
        File.WriteAllBytes(Path.Combine(games, "Fora.iso"), [1]);
        File.WriteAllBytes(Path.Combine(lib, "DVD", "Dentro.iso"), [1]);
        File.WriteAllBytes(Path.Combine(games, "Fora.zso"), [1]);
        File.WriteAllBytes(Path.Combine(lib, "DVD", "Dentro.zso"), [1]);

        var index = new LibraryIndex(Path.Combine(_dir, "indice.json"),
            p => throw new InvalidDataException("não é ISO"))
        { Skip = g => SkippedFolders.In(g, lib, NoReal) };
        var listed = await index.LoadAsync(games, null, CancellationToken.None);
        Assert.Equal(["Fora.iso"], listed.Select(g => Path.GetFileName(g.Path)));

        var zso = new LibraryZsoConverter(Path.Combine(_dir, "conversoes.json"), _ => long.MaxValue, new NoBin())
        { Skip = g => SkippedFolders.In(g, lib, NoReal) };
        Assert.Equal(["Fora.zso"], zso.Plan(games).Select(z => Path.GetFileName(z.ZsoPath)));

        var ps1 = new PS2Kit.Core.Ps1.Ps1Library(Path.Combine(_dir, "ps1.json")) { Skip = g => SkippedFolders.In(g, lib, NoReal) };
        File.WriteAllBytes(Path.Combine(lib, "Dentro.cue"), [1]);
        Assert.DoesNotContain(await ps1.LoadAsync(games, null, CancellationToken.None), g => g.Key.Contains("PS2Rede", StringComparison.Ordinal));
    }

    private sealed class NoBin : IRecycleBin
    {
        public void Send(string path) => throw new IOException("sem Lixeira neste teste");
    }
}
