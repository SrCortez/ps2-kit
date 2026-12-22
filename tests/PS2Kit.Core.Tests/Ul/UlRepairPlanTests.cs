using PS2Kit.Core.Client;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

public sealed class UlRepairPlanTests : IDisposable
{
    private readonly UlSample _s = new();

    public void Dispose() => _s.Dispose();

    private static readonly UlSample.Titles Base = new(("SLUS_203.12", "Final Fantasy X"), ("SLES_500.01", "Gran Turismo 4"), ("SCUS_971.13", "Ico"));

    private UlRepairPlan Examine(ITitleLookup? titles = null) => UlRepair.Examine(_s.Root, titles ?? Base, UlSample.Limits);

    private static IReadOnlyList<UlChoice> Checked(UlRepairPlan p) => p.Rows.Where(r => r.CanChoose && r.Checked).Select(r => new UlChoice(r)).ToList();

    private async Task<(UlEntry A, UlEntry B, UlEntry C)> ThreeGamesAsync()
    {
        var a = await _s.PutAsync("SCUS_971.13", "Ico");
        var b = await _s.PutAsync("SLES_500.01", "Gran Turismo 4");
        var c = await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        return (a, b, c);
    }

    private void SetRecord(int index, Action<byte[]> change)
    {
        var all = File.ReadAllBytes(_s.Cfg);
        var rec = all.AsSpan(index * 64, 64).ToArray();
        change(rec);
        rec.CopyTo(all, index * 64);
        File.WriteAllBytes(_s.Cfg, all);
    }

    private void AppendRecord(byte[] rec) => File.WriteAllBytes(_s.Cfg, [.. File.Exists(_s.Cfg) ? File.ReadAllBytes(_s.Cfg) : [], .. rec]);

