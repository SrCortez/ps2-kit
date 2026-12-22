using System.Runtime.Versioning;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Sharing;
using PS2Kit.Core.Tests.Art;

namespace PS2Kit.Core.Tests.Sharing;

/// <summary>Every removal and replacement of the stick edits goes through the <see cref="ITargetFiles"/> it is given.</summary>
[SupportedOSPlatform("windows")]
public sealed class TargetFilesRoutingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-routing-" + Guid.NewGuid().ToString("N"));

    /// <summary>Writes down each call and does it the way a pendrive would.</summary>
    private sealed class Recording : ITargetFiles
    {
        public List<string> Calls { get; } = [];

        public void Delete(string path)
        {
            Calls.Add("Delete " + Path.GetFileName(path));
            if (File.Exists(path)) File.Delete(path);
        }

        public void DeleteFolder(string path)
        {
            Calls.Add("DeleteFolder " + Path.GetFileName(path));
            throw new NetworkLibraryException(RecycledFiles.NoFolderText);
        }

        public void Replace(string from, string to)
        {
            Calls.Add("Replace " + Path.GetFileName(to));
            File.Move(from, to, overwrite: true);
        }

        // Creating and renaming are not written down here: these tests are about what is removed or replaced.
        public string NewFile(string path) => path;
        public void CreateFolder(string path) => Directory.CreateDirectory(path);
        public void Move(string from, string to) => File.Move(from, to, overwrite: false);
        public void MoveFolder(string from, string to) => Directory.Move(from, to);
        public void DeletePart(string path) => PermanentFiles.Instance.DeletePart(path);
    }

    private readonly Recording _files = new();

    public TargetFilesRoutingTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string Touch(string rel, string content = "x")
    {
        var p = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content);
        return p;
    }

    [Fact]
    public void Deleting_a_game_removes_the_iso_and_the_art_through_the_target()
    {
        var iso = Touch(@"DVD\SLUS_215.03.Jogo.iso");
        Touch(@"ART\SLUS_215.03_COV.png");
        var game = new InstalledGame(new GameCode("SLUS_215.03"), "t", GameStorage.IsoDvd, iso, 1, []);
        var plan = StickGameEdits.PlanDelete(_root, game, [game]);

        Assert.Empty(StickGameEdits.Delete(_root, plan, _files));

        Assert.Equal(["Delete SLUS_215.03.Jogo.iso", "Delete SLUS_215.03_COV.png"], _files.Calls);
    }

    [Fact]
    public void A_refused_folder_becomes_a_line_and_the_rest_goes_on()
    {
        var elf = Touch(@"APPS\Jogo\Jogo.ELF");
        Touch(@"ART\Jogo.ELF_COV.png");
        var game = new InstalledGame(new GameCode("SLUS_215.03"), "Jogo", GameStorage.IsoDvd, elf, 1, []);
        var plan = new DeletePlan(game, [], [Path.GetDirectoryName(elf)!], [Path.Combine(_root, "ART", "Jogo.ELF_COV.png")], null);

        var lines = StickGameEdits.Delete(_root, plan, _files);

        Assert.Single(lines);
        Assert.Contains("não apaga pastas", lines[0]);
        Assert.True(File.Exists(elf));
        Assert.Contains("Delete Jogo.ELF_COV.png", _files.Calls);
    }

    [Fact]
    public void Leftovers_go_through_the_target_and_a_card_folder_is_refused()
    {
        var art = Touch(@"ART\SLUS_999.99_COV.png");
        var card = Path.GetDirectoryName(Touch(@"POPS\SLUS_999.99\SLOT0.VMC"))!;
        var lines = StickLeftovers.Delete(_root, [
            new Leftover(LeftoverKind.Art, art, 1, true),
            new Leftover(LeftoverKind.Ps1Card, card, 1, false),
        ], _files);

        Assert.Equal(["Delete SLUS_999.99_COV.png", "DeleteFolder SLUS_999.99"], _files.Calls);
        Assert.Single(lines);
        Assert.True(Directory.Exists(card));
    }

    [Fact]
    public void Art_delete_and_import_go_through_the_target()
    {
        Touch(@"ART\SLUS_215.03_COV.jpg");
        Touch(@"ART\SLUS_215.03_ICO.png");
        Assert.Equal(1, ArtInstaller.DeleteArt(_root, "SLUS_215.03", ArtType.ICO, _files));
        Assert.Equal(["Delete SLUS_215.03_ICO.png"], _files.Calls);

        _files.Calls.Clear();
        var source = Path.Combine(_root, "origem");
        Directory.CreateDirectory(source);
        File.WriteAllBytes(Path.Combine(source, "SLUS_215.03_COV.png"), TestImages.Png(2, 2));
        Assert.Equal(1, ArtInstaller.ImportFolder(source, _root, overwrite: true, converter: null, files: _files));
        Assert.Equal(["Replace SLUS_215.03_COV.png", "Delete SLUS_215.03_COV.jpg"], _files.Calls);
        Assert.False(File.Exists(Path.Combine(_root, "ART", "SLUS_215.03_COV.png.part")));
    }

    [Fact]
    public void Configs_and_cheats_go_through_the_target_of_their_root()
    {
        string? asked = null;
        var store = new GameConfigStore(new VmcStore(_ => 1)) { FilesFor = r => { asked = r; return _files; } };
        var code = new GameCode("SLUS_215.03");

        store.Save(_root, code, new GameSettings { CompatModes = 1 });
        store.SaveCheats(_root, code, "Jogo", [new Cheat("Vida", ["90000000 00000000"])]);
        store.SaveCheats(_root, code, "Jogo", []);
        store.Save(_root, code, new GameSettings());

        Assert.Equal(_root, asked);
        Assert.Equal(["Replace SLUS_215.03.cfg", "Replace SLUS_215.03.cht", "Replace SLUS_215.03.cht.bak", "Delete SLUS_215.03.cht",
            "Delete SLUS_215.03.cfg"], _files.Calls);
    }

    [Fact]
    public void A_refusal_of_the_library_keeps_its_own_text_in_configs()
    {
        var store = new GameConfigStore(new VmcStore(_ => 1)) { FilesFor = _ => new Refusing() };
        var e = Assert.Throws<StickEditException>(() => store.Save(_root, new GameCode("SLUS_215.03"), new GameSettings { CompatModes = 1 }));
        Assert.Equal(NetworkLibrary.MovedText, e.Message);
        Assert.False(File.Exists(Path.Combine(_root, "CFG", "SLUS_215.03.cfg.part")));
    }

    private sealed class Refusing : ITargetFiles
    {
        public void Delete(string path) => throw new NetworkLibraryException(NetworkLibrary.MovedText);
        public void DeleteFolder(string path) => throw new NetworkLibraryException(NetworkLibrary.MovedText);
        public void Replace(string from, string to) => throw new NetworkLibraryException(NetworkLibrary.MovedText);
        public string NewFile(string path) => throw new NetworkLibraryException(NetworkLibrary.MovedText);
        public void CreateFolder(string path) => throw new NetworkLibraryException(NetworkLibrary.MovedText);
        public void Move(string from, string to) => throw new NetworkLibraryException(NetworkLibrary.MovedText);
        public void MoveFolder(string from, string to) => throw new NetworkLibraryException(NetworkLibrary.MovedText);
        public void DeletePart(string path) => throw new NetworkLibraryException(NetworkLibrary.MovedText);
    }
}
