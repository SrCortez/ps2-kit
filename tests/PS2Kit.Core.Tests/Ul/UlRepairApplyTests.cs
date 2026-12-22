using System.Text.Json.Nodes;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

public sealed class UlRepairApplyTests : IDisposable
{
    private readonly UlSample _s = new();

    public void Dispose() => _s.Dispose();

    private static readonly UlSample.Titles Base = new(("SLUS_203.12", "Final Fantasy X"), ("SLES_500.01", "Gran Turismo 4"), ("SCUS_971.13", "Ico"));
    private static readonly DateTime Now = new(2026, 12, 17, 10, 20, 30, DateTimeKind.Local);

    private UlRepairPlan Examine(ITitleLookup? titles = null) => UlRepair.Examine(_s.Root, titles ?? Base, UlSample.Limits);

    private static List<UlChoice> Checked(UlRepairPlan p) => p.Rows.Where(r => r.CanChoose && r.Checked).Select(r => new UlChoice(r)).ToList();

    private UlRepairResult Apply(UlRepairPlan p, IReadOnlyList<UlChoice> c, Action<UlRepairStep>? onStep = null, bool rollBack = true, DateTime? now = null) =>
        UlRepair.Apply(p, c, Base, UlSample.Limits, now ?? Now, onStep, rollBack);

    private async Task<(UlEntry A, UlEntry B, UlEntry C)> ThreeGamesAsync()
    {
        var a = await _s.PutAsync("SCUS_971.13", "Ico");
        var b = await _s.PutAsync("SLES_500.01", "Gran Turismo 4");
        var c = await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        return (a, b, c);
    }

    /// <summary>The cfg is lost and FFX's parts were renamed by someone: bringing it back renames them to the base title.</summary>
    private async Task<(UlEntry Ffx, UlRepairPlan Plan, List<UlChoice> Choices)> LostNameAsync()
    {
        var (_, _, c) = await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var lost = new UlEntry("Nome Esquecido", c.Code, c.Parts, c.Media);
        for (int i = 0; i < c.Parts; i++) File.Move(_s.PartPath(c, i), Path.Combine(_s.Root, lost.PartFileName(i)));
        var p = Examine();
        Assert.Contains(p.Rows, r => r.Name is { Matches: false });
        return (c, p, Checked(p));
    }

    [Fact]
    public async Task Apply_brings_back_three_games_and_the_scan_shows_them()
    {
        await ThreeGamesAsync();
        var original = File.ReadAllBytes(_s.Cfg);
        File.Delete(_s.Cfg);
        var p = Examine();

        var r = Apply(p, Checked(p));

        Assert.Equal(3, r.GamesInList);
        Assert.Equal(original, File.ReadAllBytes(_s.Cfg));
        var games = DriveScanner.Scan(_s.Root);
        Assert.Equal(["Final Fantasy X", "Gran Turismo 4", "Ico"], games.Select(g => g.Title).Order());
        Assert.Equal(Path.Combine(_s.Root, "PS2KIT", "ul", "20261217-102030"), r.BackupFolder);
        Assert.False(File.Exists(Path.Combine(r.BackupFolder, "ul.cfg")));   // there was none to keep
        Assert.Equal("pronto", JsonNode.Parse(File.ReadAllText(Path.Combine(r.BackupFolder, "conserto.json")))!["State"]!.GetValue<string>());
        Assert.False(Examine().HasWork);
    }

    [Fact]
    public async Task Old_cfg_is_kept_byte_for_byte_before_anything_changes()
    {
        var (a, _, _) = await ThreeGamesAsync();
        for (int i = 0; i < a.Parts; i++) File.Delete(_s.PartPath(a, i));
        var old = File.ReadAllBytes(_s.Cfg);
        var p = Examine();
        string? folder = null;

        Apply(p, Checked(p), step =>
        {
            if (step != UlRepairStep.BackupWritten) return;
            folder = Directory.GetDirectories(Path.Combine(_s.Root, "PS2KIT", "ul")).Single();
            Assert.Equal(old, File.ReadAllBytes(Path.Combine(folder, "ul.cfg")));
            Assert.Equal(old, File.ReadAllBytes(_s.Cfg));
        });

        Assert.Equal(old, File.ReadAllBytes(Path.Combine(folder!, "ul.cfg")));
        Assert.Equal(old[64..], File.ReadAllBytes(_s.Cfg));
    }