    [Fact]
    public async Task Deleted_cfg_lists_the_three_games_with_matching_names()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);

        var p = Examine();

        Assert.Null(p.Cfg);
        Assert.Equal(3, p.Rows.Count);
        Assert.All(p.Rows, r =>
        {
            Assert.Equal(UlFixKind.Add, r.Kind);
            Assert.True(r.Checked);
            Assert.True(r.CanChoose);
            Assert.True(r.Name!.Matches);
        });
        Assert.Equal(["Ico", "Gran Turismo 4", "Final Fantasy X"], p.Rows.Select(r => r.Name!.Text));
        var v = UlRepair.Preview(p, Checked(p));
        Assert.Empty(v.Renames);
        Assert.Null(v.Refusal);
        Assert.Equal(3, v.Added);
        Assert.True(p.HasWork);
    }

    [Fact]
    public async Task New_cfg_equals_the_deleted_one()
    {
        await ThreeGamesAsync();
        var before = File.ReadAllBytes(_s.Cfg);
        File.Delete(_s.Cfg);

        var p = Examine();

        Assert.Equal(before, UlRepair.Preview(p, Checked(p)).NewCfg);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Game_without_a_part_is_blocked_and_never_enters_the_cfg(int part)
    {
        var (_, _, c) = await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        File.Delete(_s.PartPath(c, part));

        var p = Examine();
        var row = Assert.Single(p.Rows, r => r.Code?.Value == "SLUS_203.12");

        Assert.False(row.CanChoose);
        Assert.False(row.Checked);
        Assert.NotNull(row.Blocked);
        var v = UlRepair.Preview(p, [.. Checked(p), new UlChoice(row)]);
        Assert.DoesNotContain(v.Lines, l => l.Code == "SLUS_203.12");
        Assert.Equal(2, v.Lines.Count);
    }

    [Fact]
    public async Task Record_without_parts_is_dropped()
    {
        var (a, _, _) = await ThreeGamesAsync();
        for (int i = 0; i < a.Parts; i++) File.Delete(_s.PartPath(a, i));

        var p = Examine();
        var row = Assert.Single(p.Rows);

        Assert.Equal(UlFixKind.DropNoParts, row.Kind);
        Assert.Equal(0, row.RecordIndex);
        Assert.True(row.Checked);
        var v = UlRepair.Preview(p, Checked(p));
        Assert.Equal(1, v.Dropped);
        Assert.Equal(2, v.Unchanged);
        Assert.Equal(File.ReadAllBytes(_s.Cfg)[64..], v.NewCfg);
    }

    [Fact]
    public async Task Repeated_record_keeps_the_first()
    {
        var (a, _, _) = await ThreeGamesAsync();
        AppendRecord(a.ToBytes());

        var p = Examine();
        var row = Assert.Single(p.Rows);

        Assert.Equal(UlFixKind.DropRepeated, row.Kind);
        Assert.Equal(3, row.RecordIndex);
        Assert.Equal(File.ReadAllBytes(_s.Cfg)[..192], UlRepair.Preview(p, Checked(p)).NewCfg);
    }

    [Fact]
    public async Task Broken_record_is_dropped_and_kept_when_there_are_files_with_its_code()
    {
        await ThreeGamesAsync();
        var broken = new UlEntry("Quebrado", new GameCode("SLUS_200.00"), 1, DiscMedia.CD).ToBytes();
        "LIXO\0\0\0\0\0\0\0"u8.CopyTo(broken.AsSpan(35));
        AppendRecord(broken);

        var p = Examine();
        var row = Assert.Single(p.Rows);
        Assert.Equal(UlFixKind.DropBroken, row.Kind);
        Assert.True(row.CanChoose);

        File.WriteAllBytes(Path.Combine(_s.Root, $"ul.{UsbaCrc32.Compute("Quebrado"):X8}.LIXO.00"), [1]);
        row = Assert.Single(Examine().Rows);
        Assert.Equal(UlFixKind.None, row.Kind);
        Assert.False(row.CanChoose);
        Assert.Contains("LIXO", row.Blocked);
    }

    [Fact]
    public async Task Wrong_part_count_is_fixed_in_byte_47_only()
    {
        await ThreeGamesAsync();
        SetRecord(1, r => r[47] = 7);
        var before = File.ReadAllBytes(_s.Cfg);

        var p = Examine();
        var row = Assert.Single(p.Rows);
        Assert.Equal(UlFixKind.FixRecord, row.Kind);
        Assert.Equal((byte)3, row.NewParts);
        Assert.Null(row.NewMedia);

        var after = UlRepair.Preview(p, Checked(p)).NewCfg;
        var diff = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
        Assert.Equal([64 + 47], diff);
        Assert.Equal(3, after[64 + 47]);
    }

    [Fact]
    public async Task Cd_bigger_than_a_cd_becomes_dvd_and_unknown_media_is_fixed()
    {
        await ThreeGamesAsync();
        SetRecord(0, r => r[48] = 0x99);
        var p = Examine();
        var row = Assert.Single(p.Rows);
        Assert.Equal(DiscMedia.CD, row.NewMedia);
        Assert.True(row.Checked);

        var big = UlRepair.Examine(_s.Root, Base, new UlLimits(UlSample.Part, CdMaxBytes: 1000));
        Assert.Equal(3, big.Rows.Count);
        Assert.All(big.Rows, r => Assert.Equal(DiscMedia.DVD, r.NewMedia));
        Assert.All(big.Rows, r => Assert.True(r.Checked));
    }

    [Fact]
    public async Task Dvd_with_the_size_of_a_cd_comes_unchecked()
    {
        await ThreeGamesAsync();
        SetRecord(2, r => r[48] = 0x14);

        var row = Assert.Single(Examine().Rows);

        Assert.Equal(UlFixKind.FixRecord, row.Kind);
        Assert.Equal(DiscMedia.CD, row.NewMedia);
        Assert.False(row.Checked);
        Assert.True(row.CanChoose);
    }

    [Fact]
    public async Task Record_whose_name_does_not_match_the_parts_is_one_row()
    {
        await ThreeGamesAsync();
        SetRecord(1, r => { r.AsSpan(0, 32).Clear(); "GT4 do Joao"u8.CopyTo(r); });

        var p = Examine();
        var row = Assert.Single(p.Rows);

        Assert.Equal(UlFixKind.MatchName, row.Kind);
        Assert.Equal(1, row.RecordIndex);
        Assert.Equal(new UlName("Gran Turismo 4", true), row.Name);   // the base title matches the sum of the parts
        var v = UlRepair.Preview(p, Checked(p));
        Assert.Empty(v.Renames);
        Assert.Equal("Gran Turismo 4", v.Lines[1].Name);
        Assert.Equal(3, v.Lines.Count);
    }

    [Fact]
    public async Task Record_whose_name_matches_nothing_keeps_its_own_name_and_renames_the_parts()
    {
        var (_, b, _) = await ThreeGamesAsync();
        SetRecord(1, r => { r.AsSpan(0, 32).Clear(); "GT4 do Joao"u8.CopyTo(r); });

        var p = UlRepair.Examine(_s.Root, null, UlSample.Limits);
        var row = Assert.Single(p.Rows);

        Assert.Equal(new UlName("GT4 do Joao", false), row.Name);
        var v = UlRepair.Preview(p, Checked(p));
        var renamed = new UlEntry("GT4 do Joao", b.Code, b.Parts, b.Media);
        Assert.Equal(Enumerable.Range(0, b.Parts).Select(renamed.PartFileName), v.Renames.Select(x => x.To));
        Assert.Equal(Enumerable.Range(0, b.Parts).Select(b.PartFileName), v.Renames.Select(x => x.From));
    }

    [Fact]
    public async Task Lost_name_renames_every_part_to_the_sum_of_the_new_name()
    {
        var (_, _, c) = await ThreeGamesAsync();
        File.Delete(_s.Cfg);

        var p = UlRepair.Examine(_s.Root, new UlSample.Titles(("SLUS_203.12", "Final Fantasy X International")), UlSample.Limits);
        var row = Assert.Single(p.Rows, r => r.Code?.Value == "SLUS_203.12");
        Assert.False(row.Name!.Matches);
        Assert.Equal("Final Fantasy X International", row.Name.Text);
        Assert.True(row.Checked);

        var v = UlRepair.Preview(p, [new UlChoice(row)]);
        var fresh = new UlEntry("Final Fantasy X International", c.Code, c.Parts, c.Media);
        Assert.Equal(c.Parts, v.Renames.Count);
        Assert.Equal(Enumerable.Range(0, c.Parts).Select(fresh.PartFileName), v.Renames.Select(r => r.To));
        Assert.All(v.Renames, r => Assert.True(r.Length > 0));

        var noBase = UlRepair.Examine(_s.Root, null, UlSample.Limits).Rows.Single(r => r.Code?.Value == "SLUS_203.12");
        Assert.Equal(new UlName("SLUS_203.12", false), noBase.Name);
    }

    [Fact]
    public async Task Typed_original_name_needs_no_rename()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var p = UlRepair.Examine(_s.Root, null, UlSample.Limits);
        var row = p.Rows.Single(r => r.Code?.Value == "SLUS_203.12");
        Assert.True(row.NameIsEditable);

        var v = UlRepair.Preview(p, [new UlChoice(row, "final fantasy x")]);
        Assert.Equal("final fantasy x", v.Lines.Single().Name);   // no match: kept as typed (it is a valid name) and renamed
        Assert.NotEmpty(v.Renames);

        v = UlRepair.Preview(p, [new UlChoice(row, "Final Fantasy X")]);
        Assert.Empty(v.Renames);
        Assert.Equal("Final Fantasy X", v.Lines.Single().Name);
    }

    [Fact]
    public async Task Disc_code_different_from_the_parts_comes_unchecked_and_renames()
    {
        var e = await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        File.Delete(_s.Cfg);
        for (int i = 0; i < e.Parts; i++)
            File.Move(_s.PartPath(e, i), Path.Combine(_s.Root, $"ul.{UsbaCrc32.Compute("Final Fantasy X"):X8}.SLUS_999.99.{i:x2}"));

        var p = Examine();
        var row = Assert.Single(p.Rows);

        Assert.Equal(UlFixKind.Add, row.Kind);
        Assert.False(row.Checked);
        Assert.True(row.CanChoose);
        Assert.Equal("SLUS_203.12", row.Code!.Value.Value);
        Assert.Equal("SLUS_999.99", row.Set!.Set.Code.Value);
        var v = UlRepair.Preview(p, [new UlChoice(row)]);
        Assert.Equal(Enumerable.Range(0, e.Parts).Select(e.PartFileName), v.Renames.Select(r => r.To));
    }

    [Fact]
    public async Task Second_set_of_the_same_code_is_blocked()
    {
        await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        var other = Path.Combine(_s.Dir, "other");
        Directory.CreateDirectory(other);
        var copy = await _s.PutAsync("SLUS_203.12", "Copia", root: other);
        for (int i = 0; i < copy.Parts; i++) File.Copy(Path.Combine(other, copy.PartFileName(i)), Path.Combine(_s.Root, copy.PartFileName(i)));

        var row = Assert.Single(Examine().Rows);
        Assert.Equal(UlFixKind.Add, row.Kind);
        Assert.False(row.CanChoose);
        Assert.Contains("Já há outra cópia deste jogo (SLUS_203.12) na lista", row.Blocked);

        // Without a record, both are loose: the one whose name matches wins.
        File.Delete(_s.Cfg);
        var rows = Examine().Rows;
        Assert.Equal(2, rows.Count);
        var chosen = Assert.Single(rows, r => r.CanChoose);
        Assert.Equal("Final Fantasy X", chosen.Name!.Text);
        // Neither is in the list yet: the locked one does not say "na lista", and names the files of the one that enters.
        var locked = Assert.Single(rows, r => !r.CanChoose);
        Assert.DoesNotContain("na lista.", locked.Blocked);
        Assert.StartsWith("Há outra cópia deste jogo (SLUS_203.12) fora da lista, e só uma pode entrar", locked.Blocked);
        Assert.Contains($"ul.{chosen.Set!.Set.NameCrc:X8}.SLUS_203.12", locked.Blocked);
    }

    [Fact]
    public async Task Same_name_for_two_games_is_refused()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var p = Examine();

        var v = UlRepair.Preview(p, [new UlChoice(p.Rows[0], "Mesmo Nome"), new UlChoice(p.Rows[1], "Mesmo Nome"), new UlChoice(p.Rows[2])]);

        Assert.Equal("Já existe um jogo com este nome na lista. Digite outro.", v.RowRefusals[1]);
        Assert.NotNull(v.Refusal);

        v = UlRepair.Preview(p, [new UlChoice(p.Rows[0], "  ")]);
        Assert.Equal("Digite um nome para o jogo.", v.RowRefusals[0]);
    }

    [Fact]
    public async Task New_part_name_already_taken_is_refused()
    {
        var (a, _, _) = await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var taken = new UlEntry("Outro Nome", a.Code, a.Parts, a.Media).PartFileName(1);
        File.WriteAllBytes(Path.Combine(_s.Root, taken), [1]);

        var p = Examine();
        var row = p.Rows.Single(r => r.Code?.Value == "SCUS_971.13" && r.CanChoose);
        var v = UlRepair.Preview(p, [new UlChoice(row, "Outro Nome")]);

        Assert.Equal($"Já existe um arquivo com o nome novo das partes ({taken}). Escolha outro nome para o jogo.", v.RowRefusals[0]);
        Assert.NotNull(v.Refusal);
    }

    [Fact]
    public async Task Untouched_records_are_byte_for_byte_equal()
    {
        var (a, b, _) = await ThreeGamesAsync();
        // Another program wrote these: an accent in the name and something in the reserved bytes.
        var accented = new byte[64];
        "Gran Turismo 4"u8.CopyTo(accented);
        accented[14] = 0xE9;
        var accentedName = "Gran Turismo 4" + (char)0xE9;
        foreach (var (from, i) in Enumerable.Range(0, b.Parts).Select(i => (b.PartFileName(i), i)))
            File.Move(Path.Combine(_s.Root, from), Path.Combine(_s.Root, $"ul.{UsbaCrc32.Compute(accentedName):X8}.SLES_500.01.{i:x2}"));
        SetRecord(1, r => { accented.AsSpan(0, 32).CopyTo(r); r[55] = 0x42; });
        SetRecord(2, r => r[60] = 0x10);
        for (int i = 0; i < a.Parts; i++) File.Delete(_s.PartPath(a, i));   // something to do: drop the first game
        var before = File.ReadAllBytes(_s.Cfg);

        var p = Examine();
        var row = Assert.Single(p.Rows);
        Assert.Equal(UlFixKind.DropNoParts, row.Kind);

        Assert.Equal(before[64..], UlRepair.Preview(p, Checked(p)).NewCfg);
    }

    [Fact]
    public async Task Trailing_bytes_alone_are_work()
    {
        await ThreeGamesAsync();
        var before = File.ReadAllBytes(_s.Cfg);
        File.WriteAllBytes(_s.Cfg, [.. before, 1, 2, 3]);

        var p = Examine();

        Assert.Empty(p.Rows);
        Assert.Equal(3, p.TrailingBytes);
        Assert.True(p.HasWork);
        Assert.Equal(before, UlRepair.Preview(p, []).NewCfg);
    }

    [Fact]
    public async Task Healthy_drive_has_no_rows_and_no_work()
    {
        await ThreeGamesAsync();
        var p = Examine();
        Assert.Empty(p.Rows);
        Assert.False(p.HasWork);
        Assert.False(p.Interrupted);
        Assert.Equal(3, p.Sets.Count);
        Assert.Equal(3, p.Records.Count);
    }

    [Fact]
    public async Task Examine_and_preview_never_change_the_drive()
    {
        var (a, _, _) = await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        File.Delete(_s.PartPath(a, 1));
        var before = _s.Snapshot();

        var p = Examine();
        UlRepair.Preview(p, p.Rows.Select(r => new UlChoice(r, "Nome Digitado")).ToList());

        Assert.Equal(before, _s.Snapshot());
    }

    [Fact]
    public void Unreadable_cfg_says_what_to_do()
    {
        File.WriteAllBytes(_s.Cfg, new byte[64]);
        using var locked = new FileStream(_s.Cfg, FileMode.Open, FileAccess.Read, FileShare.None);
        var e = Assert.Throws<StickEditException>(() => Examine());
        Assert.StartsWith("Não consegui ler o ul.cfg.", e.Message);
    }

    // ---- review of 17/12/2026

    [Fact]
    public async Task Dual_layer_disc_without_its_last_parts_is_never_cut_to_fewer_parts()
    {
        // A disc of exactly 3 whole parts; the record says 4 (a second layer the first one does not declare): part 4 is gone.
        var e = await _s.PutAsync("SLUS_203.12", "Final Fantasy X", padBytes: (384 - 262) * 2048);
        Assert.Equal(3, e.Parts);
        Assert.All(Enumerable.Range(0, 3), i => Assert.Equal(UlSample.Part, new FileInfo(_s.PartPath(e, i)).Length));
        SetRecord(0, r => r[47] = 4);

        var row = Assert.Single(Examine().Rows);

        Assert.Equal(UlFixKind.None, row.Kind);
        Assert.False(row.CanChoose);
        Assert.Null(row.NewParts);
        Assert.StartsWith("Falta a parte 4.", row.Blocked);
    }

    [Fact]
    public async Task Record_with_two_loose_copies_says_the_true_reason()
    {
        await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        var other = Path.Combine(_s.Dir, "other");
        Directory.CreateDirectory(other);
        var copy = await _s.PutAsync("SLUS_203.12", "Copia", root: other);
        for (int i = 0; i < copy.Parts; i++) File.Copy(Path.Combine(other, copy.PartFileName(i)), Path.Combine(_s.Root, copy.PartFileName(i)));
        SetRecord(0, r => { r.AsSpan(0, 32).Clear(); "Outro Nome"u8.CopyTo(r); });   // matches neither copy

        var rows = Examine().Rows;

        var rec = Assert.Single(rows, r => r.RecordIndex == 0);
        Assert.Equal(UlFixKind.None, rec.Kind);
        Assert.DoesNotContain("não estão", rec.Blocked);
        Assert.Contains("2 cópias", rec.Blocked);
        Assert.DoesNotContain(rows, r => r.CanChoose);   // no copy enters while the record stays
    }

    [Fact]
    public async Task Keeping_a_record_that_was_to_leave_refuses_the_game_of_the_same_code()
    {
        var e = await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        for (int i = 0; i < e.Parts; i++)   // the parts carry another code; the disc inside says SLUS_203.12
            File.Move(_s.PartPath(e, i), Path.Combine(_s.Root, $"ul.{UsbaCrc32.Compute("Final Fantasy X"):X8}.SLUS_999.99.{i:x2}"));
        var p = Examine();
        var drop = Assert.Single(p.Rows, r => r.Kind == UlFixKind.DropNoParts);
        var add = Assert.Single(p.Rows, r => r.Kind == UlFixKind.Add);
        Assert.True(add.CanChoose);

        Assert.Null(UlRepair.Preview(p, [new UlChoice(drop), new UlChoice(add, "FFX Novo")]).Refusal);
        var v = UlRepair.Preview(p, [new UlChoice(add, "FFX Novo")]);   // "Sai da lista" unchecked: the record stays

        Assert.Contains("Já há outra cópia deste jogo (SLUS_203.12) na lista", v.RowRefusals[0]);
        Assert.NotNull(v.Refusal);
    }

    [Theory]
    [InlineData("GT4: do Joao?")]
    [InlineData(" GT4 do Joao ")]
    public async Task Name_in_the_box_is_exactly_the_one_written(string recordName)
    {
        await ThreeGamesAsync();
        SetRecord(1, r => { r.AsSpan(0, 32).Clear(); System.Text.Encoding.ASCII.GetBytes(recordName).CopyTo(r, 0); });
        var p = UlRepair.Examine(_s.Root, null, UlSample.Limits);
        var row = Assert.Single(p.Rows);

        // The window sends the box as typed; what is written must be what the box showed.
        var v = UlRepair.Preview(p, [new UlChoice(row, row.Name!.Text)]);

        Assert.Null(v.Refusal);
        Assert.Equal(row.Name.Text, v.Names[0].Text);
        Assert.Equal(row.Name.Text, UlCfgFile.ParseRecords(v.NewCfg, out _)[1].Name);
    }
}
