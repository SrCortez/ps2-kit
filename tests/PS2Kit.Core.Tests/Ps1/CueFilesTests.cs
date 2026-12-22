using System.Text;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class CueFilesTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-cuefiles-" + Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_tmp, "jogos");

    public CueFilesTests() => Directory.CreateDirectory(Folder);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private string Bin(string name, int sectors = 10, int extraBytes = 0, string? folder = null)
    {
        var path = Path.Combine(folder ?? Folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[VcdHeader.SectorSize * sectors + extraBytes]);
        return path;
    }

    /// <summary>One FILE per name; the first track is data, the others audio, each starting at <paramref name="index1"/>.</summary>
    private static string CueText(string[] files, int index1Frames = 0)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < files.Length; i++)
        {
            sb.Append($"FILE \"{files[i]}\" BINARY\r\n");
            sb.Append($"  TRACK {i + 1:00} {(i == 0 ? "MODE2/2352" : "AUDIO")}\r\n");
            var f = index1Frames;
            sb.Append($"    INDEX 01 {f / 4500:00}:{f / 75 % 60:00}:{f % 75:00}\r\n");
        }
        return sb.ToString();
    }

    private string Cue(string name, params string[] files) => CueAt(name, 0, files);

    private string CueAt(string name, int index1Frames, params string[] files)
    {
        var path = Path.Combine(Folder, name);
        File.WriteAllText(path, CueText(files, index1Frames));
        return path;
    }

    [Fact]
    public void Right_names_are_not_a_correction()
    {
        var bin = Bin("Jogo (USA).bin");
        var disc = CueFiles.Open(Cue("Jogo (USA).cue", "Jogo (USA).bin"));
        Assert.False(disc.Corrected);
        Assert.Equal([bin], disc.Paths);
    }

    [Fact]
    public void Case_and_subfolder_still_work()
    {
        var bin = Bin(Path.Combine("dados", "JOGO.BIN"));
        var disc = CueFiles.Open(Cue("Jogo.cue", "Dados\\jogo.bin"));
        Assert.False(disc.Corrected);
        Assert.Equal([bin], disc.Paths);
    }

    [Fact]
    public void Absolute_path_of_another_computer_uses_the_last_name()
    {
        var bin = Bin("Jogo.bin");
        var disc = CueFiles.Open(Cue("Outro nome.cue", "C:\\rips\\Jogo.bin"));
        Assert.True(disc.Corrected);
        Assert.Equal([bin], disc.Paths);
    }

    [Fact]
    public void One_file_with_the_name_of_the_cue()
    {
        Bin("Outro jogo.bin");
        var bin = Bin("Jogo (USA).bin");
        var disc = CueFiles.Open(Cue("Jogo (USA).cue", "jogo-renomeado.bin"));
        Assert.True(disc.Corrected);
        Assert.Equal([bin], disc.Paths);
    }

    [Fact]
    public void One_file_with_the_name_of_the_cue_may_be_an_img()
    {
        var img = Bin("Jogo (USA).img");
        var disc = CueFiles.Open(Cue("Jogo (USA).cue", "jogo-renomeado.bin"));
        Assert.True(disc.Corrected);
        Assert.Equal([img], disc.Paths);
    }

    [Fact]
    public void The_only_bin_of_a_folder_with_another_name_is_in_doubt()
    {
        // In a folder, only a name proves the link: a .cue left over from one game never takes the .bin of another.
        Bin("qualquer.bin");
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "outro.bin")));
        Assert.Equal(CueFiles.UnsureText("outro.bin", "Jogo", 1), e.Message);
    }

    [Fact]
    public void A_leftover_cue_never_takes_the_bin_of_another_game()
    {
        Bin("Spyro.bin", 20);
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Crash.cue", "Crash.bin")));
        Assert.Equal(
            "O .cue aponta para \"Crash.bin\", que não está junto dele, e não deu para saber qual .bin é o certo. " +
            "Deixe o .bin com o mesmo nome do .cue (\"Crash.bin\") ou gere o .cue de novo.", e.Message);
    }

    [Fact]
    public void The_doubt_of_many_tracks_teaches_the_track_names()
    {
        Assert.Equal(
            "O .cue aponta para \"x1.bin\", que não está junto dele, e não deu para saber qual .bin é o certo. " +
            "Deixe os .bin com o nome do .cue e o número da faixa, como \"Jogo (Track 1).bin\", ou gere o .cue de novo.",
            CueFiles.UnsureText("x1.bin", "Jogo", 2));
    }

    [Fact]
    public void The_note_names_the_file_used()
    {
        Assert.Equal("O .cue aponta para um arquivo com outro nome. Usei \"Jogo (USA).bin\", que está junto dele; o seu .cue não foi mudado.",
            CueFiles.NoteFor(["Jogo (USA).bin"]));
        Assert.Equal("O .cue aponta para arquivos com outro nome. Usei \"a (Track 1).bin\", \"a (Track 2).bin\" e \"a (Track 3).bin\", que estão junto dele; o seu .cue não foi mudado.",
            CueFiles.NoteFor(["a (Track 1).bin", "a (Track 2).bin", "a (Track 3).bin"]));
    }

    [Fact]
    public void Two_bins_and_no_match_is_in_doubt()
    {
        Bin("a.bin");
        Bin("b.bin");
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "outro.bin")));
        Assert.Equal(CueFiles.UnsureText("outro.bin", "Jogo", 1), e.Message);
    }

    [Fact]
    public void No_bin_at_all_keeps_the_old_message()
    {
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "outro.bin")));
        Assert.Equal("Falta o arquivo \"outro.bin\" deste jogo. Coloque todos os .bin junto do .cue.", e.Message);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("01")]
    public void Tracks_are_matched_by_number(string digits)
    {
        var t1 = Bin($"Jogo (USA) (Track {digits}).bin");
        var t2 = Bin("Jogo (USA) (Track 2).bin", 5);
        var t3 = Bin("Jogo (USA) (Track 3).bin", 5);
        var disc = CueFiles.Open(Cue("Jogo (USA).cue", "x1.bin", "x2.bin", "x3.bin"));
        Assert.True(disc.Corrected);
        Assert.Equal([t1, t2, t3], disc.Paths);
    }

    [Fact]
    public void Tracks_must_start_like_the_cue_even_when_it_is_the_only_one()
    {
        Bin("Game (Track 1).bin");
        Bin("Game (Track 2).bin", 5);
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "x1.bin", "x2.bin")));
        Assert.Equal(CueFiles.UnsureText("x1.bin", "Jogo", 2), e.Message);
    }

    [Fact]
    public void Tracks_of_two_names_are_not_mixed()
    {
        Bin("Game A (Track 1).bin");
        Bin("Game B (Track 2).bin", 5);
        Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "x1.bin", "x2.bin")));
    }

    [Fact]
    public void Two_files_for_one_track_is_in_doubt()
    {
        Bin("Jogo (Track 1).bin");
        Bin("Jogo (Track 01).bin");
        Bin("Jogo (Track 2).bin", 5);
        Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "x1.bin", "x2.bin")));
    }

    [Fact]
    public void One_missing_track_corrects_nothing()
    {
        Bin("Jogo (Track 1).bin");
        Bin("Jogo (Track 2).bin", 5);
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "x1.bin", "x2.bin", "x3.bin")));
        Assert.Equal(CueFiles.UnsureText("x1.bin", "Jogo", 3), e.Message);
    }

    [Fact]
    public void Tracks_of_another_game_are_not_used()
    {
        Bin("Outro (Track 1).bin");
        Bin("Outro (Track 2).bin", 5);
        Cue("Outro.cue", "Outro (Track 1).bin", "Outro (Track 2).bin");
        Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "x1.bin", "x2.bin")));
    }

    [Fact]
    public void A_size_that_is_not_whole_sectors_is_refused()
    {
        Bin("Jogo.bin", 10, extraBytes: 100);
        Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "outro.bin")));
    }

    [Fact]
    public void An_empty_file_is_refused()
    {
        Bin("Jogo.bin", 0);
        Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "outro.bin")));
    }

    [Fact]
    public void An_index_past_the_end_is_refused()
    {
        Bin("Jogo.bin", 10);
        Assert.Throws<Ps1FormatException>(() => CueFiles.Open(CueAt("Jogo.cue", 10, "outro.bin")));
    }

    [Fact]
    public void The_size_check_is_only_for_the_guessing_rules()
    {
        // As written, the .cue is trusted: the size is checked later, by the VCD header, with its own message.
        var bin = Bin("Jogo.bin", 10, extraBytes: 100);
        Assert.Equal([bin], CueFiles.Open(Cue("Jogo.cue", "Jogo.bin")).Paths);
    }

    [Fact]
    public void The_cue_keeps_its_bytes()
    {
        Bin("Jogo.bin");
        var cue = Cue("Jogo.cue", "C:\\rips\\outro.bin");
        var before = File.ReadAllBytes(cue);
        var stamp = File.GetLastWriteTimeUtc(cue);
        CueFiles.Open(cue);
        Assert.Equal(before, File.ReadAllBytes(cue));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(cue));
        Assert.Equal(["Jogo.bin", "Jogo.cue"], Directory.GetFiles(Folder).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Nothing_outside_the_folder_is_used()
    {
        Bin("Jogo.bin", folder: _tmp);
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Cue("Jogo.cue", "..\\Jogo.bin")));
        Assert.StartsWith("Falta o arquivo", e.Message);
    }

    [Fact]
    public void A_file_never_serves_two_files_of_the_sheet()
    {
        var sheet = CueParser.Parse(CueText(["x.bin", "y.bin"]));
        Assert.Null(CueFiles.Pick(sheet, "Jogo", true, [new CueCandidate("Jogo (Track 1).bin", 2352 * 10)]));
    }

    [Fact]
    public void Only_a_package_may_guess_its_only_image()
    {
        var sheet = CueParser.Parse(CueText(["x.bin"]));
        List<CueCandidate> files = [new("qualquer.bin", 2352 * 10), new("leia.txt", 3)];
        Assert.Null(CueFiles.Pick(sheet, "Jogo", false, files));
        Assert.Equal([0], CueFiles.Pick(sheet, "Jogo", true, files));
    }

    [Theory]
    [InlineData("Jogo.cue")]
    [InlineData("Jogo.ccd")]
    public void A_sheet_too_big_is_refused_without_reading_it(string name)
    {
        Bin("Jogo.bin");
        Bin("Jogo.img");
        var path = Path.Combine(Folder, name);
        File.WriteAllBytes(path, new byte[CueFiles.MaxSheetBytes + 1]);
        var ext = Path.GetExtension(name);
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(path));
        Assert.Equal($"O {ext} deste jogo é grande demais para ser um {ext} de verdade. Confira se é o arquivo certo ou gere a imagem de novo.", e.Message);
    }

    [Fact]
    public void A_ccd_needs_the_img_of_its_own_name()
    {
        File.WriteAllText(Path.Combine(Folder, "Jogo.ccd"), CcdParserTests.TwoTracks);
        Bin("imagem.img", 20);
        var e = Assert.Throws<Ps1FormatException>(() => CueFiles.Open(Path.Combine(Folder, "Jogo.ccd")));
        Assert.Equal(CcdParser.MissingImgText, e.Message);
    }

    [Fact]
    public void Pick_by_last_name_works_on_plain_names()
    {
        var sheet = CueParser.Parse(CueText(["C:/a/b/Jogo (Track 1).bin", "D:\\Jogo (Track 2).bin"]));
        var files = new List<CueCandidate>
        {
            new("Jogo (Track 2).bin", 2352 * 5), new("leia.txt", 3), new("Jogo (Track 1).bin", 2352 * 10),
        };
        Assert.Equal([2, 0], CueFiles.Pick(sheet, "Qualquer", false, files));
    }
}