    [Fact]
    public async Task Apply_renames_parts_and_the_record_points_to_them()
    {
        var (c, p, choices) = await LostNameAsync();

        Apply(p, choices);

        var entry = UlCfgFile.Read(_s.Root).Single(e => e.Code == c.Code);
        Assert.Equal("Final Fantasy X", entry.Name);
        for (int i = 0; i < c.Parts; i++) Assert.True(File.Exists(_s.PartPath(entry, i)));
        Assert.DoesNotContain(Directory.GetFiles(_s.Root, "ul.*.SLUS_203.12.*"), f => !Path.GetFileName(f).StartsWith($"ul.{UsbaCrc32.Compute("Final Fantasy X"):X8}", StringComparison.Ordinal));
        Assert.False(Examine().HasWork);
    }

    [Fact]
    public async Task Apply_refuses_when_the_drive_changed_after_the_plan()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var p = Examine();
        File.WriteAllBytes(Path.Combine(_s.Root, "ul.0000ABCD.SLUS_200.00.00"), [1]);
        var before = _s.Contents(skipKitFolder: false);

        var e = Assert.Throws<StickEditException>(() => Apply(p, Checked(p)));
        Assert.Equal("O pendrive mudou depois que esta lista foi montada. Nada foi gravado; abra Recuperar jogos de novo.", e.Message);
        Assert.Equal(before, _s.Contents(skipKitFolder: false));
        Assert.False(Directory.Exists(Path.Combine(_s.Root, "PS2KIT")));

