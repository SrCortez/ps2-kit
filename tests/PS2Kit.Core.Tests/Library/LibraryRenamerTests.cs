using System.Text;
using PS2Kit.Core.Library;

namespace PS2Kit.Core.Tests.Library;

public sealed class LibraryRenamerTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid());
    private string Root => Path.Combine(_tmp, "acervo");
    private string RecordFile => Path.Combine(_tmp, "dados", "organizacao-acervo.json");

    public LibraryRenamerTests() => Directory.CreateDirectory(Root);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private string Put(string name, string content = "x")
    {
        var path = Path.Combine(Root, name);
        File.WriteAllText(path, content);
        return path;
    }

    private LibraryRename R(string from, string to) =>
        new(Path.Combine(Root, from), Path.Combine(Root, to), "", "teste");

    private LibraryRenamer Renamer() => new(RecordFile);

    private static string[] Names(string dir) => Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(n => n).ToArray()!;

    [Fact]
    public void Apply_renames_and_reports()
    {
        Put("Gun BR.iso");
        var renamer = Renamer();

        var report = renamer.Apply(Root, [R("Gun BR.iso", "SLUS_212.00.Gun (BR).iso")]);

        Assert.True(File.Exists(Path.Combine(Root, "SLUS_212.00.Gun (BR).iso")));
        Assert.False(File.Exists(Path.Combine(Root, "Gun BR.iso")));
        Assert.Single(report.Moved);
        Assert.Empty(report.Failures);
        Assert.Equal(1, renamer.UndoCount(Root));
    }

    [Fact]
    public void Record_keeps_moves_done_before_a_failure()
    {
        Put("a.iso");
        var renamer = Renamer();

        var report = renamer.Apply(Root, [R("a.iso", "A.One.iso"), R("b.iso", "B.Two.iso")]);

        Assert.Single(report.Moved);
        Assert.StartsWith("b.iso: o arquivo sumiu da pasta.", Assert.Single(report.Failures));
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(RecordFile));
        var moves = doc.RootElement.GetProperty("Moves");
        Assert.Equal(1, moves.GetArrayLength());
        Assert.Equal(Path.Combine(Root, "a.iso"), moves[0].GetProperty("From").GetString());
    }

    [Fact]
    public void Case_only_rename_changes_the_name()
    {
        Put("slus_200.01.Abc.iso");

        var report = Renamer().Apply(Root, [R("slus_200.01.Abc.iso", "SLUS_200.01.Abc.iso")]);

        Assert.Empty(report.Failures);
        Assert.Equal(["SLUS_200.01.Abc.iso"], Names(Root));
    }

    [Fact]
    public void Never_overwrites()
    {
        Put("old.iso", "original-old");
        var rename = R("old.iso", "New.iso");
        Put("New.iso", "original-new");

        var report = Renamer().Apply(Root, [rename]);

        Assert.Single(report.Failures);
        Assert.Empty(report.Moved);
        Assert.Equal("original-old", File.ReadAllText(Path.Combine(Root, "old.iso")));
        Assert.Equal("original-new", File.ReadAllText(Path.Combine(Root, "New.iso")));
    }

    [Fact]
    public void Undo_restores_in_reverse_and_clears_the_record()
    {
        Put("a.iso");
        Put("b.iso");
        var renamer = Renamer();
        renamer.Apply(Root, [R("a.iso", "A.One.iso"), R("b.iso", "B.Two.iso")]);

        var report = renamer.Undo(Root);

        Assert.Equal(["a.iso", "b.iso"], Names(Root));
        Assert.Equal(2, report.Moved.Count);
        Assert.Empty(report.Failures);
        Assert.Equal(0, renamer.UndoCount(Root));
        Assert.False(File.Exists(RecordFile));
    }

    [Fact]
    public void Undo_keeps_what_it_could_not_undo()
    {
        Put("a.iso");
        Put("b.iso");
        var renamer = Renamer();
        renamer.Apply(Root, [R("a.iso", "A.One.iso"), R("b.iso", "B.Two.iso")]);
        File.Move(Path.Combine(Root, "B.Two.iso"), Path.Combine(Root, "mexi.iso"));

        var report = renamer.Undo(Root);

        Assert.Single(report.Moved);
        Assert.Equal("B.Two.iso: não voltei o nome porque o arquivo mudou depois da organização.", Assert.Single(report.Failures));
        Assert.Equal(1, renamer.UndoCount(Root));
        Assert.Equal(["a.iso", "mexi.iso"], Names(Root));
    }

    [Fact]
    public void UndoCount_is_zero_for_another_folder()
    {
        Put("a.iso");
        var renamer = Renamer();
        renamer.Apply(Root, [R("a.iso", "A.One.iso")]);

        Assert.Equal(0, renamer.UndoCount(Path.Combine(_tmp, "outra")));
    }

    [Fact]
    public void Unreadable_record_counts_zero()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        File.WriteAllText(RecordFile, "{", Encoding.UTF8);
        var renamer = Renamer();

        Assert.Equal(0, renamer.UndoCount(Root));
        var report = renamer.Undo(Root);
        Assert.Empty(report.Moved);
        Assert.Empty(report.Failures);
    }

    [Fact]
    public void Apply_does_nothing_when_the_record_cannot_be_written()
    {
        Put("a.iso");
        var blocker = Path.Combine(_tmp, "bloqueio");
        File.WriteAllText(blocker, "x");
        var renamer = new LibraryRenamer(Path.Combine(blocker, "organizacao-acervo.json"));

        var report = renamer.Apply(Root, [R("a.iso", "A.One.iso")]);

        Assert.Empty(report.Moved);
        Assert.Equal("Não consegui gravar o registro que permite desfazer, na pasta de dados do programa. Confira se o disco do programa tem espaço livre e tente de novo.",
            Assert.Single(report.Failures));
        Assert.Equal(["a.iso"], Names(Root));
    }

    [Fact]
    public void Undo_of_a_case_only_rename_restores_the_original_case()
    {
        Put("slus_200.01.Abc.iso");
        var renamer = Renamer();
        renamer.Apply(Root, [R("slus_200.01.Abc.iso", "SLUS_200.01.Abc.iso")]);

        var report = renamer.Undo(Root);

        Assert.Empty(report.Failures);
        Assert.Equal(["slus_200.01.Abc.iso"], Names(Root));
        Assert.False(File.Exists(RecordFile));
    }

    [Theory]
    [InlineData("{\"Version\":1,\"LibraryFolder\":\"ROOT\",\"CreatedUtc\":\"2026-01-01T00:00:00Z\",\"Moves\":[null]}")]
    [InlineData("{\"Version\":1,\"LibraryFolder\":\"ROOT\",\"CreatedUtc\":\"2026-01-01T00:00:00Z\",\"Moves\":[{\"From\":\"\",\"To\":\"x\"}]}")]
    [InlineData("{\"Version\":1,\"LibraryFolder\":\"ROOT\",\"CreatedUtc\":\"2026-01-01T00:00:00Z\",\"Moves\":[{\"From\":\"a\"}]}")]
    public void Record_with_broken_moves_counts_zero(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        File.WriteAllText(RecordFile, json.Replace("ROOT", Root.Replace("\\", "\\\\")));
        var renamer = Renamer();

        Assert.Equal(0, renamer.UndoCount(Root));
        var report = renamer.Undo(Root);
        Assert.Empty(report.Moved);
        Assert.Empty(report.Failures);
    }

    [Fact]
    public void Invalid_name_is_reported_and_the_batch_goes_on()
    {
        Put("a.iso");
        Put("b.iso");

        var report = Renamer().Apply(Root, [R("a.iso", "A<>|\0.iso"), R("b.iso", "B.Two.iso")]);

        Assert.Single(report.Moved);
        Assert.Equal("a.iso: o Windows não aceitou este nome. Troque o nome à mão no Explorer.", Assert.Single(report.Failures));
    }

    [Fact]
    public void Apply_where_every_move_fails_keeps_the_previous_undo_record()
    {
        Put("a.iso");
        var renamer = Renamer();
        renamer.Apply(Root, [R("a.iso", "A.One.iso")]);
        Assert.Equal(1, renamer.UndoCount(Root));

        var report = renamer.Apply(Root, [R("nao-existe.iso", "X.iso")]);

        Assert.Empty(report.Moved);
        Assert.Single(report.Failures);
        Assert.Equal(1, renamer.UndoCount(Root));
    }

    private sealed class ProgramDied : Exception;

    [Fact]
    public void Dying_before_the_first_rename_keeps_the_previous_undo()
    {
        Put("a.iso");
        Put("b.iso");
        Renamer().Apply(Root, [R("a.iso", "A.One.iso")]);
        var dying = new LibraryRenamer(RecordFile) { BeforeMove = _ => throw new ProgramDied() };

        Assert.Throws<ProgramDied>(() => dying.Apply(Root, [R("b.iso", "B.Two.iso")]));

        var renamer = Renamer();
        Assert.Equal(1, renamer.UndoCount(Root));
        var report = renamer.Undo(Root);
        Assert.Empty(report.Failures);
        Assert.Equal(["a.iso", "b.iso"], Names(Root));
    }

    [Fact]
    public void Dying_right_after_a_rename_still_lets_it_be_undone()
    {
        Put("a.iso");
        Put("b.iso");
        Renamer().Apply(Root, [R("a.iso", "A.One.iso")]);
        // The file gets its new name and the program dies before confirming it in the record.
        var dying = new LibraryRenamer(RecordFile)
        {
            BeforeMove = m => { File.Move(m.From, m.To); throw new ProgramDied(); },
        };

        Assert.Throws<ProgramDied>(() => dying.Apply(Root, [R("b.iso", "B.Two.iso")]));

        var renamer = Renamer();
        Assert.Equal(["A.One.iso", "B.Two.iso"], Names(Root));
        Assert.Equal(2, renamer.UndoCount(Root));
        var report = renamer.Undo(Root);
        Assert.Empty(report.Failures);
        Assert.Equal(2, report.Moved.Count);
        Assert.Equal(["a.iso", "b.iso"], Names(Root));
        Assert.False(File.Exists(RecordFile));
    }

    [Fact]
    public void Dying_in_the_middle_of_a_round_keeps_the_renames_already_done_and_the_pending_one()
    {
        Put("a.iso");
        Put("b.iso");
        var calls = 0;
        var dying = new LibraryRenamer(RecordFile)
        {
            BeforeMove = m => { if (++calls == 2) { File.Move(m.From, m.To); throw new ProgramDied(); } },
        };

        Assert.Throws<ProgramDied>(() => dying.Apply(Root, [R("a.iso", "A.One.iso"), R("b.iso", "B.Two.iso")]));

        var renamer = Renamer();
        Assert.Equal(2, renamer.UndoCount(Root));
        renamer.Undo(Root);
        Assert.Equal(["a.iso", "b.iso"], Names(Root));
    }

    [Fact]
    public void A_pending_rename_that_did_not_happen_is_not_undone()
    {
        Put("a.iso");
        var dying = new LibraryRenamer(RecordFile) { BeforeMove = _ => throw new ProgramDied() };
        Assert.Throws<ProgramDied>(() => dying.Apply(Root, [R("a.iso", "A.One.iso")]));

        var renamer = Renamer();
        Assert.Equal(0, renamer.UndoCount(Root));
        var report = renamer.Undo(Root);
        Assert.Empty(report.Moved);
        Assert.Empty(report.Failures);
        Assert.Equal(["a.iso"], Names(Root));
    }

    [Fact]
    public void Undo_gives_the_name_back_to_a_file_left_with_the_temporary_name()
    {
        // A change of letter case goes through "X.ps2kit-tmp.iso"; the program died between the two steps.
        Put("slus_200.01.Abc.ps2kit-tmp.iso");
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        File.WriteAllText(RecordFile, System.Text.Json.JsonSerializer.Serialize(new
        {
            Version = 1,
            LibraryFolder = Root,
            CreatedUtc = DateTime.UtcNow,
            Moves = Array.Empty<object>(),
            Pending = new { From = Path.Combine(Root, "slus_200.01.Abc.iso"), To = Path.Combine(Root, "SLUS_200.01.Abc.iso") },
        }));
        var renamer = Renamer();

        Assert.Equal(1, renamer.UndoCount(Root));
        var report = renamer.Undo(Root);

        Assert.Empty(report.Failures);
        Assert.Equal(["slus_200.01.Abc.iso"], Names(Root));
        Assert.False(File.Exists(RecordFile));
    }

    [Fact]
    public void Dying_after_a_case_only_rename_still_lets_it_be_undone()
    {
        Put("slus_200.01.Abc.iso");
        var from = Path.Combine(Root, "slus_200.01.Abc.iso");
        var tmp = Path.Combine(Root, "x.tmp");
        var dying = new LibraryRenamer(RecordFile)
        {
            BeforeMove = m => { File.Move(m.From, tmp); File.Move(tmp, m.To); throw new ProgramDied(); },
        };
        Assert.Throws<ProgramDied>(() => dying.Apply(Root, [R("slus_200.01.Abc.iso", "SLUS_200.01.Abc.iso")]));
        Assert.Equal(["SLUS_200.01.Abc.iso"], Names(Root));

        var renamer = Renamer();
        Assert.Equal(1, renamer.UndoCount(Root));
        renamer.Undo(Root);

        Assert.Equal(["slus_200.01.Abc.iso"], Names(Root));
        Assert.True(File.Exists(from));
    }

    [Fact]
    public void Apply_refuses_a_rename_that_is_not_an_iso_inside_the_library()
    {
        Put("a.iso");
        Put("b.iso");
        Put("c.txt");
        var other = Path.Combine(_tmp, "outra");
        Directory.CreateDirectory(other);
        var leaves = new LibraryRename(Path.Combine(Root, "a.iso"), Path.Combine(other, "a.iso"), "", "teste");
        var notIso = new LibraryRename(Path.Combine(Root, "c.txt"), Path.Combine(Root, "c.iso"), "", "teste");

        var report = Renamer().Apply(Root, [leaves, notIso, R("b.iso", "B.Two.iso")]);

        Assert.Equal(new LibraryMove(Path.Combine(Root, "b.iso"), Path.Combine(Root, "B.Two.iso")), Assert.Single(report.Moved));
        Assert.Equal(2, report.Failures.Count);
        Assert.All(report.Failures, f => Assert.EndsWith("Atualize a lista e tente de novo.", f));
        Assert.Equal(["a.iso", "B.Two.iso", "c.txt"], Names(Root));
        Assert.Empty(Directory.GetFiles(other));
    }

    [Fact]
    public void A_bad_move_in_the_record_is_left_out_and_the_good_ones_stay()
    {
        Put("A.One.iso");
        var other = Path.Combine(_tmp, "outra");
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        File.WriteAllText(RecordFile, System.Text.Json.JsonSerializer.Serialize(new
        {
            Version = 1,
            LibraryFolder = Root,
            CreatedUtc = DateTime.UtcNow,
            Moves = new[]
            {
                new { From = Path.Combine(Root, "a.iso"), To = Path.Combine(Root, "A.One.iso") },
                new { From = Path.Combine(Root, "b.iso"), To = Path.Combine(other, "b.iso") },
            },
        }));
        var renamer = Renamer();

        Assert.Equal(1, renamer.UndoCount(Root));
        var report = renamer.Undo(Root);
        Assert.Single(report.Moved);
        Assert.Equal(["a.iso"], Names(Root));
    }

    [Fact]
    public void Record_of_another_folder_is_told_apart_from_no_record_and_survives_a_round_that_renames_nothing()
    {
        Put("a.iso");
        var other = Path.Combine(_tmp, "outra");
        Directory.CreateDirectory(other);
        var renamer = Renamer();
        Assert.False(renamer.HasOtherRecord(other));   // no record at all

        renamer.Apply(Root, [R("a.iso", "A.One.iso")]);
        Assert.False(renamer.HasOtherRecord(Root));
        Assert.True(renamer.HasOtherRecord(other));

        // A round in the other folder where nothing gets renamed must not cost the undo of this one.
        File.WriteAllText(Path.Combine(other, "old.iso"), "x");
        var failing = new LibraryRenamer(RecordFile) { BeforeMove = _ => throw new IOException("arquivo em uso") };
        var report = failing.Apply(other,
            [new LibraryRename(Path.Combine(other, "old.iso"), Path.Combine(other, "New.iso"), "", "teste"),
             new LibraryRename(Path.Combine(other, "sumiu.iso"), Path.Combine(other, "X.iso"), "", "teste")]);
        Assert.Empty(report.Moved);
        Assert.Equal(2, report.Failures.Count);
        Assert.Equal(1, renamer.UndoCount(Root));
    }

    [Fact]
    public void An_unreadable_record_counts_as_another_record()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        File.WriteAllText(RecordFile, "{\"Version\":99,\"LibraryFolder\":\"x\",\"Moves\":[]}");

        Assert.True(Renamer().HasOtherRecord(Root));
    }

    [Fact]
    public void Record_written_before_the_pending_note_existed_is_still_read()
    {
        Put("A.One.iso");
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        var json = "{\"Version\":1,\"LibraryFolder\":\"ROOT\",\"CreatedUtc\":\"2026-01-01T00:00:00Z\",\"Moves\":[{\"From\":\"ROOT\\\\a.iso\",\"To\":\"ROOT\\\\A.One.iso\"}]}";
        File.WriteAllText(RecordFile, json.Replace("ROOT", Root.Replace("\\", "\\\\")));
        var renamer = Renamer();

        Assert.Equal(1, renamer.UndoCount(Root));
        renamer.Undo(Root);
        Assert.Equal(["a.iso"], Names(Root));
    }

    [Fact]
    public void Record_whose_move_leaves_the_folder_is_unreadable()
    {
        Put("a.iso");
        var other = Path.Combine(_tmp, "outra");
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            Version = 1,
            LibraryFolder = Root,
            CreatedUtc = DateTime.UtcNow,
            Moves = new[] { new { From = Path.Combine(Root, "a.iso"), To = Path.Combine(other, "a.iso") } },
        });
        File.WriteAllText(RecordFile, json);
        var renamer = Renamer();

        Assert.Equal(0, renamer.UndoCount(Root));
        var report = renamer.Undo(Root);
        Assert.Empty(report.Moved);
        Assert.Empty(report.Failures);
    }
}
