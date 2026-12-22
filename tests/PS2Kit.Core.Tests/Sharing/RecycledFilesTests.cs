using System.Runtime.Versioning;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Library;
using PS2Kit.Core.Sharing;

namespace PS2Kit.Core.Tests.Sharing;

/// <summary>Removing and replacing in the network library, on real files inside the test's own temporary folder.</summary>
[SupportedOSPlatform("windows")]
public sealed class RecycledFilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-recycled-" + Guid.NewGuid().ToString("N"));
    private readonly string _games;
    private readonly string _lib;
    private readonly FakeBin _bin;
    private readonly TempFacts _facts = new();
    private NetworkFolder _library;

    /// <summary>The real answers of Windows, except that the temporary folder counts as an internal disk.</summary>
    internal sealed class TempFacts : IFolderFacts
    {
        private readonly WindowsFolderFacts _real = new(new NoDisks());
        public string? MovedVolume { get; set; }

        public DriveType TypeOf(string root) => DriveType.Fixed;
        public string? PhysicalVolumeOf(string folder) => MovedVolume ?? _real.PhysicalVolumeOf(folder);
        public string? RealPathOf(string folder) => _real.RealPathOf(folder);
        public bool IsLink(string path) => _real.IsLink(path);
        public DiskPlace PlaceOf(string folder) => DiskPlace.Internal;
        public bool Exists(string folder) => _real.Exists(folder);
        public IReadOnlyList<string> Entries(string folder) => _real.Entries(folder);
        public bool IsReadOnly(string folder) => _real.IsReadOnly(folder);

        /// <summary>When set, the walk below the library sees nothing: a link made after it (a race) is left to the check of each act.</summary>
        public bool BlindInside { get; set; }

        public InsideProblem? ProblemInside(string folder) => BlindInside ? null : _real.ProblemInside(folder);
    }

    internal sealed class NoDisks : IDiskCatalog
    {
        public IReadOnlyList<DiskInfo> List() => [];
    }

    /// <summary>Moves what it gets to its own folder; refuses everything when <see cref="Refuse"/> is set.</summary>
    internal sealed class FakeBin(string folder) : IRecycleBin
    {
        public List<string> Sent { get; } = [];
        public bool Refuse { get; set; }

        /// <summary>Refuses only the paths it answers true for.</summary>
        public Func<string, bool>? RefuseIf { get; set; }

        public void Send(string path)
        {
            if (Refuse || RefuseIf?.Invoke(path) == true) throw new IOException("A Lixeira recusou.");
            Directory.CreateDirectory(folder);
            File.Move(path, Path.Combine(folder, Guid.NewGuid().ToString("N") + Path.GetExtension(path)));
            Sent.Add(path);
        }
    }

    public RecycledFilesTests()
    {
        _games = Directory.CreateDirectory(Path.Combine(_dir, "Jogos")).FullName;
        _lib = Directory.CreateDirectory(Path.Combine(_dir, "PS2Rede")).FullName;
        Directory.CreateDirectory(Path.Combine(_lib, "DVD"));
        Directory.CreateDirectory(Path.Combine(_lib, "ART"));
        _bin = new FakeBin(Path.Combine(_dir, "Lixeira"));
        _library = new NetworkLibrary(_facts).Accept(_lib, Limits());
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private NetworkLibraryLimits Limits() => new([], [], [_games]);

    private RecycledFiles Files() => new(new NetworkLibrary(_facts), _library, Limits, _bin, () => [_games]);

    private string Game(out string link)
    {
        var original = Path.Combine(_games, "Jogo.iso");
        File.WriteAllBytes(original, [1, 2, 3, 4]);
        link = Path.Combine(_lib, "DVD", "SLUS_000.01.Jogo.iso");
        GameLink.Create(original, link);
        return original;
    }

    [Fact]
    public void Library_name_of_a_game_whose_original_stays_is_removed_directly()
    {
        var original = Game(out var link);
        Files().Delete(link);
        Assert.False(File.Exists(link));
        Assert.Empty(_bin.Sent);
        Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(original));
    }

    [Fact]
    public void Art_and_any_other_file_goes_to_the_recycle_bin()
    {
        var art = Path.Combine(_lib, "ART", "SLUS_000.01_COV.png");
        File.WriteAllText(art, "capa");
        Files().Delete(art);
        Assert.Equal([art], _bin.Sent);
    }

    [Fact]
    public void Game_whose_original_left_the_games_folder_goes_to_the_recycle_bin()
    {
        var original = Game(out var link);
        File.Move(original, Path.Combine(_dir, "fora.iso"));
        Files().Delete(link);
        Assert.Equal([link], _bin.Sent);
        Assert.True(File.Exists(Path.Combine(_dir, "fora.iso")));
    }

    [Fact]
    public void Refused_by_the_bin_nothing_changes()
    {
        var art = Path.Combine(_lib, "ART", "SLUS_000.01_COV.png");
        File.WriteAllText(art, "capa");
        _bin.Refuse = true;
        Assert.Throws<IOException>(() => Files().Delete(art));
        Assert.Equal("capa", File.ReadAllText(art));
    }

    [Fact]
    public void Outside_the_library_nothing_is_touched()
    {
        var original = Game(out _);
        Assert.Throws<NetworkLibraryException>(() => Files().Delete(original));
        Assert.Throws<NetworkLibraryException>(() => Files().Delete(Path.Combine(_lib, "DVD", "..", "..", "Jogos", "Jogo.iso")));
        Assert.True(File.Exists(original));
        Assert.Empty(_bin.Sent);
    }

    [Fact]
    public void Folders_are_never_removed()
    {
        var dvd = Path.Combine(_lib, "DVD");
        Assert.Throws<NetworkLibraryException>(() => Files().DeleteFolder(dvd));
        Assert.True(Directory.Exists(dvd));
    }

    [Fact]
    public void Replace_sends_the_old_file_to_the_bin_and_puts_the_new_one()
    {
        var cfg = Directory.CreateDirectory(Path.Combine(_lib, "CFG")).FullName;
        var old = Path.Combine(cfg, "SLUS_000.01.cfg");
        var part = old + ".part";
        File.WriteAllText(old, "velho");
        File.WriteAllText(part, "novo");
        Files().Replace(part, old);
        Assert.Equal("novo", File.ReadAllText(old));
        Assert.False(File.Exists(part));
        Assert.Equal([old], _bin.Sent);
    }

    [Fact]
    public void Replace_outside_the_library_changes_nothing()
    {
        var part = Path.Combine(_lib, "ART", "x.part");
        File.WriteAllText(part, "novo");
        var outside = Path.Combine(_games, "x.png");
        File.WriteAllText(outside, "meu");
        Assert.Throws<NetworkLibraryException>(() => Files().Replace(part, outside));
        Assert.Equal("meu", File.ReadAllText(outside));
        Assert.True(File.Exists(part));
    }

    [Fact]
    public void Library_on_another_volume_now_stops_everything()
    {
        Game(out var link);
        _facts.MovedVolume = @"\\?\Volume{99999999-0000-0000-0000-000000000009}\";
        var e = Assert.Throws<NetworkLibraryException>(() => Files().Delete(link));
        Assert.Equal(NetworkLibrary.MovedText, e.Message);
        Assert.True(File.Exists(link));
    }

    [Fact]
    public void Games_folder_moved_inside_the_library_later_stops_everything()
    {
        Game(out var link);
        var later = Directory.CreateDirectory(Path.Combine(_lib, "Jogos PS1")).FullName;
        var files = new RecycledFiles(new NetworkLibrary(_facts), _library, () => new NetworkLibraryLimits([], [], [_games, later]), _bin, () => [_games]);
        Assert.Throws<NetworkLibraryException>(() => files.Delete(link));
        Assert.True(File.Exists(link));
    }

    [Fact]
    public void A_read_only_original_sends_the_library_name_to_the_bin_and_keeps_its_mark()
    {
        var original = Game(out var link);
        File.SetAttributes(original, File.GetAttributes(original) | FileAttributes.ReadOnly);
        try
        {
            Files().Delete(link);
            Assert.Equal([link], _bin.Sent);
            Assert.False(File.Exists(link));
            Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(original));
            Assert.True(File.GetAttributes(original).HasFlag(FileAttributes.ReadOnly));
        }
        finally { File.SetAttributes(original, File.GetAttributes(original) & ~FileAttributes.ReadOnly); }   // the test's own file
    }

    [Fact]
    public void Deleting_a_game_stops_when_the_bin_refuses_its_file_and_keeps_its_art_and_settings()
    {
        var iso = Path.Combine(_lib, "DVD", "SLUS_000.01.Jogo.iso");
        File.WriteAllBytes(iso, [1, 2, 3, 4]);   // entered by copy: only the bin can take it
        var art = Path.Combine(_lib, "ART", "SLUS_000.01_COV.png");
        File.WriteAllText(art, "capa");
        var cfg = Directory.CreateDirectory(Path.Combine(_lib, "CFG")).FullName;
        File.WriteAllText(Path.Combine(cfg, "SLUS_000.01.cfg"), "x");
        var game = new PS2Kit.Core.Drive.InstalledGame(new PS2Kit.Core.Games.GameCode("SLUS_000.01"), "Jogo",
            PS2Kit.Core.Drive.GameStorage.IsoDvd, iso, 4, ["COV"], HasConfig: true);
        var plan = PS2Kit.Core.Client.StickGameEdits.PlanDelete(_lib, game, [game]);
        Assert.Contains(art, plan.ArtFiles);
        _bin.RefuseIf = p => p.EndsWith(".iso", StringComparison.OrdinalIgnoreCase);   // only the game file

        var failures = PS2Kit.Core.Client.StickGameEdits.Delete(_lib, plan, Files());

        Assert.NotEmpty(failures);
        Assert.True(File.Exists(iso));
        Assert.True(File.Exists(art));
        Assert.True(File.Exists(Path.Combine(cfg, "SLUS_000.01.cfg")));
        Assert.Empty(_bin.Sent);
    }
}