        p = Examine();
        File.WriteAllBytes(_s.Cfg, new byte[64]);
        Assert.Throws<StickEditException>(() => Apply(p, Checked(p)));
        Assert.False(Directory.Exists(Path.Combine(_s.Root, "PS2KIT")));
    }

    [Fact]
    public async Task Apply_never_overwrites_an_existing_part()
    {
        var (c, p, choices) = await LostNameAsync();
        File.WriteAllBytes(_s.PartPath(c, 2), [7]);   // someone put a file where a renamed part would go
        var before = _s.Contents(skipKitFolder: false);

        Assert.Throws<StickEditException>(() => Apply(p, choices));

        Assert.Equal(before, _s.Contents(skipKitFolder: false));
        Assert.Equal([7], File.ReadAllBytes(_s.PartPath(c, 2)));
    }

    [Theory]
    [InlineData(UlRepairStep.BackupWritten)]
    [InlineData(UlRepairStep.PartRenamed)]
    [InlineData(UlRepairStep.CfgWritten)]
    [InlineData(UlRepairStep.StateWritten)]
    public async Task Failure_at_any_step_puts_everything_back(UlRepairStep failAt)
    {
        var (_, p, choices) = await LostNameAsync();
        var before = _s.Contents();

        var e = Assert.Throws<StickEditException>(() => Apply(p, choices, s => { if (s == failAt) throw new IOException("falhou"); }));

        Assert.Equal("Não consegui gravar a lista. Tudo voltou a ser como era. Confira se o pendrive está bem conectado e tente de novo.", e.Message);
        Assert.IsType<IOException>(e.InnerException);
        Assert.Equal(before, _s.Contents());
        Assert.Null(UlRepairUndo.Latest(_s.Root));
        Assert.False(Examine().Interrupted);
    }

    [Fact]
    public async Task Failure_in_the_middle_of_the_renames_puts_back_the_ones_done()
    {
        var (_, p, choices) = await LostNameAsync();
        var before = _s.Contents();
        int n = 0;

        Assert.Throws<StickEditException>(() => Apply(p, choices, s => { if (s == UlRepairStep.PartRenamed && ++n == 2) throw new IOException("falhou"); }));

        Assert.Equal(before, _s.Contents());
    }

    [Theory]
    [InlineData(UlRepairStep.BackupWritten)]
    [InlineData(UlRepairStep.PartRenamed)]
    [InlineData(UlRepairStep.CfgWritten)]
    public async Task Killed_at_any_step_can_be_undone(UlRepairStep killedAt)
    {
        var (_, p, choices) = await LostNameAsync();
        var before = _s.Contents();

        Assert.ThrowsAny<Exception>(() => Apply(p, choices, s => { if (s == killedAt) throw new IOException("morreu"); }, rollBack: false));

        var again = Examine();
        Assert.True(again.Interrupted);
        Assert.False(again.HasWork);
        var e = Assert.Throws<StickEditException>(() => Apply(again, Checked(again), now: Now.AddMinutes(1)));
        Assert.Equal(UlRepair.InterruptedText, e.Message);

        var info = UlRepairUndo.Latest(_s.Root)!;
        Assert.True(info.Interrupted);
        UlRepairUndo.Undo(_s.Root, info);

        Assert.Equal(before, _s.Contents());
        Assert.Null(UlRepairUndo.Latest(_s.Root));
        Assert.False(Examine().Interrupted);
    }

    [Fact]
    public async Task Undo_returns_the_old_cfg_and_the_old_part_names()
    {
        var (c, _, _) = await ThreeGamesAsync();
        SetName(2, "FFX meu");   // the record does not match its parts any more
        var before = _s.Contents();
        var p = UlRepair.Examine(_s.Root, null, UlSample.Limits);
        var row = Assert.Single(p.Rows);
        Assert.Equal(new UlName("FFX meu", false), row.Name);
        Apply(p, [new UlChoice(row)]);
        Assert.NotEqual(before, _s.Contents());

        var info = UlRepairUndo.Latest(_s.Root)!;
        Assert.False(info.Interrupted);
        Assert.Equal(Now, info.WhenLocal);
        UlRepairUndo.Undo(_s.Root, info);

        Assert.Equal(before, _s.Contents());
        for (int i = 0; i < c.Parts; i++) Assert.True(File.Exists(_s.PartPath(c, i)));
    }

    [Fact]
    public async Task Undo_of_a_missing_cfg_deletes_only_the_one_we_made()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var p = Examine();
        Apply(p, Checked(p));

        UlRepairUndo.Undo(_s.Root, UlRepairUndo.Latest(_s.Root)!);

        Assert.False(File.Exists(_s.Cfg));
    }

    [Fact]
    public async Task Undo_refuses_after_the_list_changed()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var p = Examine();
        Apply(p, Checked(p));
        UlCfgFile.Add(_s.Root, new UlEntry("Outro", new GameCode("SLUS_200.00"), 1, DiscMedia.CD));
        var before = _s.Contents(skipKitFolder: false);

        var e = Assert.Throws<StickEditException>(() => UlRepairUndo.Undo(_s.Root, UlRepairUndo.Latest(_s.Root)!));

        Assert.StartsWith("A lista mudou depois do conserto", e.Message);
        Assert.Contains(Path.Combine("PS2KIT", "ul", "20261217-102030"), e.Message);
        Assert.Equal(before, _s.Contents(skipKitFolder: false));
    }

    [Fact]
    public async Task Undo_refuses_before_moving_when_one_part_is_not_as_left()
    {
        var (c, p, choices) = await LostNameAsync();
        Apply(p, choices);
        var now = UlCfgFile.Read(_s.Root).Single(e => e.Code == c.Code);
        using (var f = new FileStream(_s.PartPath(now, 2), FileMode.Open)) f.SetLength(5);   // the last part is not as the repair left it
        var before = _s.Contents(skipKitFolder: false);

        var e = Assert.Throws<StickEditException>(() => UlRepairUndo.Undo(_s.Root, UlRepairUndo.Latest(_s.Root)!));

        Assert.StartsWith("As partes renomeadas não estão mais como o conserto deixou", e.Message);
        Assert.Contains("Não apague a pasta do conserto", e.Message);
        Assert.Equal(before, _s.Contents(skipKitFolder: false));
    }

    [Fact]
    public async Task Undo_twice_has_nothing_to_undo()
    {
        var (_, p, choices) = await LostNameAsync();
        Apply(p, choices);
        UlRepairUndo.Undo(_s.Root, UlRepairUndo.Latest(_s.Root)!);

        Assert.Null(UlRepairUndo.Latest(_s.Root));
    }

    [Theory]
    [InlineData("..\\ul.30C76171.SLUS_203.12.00")]
    [InlineData("C:\\x")]
    [InlineData("DVD\\a.iso")]
    [InlineData("ul.cfg")]
    public async Task Record_with_a_path_or_another_file_name_is_not_trusted(string name)
    {
        var (_, p, choices) = await LostNameAsync();
        var r = Apply(p, choices);
        var json = Path.Combine(r.BackupFolder, "conserto.json");
        var node = JsonNode.Parse(File.ReadAllText(json))!;
        node["Renames"]![0]!["From"] = name;
        File.WriteAllText(json, node.ToJsonString());

        Assert.Null(UlRepairUndo.Latest(_s.Root));
        node["Renames"]![0]!["From"] = node["Renames"]![1]!["From"]!.GetValue<string>();
        node["Renames"]![0]!["To"] = name;
        File.WriteAllText(json, node.ToJsonString());
        Assert.Null(UlRepairUndo.Latest(_s.Root));
    }

    [Fact]
    public async Task Kept_copy_that_does_not_match_its_sum_is_not_trusted()
    {
        var (a, _, _) = await ThreeGamesAsync();
        for (int i = 0; i < a.Parts; i++) File.Delete(_s.PartPath(a, i));
        var p = Examine();
        var r = Apply(p, Checked(p));
        File.WriteAllBytes(Path.Combine(r.BackupFolder, "ul.cfg"), new byte[64]);

        Assert.Null(UlRepairUndo.Latest(_s.Root));
    }

    [Fact]
    public async Task Two_repairs_in_the_same_second_use_different_folders()
    {
        var (a, b, _) = await ThreeGamesAsync();
        for (int i = 0; i < a.Parts; i++) File.Delete(_s.PartPath(a, i));
        var p = Examine();
        var r1 = Apply(p, Checked(p));
        for (int i = 0; i < b.Parts; i++) File.Delete(_s.PartPath(b, i));
        p = Examine();
        var r2 = Apply(p, Checked(p));

        Assert.NotEqual(r1.BackupFolder, r2.BackupFolder);
        Assert.EndsWith("20261217-102030-2", r2.BackupFolder);
        Assert.Equal(r2.BackupFolder, UlRepairUndo.Latest(_s.Root)!.Folder);
    }

    [Fact]
    public async Task Kept_names_help_to_find_the_name_later()
    {
        var (_, _, c) = await ThreeGamesAsync();
        SetName(2, "Meu FFX");
        var renamed = new UlEntry("Meu FFX", c.Code, c.Parts, c.Media);
        for (int i = 0; i < c.Parts; i++) File.Move(_s.PartPath(c, i), _s.PartPath(renamed, i));
        File.WriteAllBytes(Path.Combine(_s.Root, "ul.0000ABCD.SLUS_200.00.00"), [1]);
        var p = Examine();
        Apply(p, Checked(p));   // nothing to fix for FFX: the copy of today keeps "Meu FFX"
        File.Delete(_s.Cfg);

        var row = UlRepair.Examine(_s.Root, null, UlSample.Limits).Rows.Single(r => r.Code?.Value == "SLUS_203.12");

        Assert.Equal(new UlName("Meu FFX", true), row.Name);
    }

    private void SetName(int index, string name)
    {
        var all = File.ReadAllBytes(_s.Cfg);
        all.AsSpan(index * 64, 32).Clear();
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(all, index * 64);
        File.WriteAllBytes(_s.Cfg, all);
    }

    // ---- review of 17/12/2026

    private void Kill(UlRepairPlan p, List<UlChoice> c, UlRepairStep at) =>
        Assert.ThrowsAny<Exception>(() => Apply(p, c, s => { if (s == at) throw new IOException("morreu"); }, rollBack: false));

    [Fact]
    public async Task Stopped_repair_and_a_list_changed_later_puts_the_parts_back_and_keeps_the_list()
    {
        var (c, p, choices) = await LostNameAsync();
        var lost = new UlEntry("Nome Esquecido", c.Code, c.Parts, c.Media);
        Kill(p, choices, UlRepairStep.PartRenamed);
        UlCfgFile.Add(_s.Root, new UlEntry("Outro", new GameCode("SLUS_200.00"), 1, DiscMedia.CD));   // a normal copy, later
        var listNow = File.ReadAllBytes(_s.Cfg);
        var info = UlRepairUndo.Latest(_s.Root)!;
        Assert.True(info.Interrupted);

        var r = UlRepairUndo.Undo(_s.Root, info);

        Assert.True(r.CfgKept);
        Assert.Contains("O ul.cfg ficou como está", r.Note);
        Assert.Equal(listNow, File.ReadAllBytes(_s.Cfg));
        for (int i = 0; i < c.Parts; i++) Assert.True(File.Exists(Path.Combine(_s.Root, lost.PartFileName(i))));
        Assert.Null(UlRepairUndo.Latest(_s.Root));
        Assert.False(Examine().Interrupted);
    }

    [Fact]
    public async Task Stopped_repair_whose_new_part_names_only_the_list_of_now_uses_is_finished_for_them()
    {
        var (_, p, choices) = await LostNameAsync();
        var renames = UlRepair.Preview(p, choices).Renames;
        Kill(p, choices, UlRepairStep.CfgWritten);   // the new list is written; only the state was missing
        UlCfgFile.Add(_s.Root, new UlEntry("Outro", new GameCode("SLUS_200.00"), 1, DiscMedia.CD));
        var listNow = File.ReadAllBytes(_s.Cfg);

        var r = UlRepairUndo.Undo(_s.Root, UlRepairUndo.Latest(_s.Root)!);

        Assert.Equal(UlRepairUndo.FinishedText, r.Note);
        Assert.Equal(listNow, File.ReadAllBytes(_s.Cfg));
        Assert.All(renames, x => Assert.True(File.Exists(Path.Combine(_s.Root, x.To))));
        Assert.DoesNotContain("apague", r.Note, StringComparison.OrdinalIgnoreCase);
        Assert.False(Examine().Interrupted);
    }

    [Fact]
    public async Task Stopped_while_ul_cfg_was_being_swapped_can_be_undone()
    {
        await ThreeGamesAsync();
        SetName(2, "FFX meu");
        var before = _s.Contents();
        var p = UlRepair.Examine(_s.Root, null, UlSample.Limits);
        Kill(p, [new UlChoice(Assert.Single(p.Rows))], UlRepairStep.CfgWritten);
        File.Move(_s.Cfg, _s.Cfg + ".tmp");   // the swap was cut: no ul.cfg, the new one only in ul.cfg.tmp

        var r = UlRepairUndo.Undo(_s.Root, UlRepairUndo.Latest(_s.Root)!);

        Assert.False(r.CfgKept);
        Assert.Equal(before, _s.Contents());
        Assert.False(Examine().Interrupted);
    }

    [Fact]
    public async Task Put_back_checks_the_disk_not_its_own_list()
    {
        var (_, p, choices) = await LostNameAsync();
        var before = _s.Contents();
        var renames = UlRepair.Preview(p, choices).Renames;
        Assert.True(renames.Count >= 2);

        // The second rename happens but is never counted (as when the move went through and then the call failed).
        var e = Assert.Throws<StickEditException>(() => Apply(p, choices, s =>
        {
            if (s != UlRepairStep.PartRenamed) return;
            File.Move(Path.Combine(_s.Root, renames[1].From), Path.Combine(_s.Root, renames[1].To));
            throw new IOException("falhou");
        }));

        Assert.Equal(UlRepair.RolledBackText, e.Message);
        Assert.Equal(before, _s.Contents());
    }

    [Fact]
    public async Task Put_back_that_cannot_confirm_says_it_stopped()
    {
        var (_, p, choices) = await LostNameAsync();
        var renames = UlRepair.Preview(p, choices).Renames;

        // Someone takes the old name of the first part right after it moved: it cannot go back.
        var e = Assert.Throws<StickEditException>(() => Apply(p, choices, s =>
        {
            if (s != UlRepairStep.PartRenamed) return;
            File.WriteAllBytes(Path.Combine(_s.Root, renames[0].From), [9]);
            throw new IOException("falhou");
        }));

        Assert.Equal(UlRepair.StoppedText, e.Message);
        Assert.True(UlRepairUndo.Latest(_s.Root)!.Interrupted);
    }

    [Fact]
    public async Task Folder_without_a_good_record_does_not_hide_the_repairs_before_it()
    {
        var (_, p, choices) = await LostNameAsync();
        var r = Apply(p, choices);
        var newer = Path.Combine(_s.Root, "PS2KIT", "ul", "20261217-110000");
        Directory.CreateDirectory(newer);
        File.WriteAllText(Path.Combine(newer, "conserto.json"), "{ estragado");

        Assert.Equal(r.BackupFolder, UlRepairUndo.Latest(_s.Root)!.Folder);
    }

    [Fact]
    public async Task Any_stopped_repair_blocks_and_is_the_one_offered_even_if_older()
    {
        var (_, p, choices) = await LostNameAsync();
        Apply(p, choices);
        var old = _s.Interrupt(Now.AddHours(-2));

        var info = UlRepairUndo.Latest(_s.Root)!;

        Assert.True(info.Interrupted);
        Assert.Equal(old, info.Folder);
        Assert.True(Examine().Interrupted);
    }

    [Theory]
    [InlineData("From")]
    [InlineData("To")]
    public async Task Record_with_a_repeated_name_is_not_trusted_and_nothing_moves(string field)
    {
        var (_, p, choices) = await LostNameAsync();
        var r = Apply(p, choices);
        var json = Path.Combine(r.BackupFolder, "conserto.json");
        var node = JsonNode.Parse(File.ReadAllText(json))!;
        node["Renames"]![1]![field] = node["Renames"]![0]![field]!.GetValue<string>();
        File.WriteAllText(json, node.ToJsonString());
        var before = _s.Contents(skipKitFolder: false);

        Assert.Null(UlRepairUndo.Latest(_s.Root));
        Assert.Throws<StickEditException>(() => UlRepairUndo.Undo(_s.Root, new UlUndoInfo(r.BackupFolder, Now, false)));
        Assert.Equal(before, _s.Contents(skipKitFolder: false));
    }

    [Fact]
    public async Task Huge_record_or_kept_copy_is_not_read()
    {
        var (_, p, choices) = await LostNameAsync();
        var r = Apply(p, choices);
        var json = Path.Combine(r.BackupFolder, "conserto.json");
        var good = File.ReadAllText(json);
        File.WriteAllText(json, good + new string(' ', UlRepairUndo.MaxFileBytes));
        Assert.Null(UlRepairUndo.Latest(_s.Root));

        // A newer repair whose kept copy is bigger than any list, with its sum written in the record: not read, not offered.
        File.WriteAllText(json, good);
        var newer = UlRepairUndo.NewFolder(_s.Root, Now.AddMinutes(1));
        Directory.CreateDirectory(newer);
        var big = new byte[UlRepairUndo.MaxFileBytes + 64];
        File.WriteAllBytes(Path.Combine(newer, "ul.cfg"), big);
        UlRepairUndo.WriteRecord(newer, new UlRepairRecord(1, UlRepairRecord.Done, Now.ToUniversalTime(), true, UlRepairUndo.Sha(big),
            UlRepairUndo.Sha([1]), []));

        Assert.Equal(r.BackupFolder, UlRepairUndo.Latest(_s.Root)!.Folder);
    }

    [Fact]
    public async Task Undo_refuses_a_folder_outside_the_kits_folder()
    {
        var (_, p, choices) = await LostNameAsync();
        var r = Apply(p, choices);
        var elsewhere = Path.Combine(_s.Root, "PS2KIT", "outra", "20261217-102030");
        Directory.CreateDirectory(elsewhere);
        foreach (var f in Directory.GetFiles(r.BackupFolder)) File.Copy(f, Path.Combine(elsewhere, Path.GetFileName(f)));
        var before = _s.Contents();

        var e = Assert.Throws<StickEditException>(() => UlRepairUndo.Undo(_s.Root, new UlUndoInfo(elsewhere, Now, false)));

        Assert.Equal(UlRepairUndo.UndoFailedText, e.Message);
        Assert.Equal(before, _s.Contents());
    }

    [Fact]
    public async Task Apply_refuses_when_a_repair_stopped_after_the_plan_was_made()
    {
        var (_, p, choices) = await LostNameAsync();
        Assert.False(p.Interrupted);
        _s.Interrupt(Now.AddMinutes(-5));
        var before = _s.Contents();

        var e = Assert.Throws<StickEditException>(() => Apply(p, choices));

        Assert.Equal(UlRepair.InterruptedText, e.Message);
        Assert.Equal(before, _s.Contents());
    }

    [Fact]
    public async Task Part_name_taken_after_the_backup_is_never_overwritten()
    {
        var (_, p, choices) = await LostNameAsync();
        var renames = UlRepair.Preview(p, choices).Renames;
        var before = _s.Contents();

        var e = Assert.Throws<StickEditException>(() => Apply(p, choices, s =>
        {
            if (s == UlRepairStep.BackupWritten) File.WriteAllBytes(Path.Combine(_s.Root, renames[0].To), [7]);
        }));

        Assert.Equal(UlRepair.RolledBackText, e.Message);
        Assert.Equal([7], File.ReadAllBytes(Path.Combine(_s.Root, renames[0].To)));
        File.Delete(Path.Combine(_s.Root, renames[0].To));
        Assert.Equal(before, _s.Contents());
    }
}
