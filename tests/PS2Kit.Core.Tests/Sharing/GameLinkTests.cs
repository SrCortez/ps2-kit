using System.Runtime.Versioning;
using System.Security.Cryptography;
using PS2Kit.Core.Sharing;

namespace PS2Kit.Core.Tests.Sharing;

/// <summary>Second names (NTFS hard links) of real files, all inside the test's own temporary folder.</summary>
[SupportedOSPlatform("windows")]
public sealed class GameLinkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-link-" + Guid.NewGuid().ToString("N"));
    private readonly string _games;
    private readonly string _library;

    public GameLinkTests()
    {
        _games = Directory.CreateDirectory(Path.Combine(_dir, "Jogos")).FullName;
        _library = Directory.CreateDirectory(Path.Combine(_dir, "PS2Rede", "DVD")).Parent!.FullName;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Original(string name = "Jogo (BR).iso", int size = 3 * 1024 * 1024)
    {
        var path = Path.Combine(_games, name);
        var bytes = new byte[size];
        new Random(7).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        return path;
    }

    private string LinkPath(string name = "SLUS_215.03.Jogo.iso") => Path.Combine(_library, "DVD", name);

    private static string Md5(string path) => Convert.ToHexString(MD5.HashData(File.ReadAllBytes(path)));

    private sealed record Snapshot(string Name, string Md5, DateTime Written, FileAttributes Attributes, long Length);

    private static Snapshot Take(string path)
    {
        var info = new FileInfo(path);
        return new Snapshot(info.Name, Md5(path), info.LastWriteTimeUtc, info.Attributes, info.Length);
    }

    [Fact]
    public void Creating_is_the_same_file_and_does_not_change_the_original()
    {
        var original = Original();
        var before = Take(original);

        Assert.True(GameLink.CanLink(original, _library));
        GameLink.Create(original, LinkPath());

        Assert.True(GameLink.IsSameFile(original, LinkPath()));
        Assert.Equal(2, GameLink.NameCount(original));
        Assert.Equal(before, Take(original));
        Assert.Equal(before.Md5, Md5(LinkPath()));
    }

    [Fact]
    public void Renaming_the_second_name_keeps_the_original()
    {
        var original = Original();
        var before = Take(original);
        GameLink.Create(original, LinkPath());

        File.Move(LinkPath(), LinkPath("SLUS_215.03.Outro nome.iso"));

        Assert.Equal(before, Take(original));
        Assert.True(GameLink.IsSameFile(original, LinkPath("SLUS_215.03.Outro nome.iso")));
    }

    [Fact]
    public void Removing_the_second_name_keeps_the_original()
    {
        var original = Original();
        var before = Take(original);
        GameLink.Create(original, LinkPath());

        Assert.True(GameLink.RemoveSecondName(LinkPath(), [_games]));

        Assert.False(File.Exists(LinkPath()));
        Assert.Equal(before, Take(original));
        Assert.Equal(1, GameLink.NameCount(original));
    }

    [Fact]
    public void Existing_destination_is_refused_and_kept()
    {
        var original = Original();
        File.WriteAllText(LinkPath(), "outra coisa");

        Assert.Throws<IOException>(() => GameLink.Create(original, LinkPath()));

        Assert.Equal("outra coisa", File.ReadAllText(LinkPath()));
        Assert.Equal(1, GameLink.NameCount(original));
    }

    [Fact]
    public void A_copy_with_the_same_content_is_not_the_same_file()
    {
        var original = Original();
        File.Copy(original, LinkPath());
        Assert.Equal(Md5(original), Md5(LinkPath()));
        Assert.False(GameLink.IsSameFile(original, LinkPath()));
        // A copy is the only name of its file: it is never removed directly.
        Assert.False(GameLink.RemoveSecondName(LinkPath(), [_games]));
        Assert.True(File.Exists(LinkPath()));
    }

    [Fact]
    public void Folder_whose_volume_cannot_be_told_cannot_link()
    {
        var original = Original();
        Assert.False(GameLink.CanLink(original, Path.Combine(_dir, "nao-existe")));
        Assert.False(GameLink.CanLink(Path.Combine(_games, "nao-existe.iso"), _library));
        Assert.False(GameLink.CanLink(original, @"\\servidor\pasta"));
    }

    [Fact]
    public void State_tells_where_the_original_is()
    {
        var original = Original();
        GameLink.Create(original, LinkPath());
        Assert.Equal(LinkState.OriginalInGamesFolder, GameLink.StateOf(LinkPath(), [_games]));

        // Renamed in the games folder (Organizar nomes do acervo): still the original.
        var renamed = Path.Combine(_games, "SLUS_215.03.Jogo (BR).iso");
        File.Move(original, renamed);
        Assert.Equal(LinkState.OriginalInGamesFolder, GameLink.StateOf(LinkPath(), [_games]));

        // Moved out of the games folder (as the Recycle Bin does): elsewhere.
        var elsewhere = Directory.CreateDirectory(Path.Combine(_dir, "Lixeira")).FullName;
        File.Move(renamed, Path.Combine(elsewhere, "x.iso"));
        Assert.Equal(LinkState.OriginalElsewhere, GameLink.StateOf(LinkPath(), [_games]));
        Assert.False(GameLink.RemoveSecondName(LinkPath(), [_games]));
        Assert.True(File.Exists(LinkPath()));

        // Gone for good: the second name is the only one left.
        File.Delete(Path.Combine(elsewhere, "x.iso"));
        Assert.Equal(LinkState.OnlyCopy, GameLink.StateOf(LinkPath(), [_games]));
        Assert.False(GameLink.RemoveSecondName(LinkPath(), [_games]));
        Assert.True(File.Exists(LinkPath()));
    }

    [Fact]
    public void A_file_with_three_names_loses_only_the_one_of_the_library()
    {
        var original = Original();
        var third = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, "Outro")).FullName, "terceiro.iso");
        GameLink.Create(original, LinkPath());
        GameLink.Create(original, third);
        Assert.Equal(3, GameLink.NameCount(original));

        Assert.True(GameLink.RemoveSecondName(LinkPath(), [_games]));

        Assert.True(File.Exists(original));
        Assert.True(File.Exists(third));
        Assert.Equal(2, GameLink.NameCount(original));
    }

    [Fact]
    public void Removing_refuses_when_only_names_outside_the_games_folder_remain()
    {
        var original = Original();
        var third = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, "Outro")).FullName, "terceiro.iso");
        GameLink.Create(original, LinkPath());
        GameLink.Create(original, third);
        File.Delete(original);

        Assert.False(GameLink.RemoveSecondName(LinkPath(), [_games]));
        Assert.Equal(LinkState.OriginalElsewhere, GameLink.StateOf(LinkPath(), [_games]));
    }

    [Fact]
    public void Games_folder_given_by_another_spelling_still_counts()
    {
        var original = Original();
        GameLink.Create(original, LinkPath());
        var spelled = _games.ToUpperInvariant() + @"\..\" + Path.GetFileName(_games) + @"\";
        Assert.Equal(LinkState.OriginalInGamesFolder, GameLink.StateOf(LinkPath(), [spelled]));
    }

    [Fact]
    public void Library_name_in_use_by_another_program_is_reported()
    {
        var original = Original();
        GameLink.Create(original, LinkPath());
        // The server on the PC reads the game by its library name.
        using (new FileStream(LinkPath(), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<IOException>(() => GameLink.RemoveSecondName(LinkPath(), [_games]));
        Assert.True(File.Exists(LinkPath()));
        Assert.Equal(2, GameLink.NameCount(original));
    }

    [Fact]
    public void While_the_library_name_goes_the_original_cannot_be_removed_nor_renamed()
    {
        var original = Original();
        var before = Take(original);
        GameLink.Create(original, LinkPath());
        var checkedWindow = false;

        Assert.True(GameLink.RemoveSecondName(LinkPath(), [_games], held =>
        {
            Assert.Equal(original, held, ignoreCase: true);
            Assert.Throws<IOException>(() => File.Delete(original));
            Assert.Throws<IOException>(() => File.Move(original, original + ".outro"));
            checkedWindow = true;
        }));

        Assert.True(checkedWindow);
        Assert.False(File.Exists(LinkPath()));
        Assert.Equal(before, Take(original));
        Assert.Equal(1, GameLink.NameCount(original));
    }

    [Fact]
    public void A_read_only_original_is_not_removed_and_its_mark_is_not_changed()
    {
        var original = Original();
        GameLink.Create(original, LinkPath());
        File.SetAttributes(original, File.GetAttributes(original) | FileAttributes.ReadOnly);
        try
        {
            var before = Take(original);
            Assert.False(GameLink.RemoveSecondName(LinkPath(), [_games]));
            Assert.True(File.Exists(LinkPath()));
            Assert.Equal(before, Take(original));
            Assert.True(File.GetAttributes(original).HasFlag(FileAttributes.ReadOnly));
        }
        finally { File.SetAttributes(original, File.GetAttributes(original) & ~FileAttributes.ReadOnly); }   // the test's own file
    }

    [Fact]
    public void State_of_a_file_that_cannot_be_read_is_unknown()
    {
        Assert.Equal(LinkState.Unknown, GameLink.StateOf(LinkPath("nao-existe.iso"), [_games]));
    }
}
