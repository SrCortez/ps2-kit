using PS2Kit.Core.Check;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.Ul;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Check;

/// <summary>The "Jogos divididos" area with real (tiny) games in parts, as UlRepair sees them.</summary>
public sealed class DriveCheckerUlTests : IDisposable
{
    private readonly UlSample _s = new();

    public void Dispose() => _s.Dispose();

    private CheckOptions Opts(string fs = "FAT32") =>
        new(new VolumeFacts(fs, fs == "FAT32" ? 32_768 : 131_072), UlPartBytes: UlSample.Part);

    private List<CheckIssue> Ul(string fs = "FAT32")
    {
        foreach (var f in DriveChecker.ExpectedFolders) Directory.CreateDirectory(Path.Combine(_s.Root, f));
        return DriveChecker.Check(_s.Root, Opts(fs)).Issues.Where(i => i.Area == CheckArea.Ul).ToList();
    }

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

    [Fact]
    public async Task Deleted_cfg_is_a_problem_with_repair_for_each_game()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);

        var ul = Ul();

        var games = ul.Where(i => i.Title.Contains("mas não na lista (ul.cfg)")).ToList();
        Assert.Equal(3, games.Count);
        Assert.All(games, i =>
        {
            Assert.Equal(CheckSeverity.Problem, i.Severity);
            Assert.Equal(FixKind.RepairUl, i.Fix!.Kind);
            Assert.Equal("As partes estão completas. Corrigir põe o jogo de volta na lista.", i.Explanation);
        });
        var lost = Assert.Single(ul, i => i.Title.Contains("sumiu"));
        Assert.Equal(FixKind.RepairUl, lost.Fix!.Kind);
    }

    [Fact]
    public async Task Loose_parts_never_send_the_user_to_delete_first()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);

        Assert.DoesNotContain(Ul(), i => i.Explanation.Contains("Apagar sobras") || i.Explanation.Contains("Windows"));

        UlCfgFile.Add(_s.Root, new UlEntry("Outro", new GameCode("SLUS_200.00"), 1, DiscMedia.CD));
        Assert.DoesNotContain(Ul(), i => i.Explanation.Contains("Apagar sobras"));
    }

    [Fact]
    public async Task Incomplete_loose_parts_have_no_fix()
    {
        var (_, _, c) = await ThreeGamesAsync();
        SetRecord(2, r => r.AsSpan(0, 32).Clear());   // FFX leaves the list by name...
        File.WriteAllBytes(_s.Cfg, File.ReadAllBytes(_s.Cfg)[..128]);   // ...and its record goes
        File.Delete(_s.PartPath(c, 1));

        var i = Assert.Single(Ul());

        Assert.Equal(CheckSeverity.Warning, i.Severity);
        Assert.Equal("Partes de SLUS_203.12 sem registro no ul.cfg.", i.Title);
        Assert.Contains("Falta a parte 2", i.Explanation);
        Assert.Null(i.Fix);
    }

    [Fact]
    public async Task Each_list_fault_is_reported_with_repair()
    {
        var (a, b, c) = await ThreeGamesAsync();
        var d = await _s.PutAsync("SLUS_209.46", "Kingdom Hearts");
        var e = await _s.PutAsync("SLPM_650.01", "Tekken");
        SetRecord(0, r => r[47] = 9);                                            // count
        SetRecord(1, r => r[48] = 0x77);                                         // media
        SetRecord(2, r => { r.AsSpan(0, 32).Clear(); "FFX meu"u8.CopyTo(r); });  // name
        for (int i = 0; i < d.Parts; i++) File.Delete(_s.PartPath(d, i));         // record without parts
        File.WriteAllBytes(_s.Cfg, [.. File.ReadAllBytes(_s.Cfg), .. e.ToBytes()]);  // repeated
        var broken = new byte[64];
        "ul.LIXO"u8.CopyTo(broken.AsSpan(32));
        File.WriteAllBytes(_s.Cfg, [.. File.ReadAllBytes(_s.Cfg), .. broken, 1, 2]);  // broken + piece at the end

        var ul = Ul();

        void Has(string title)
        {
            var i = Assert.Single(ul, x => x.Title == title);
            Assert.Equal(FixKind.RepairUl, i.Fix!.Kind);
        }
        Has("\"Ico\" (SCUS_971.13) diz ter 9 partes, mas são 3.");
        Has("\"Gran Turismo 4\" (SLES_500.01) está marcado como um valor desconhecido, mas é de CD.");
        Has("O nome de \"FFX meu\" não confere com o das partes.");
        Has("\"Kingdom Hearts\" (SLUS_209.46) está na lista, mas as partes não estão no pendrive.");
        Has("\"Tekken\" (SLPM_650.01) aparece 2 vezes na lista.");
        Has("Um registro do ul.cfg está estragado.");
        Has("O ul.cfg tem um pedaço sobrando no fim.");
        Assert.DoesNotContain(ul, x => x.Title.StartsWith("Faltam partes"));
        Assert.Equal(7, ul.Count);
        Assert.Contains("O OPL procura as partes pelo nome do jogo e não vai achar. Corrigir acerta os dois.",
            ul.Single(x => x.Title.StartsWith("O nome de")).Explanation);
        Assert.Contains("nenhum arquivo é apagado", ul.Single(x => x.Title.Contains("as partes não estão")).Explanation);

        // After the repair, the area is clean.
        var plan = UlRepair.Examine(_s.Root, null, new UlLimits(UlSample.Part));
        UlRepair.Apply(plan, plan.Rows.Where(r => r.CanChoose && r.Checked).Select(r => new UlChoice(r)).ToList(), null, new UlLimits(UlSample.Part));
        Assert.Empty(Ul());
    }

    [Fact]
    public async Task Missing_end_is_a_problem_without_fix()
    {
        var (_, _, c) = await ThreeGamesAsync();
        SetRecord(2, r => r[47] = 2);   // the list agrees with the two parts left...
        File.Delete(_s.PartPath(c, 2)); // ...but the disc is bigger

        var i = Assert.Single(Ul());

        Assert.Equal(CheckSeverity.Problem, i.Severity);
        Assert.Equal("Falta o fim de \"Final Fantasy X\" (SLUS_203.12).", i.Title);
        Assert.StartsWith("O disco gravado dentro das partes é maior que a soma delas", i.Explanation);
        Assert.Null(i.Fix);
    }

    [Fact]
    public async Task Dvd_of_the_size_of_a_cd_is_only_a_tip()
    {
        await ThreeGamesAsync();
        SetRecord(1, r => r[48] = 0x14);

        var i = Assert.Single(Ul());

        Assert.Equal(CheckSeverity.Tip, i.Severity);
        Assert.Equal("\"Gran Turismo 4\" (SLES_500.01) está marcado como DVD, mas é de CD.", i.Title);
        Assert.Equal(FixKind.RepairUl, i.Fix!.Kind);
    }

    [Fact]
    public async Task Healthy_ul_game_on_exfat_is_a_tip_with_back_to_iso()
    {
        await _s.PutAsync("SLUS_203.12", "Final Fantasy X");

        var i = Assert.Single(Ul("exFAT"));

        Assert.Equal(CheckSeverity.Tip, i.Severity);
        Assert.Equal("\"Final Fantasy X\" está em partes sem precisar.", i.Title);
        Assert.Equal(FixKind.UlToIso, i.Fix!.Kind);
        Assert.Equal("SLUS_203.12", i.Fix.Code!.Value.Value);
        Assert.StartsWith("Este pendrive aceita arquivo grande", i.Explanation);
    }

    [Fact]
    public async Task Healthy_ul_game_on_fat32_has_no_finding()
    {
        await ThreeGamesAsync();
        Assert.Empty(Ul());
    }

    [Theory]
    [InlineData(FixKind.RepairUl)]
    [InlineData(FixKind.UlToIso)]
    public async Task Simple_fixer_refuses_the_two_new_kinds(FixKind kind)
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var before = _s.Contents(skipKitFolder: false);

        Assert.Throws<CheckFixException>(() => DriveCheckFixer.Apply(_s.Root, new CheckFix(kind, null, Path.Combine(_s.Root, "ul.cfg"), "x", Code: new GameCode("SLUS_203.12"))));

        Assert.Equal(before, _s.Contents(skipKitFolder: false));
    }

    [Fact]
    public async Task Interrupted_repair_is_a_problem()
    {
        await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        var plan = UlRepair.Examine(_s.Root, null, new UlLimits(UlSample.Part));
        Assert.ThrowsAny<Exception>(() => UlRepair.Apply(plan, plan.Rows.Select(r => new UlChoice(r)).ToList(), null, new UlLimits(UlSample.Part),
            DateTime.Now, s => throw new IOException("morreu"), rollBack: false));

        var i = Assert.Single(Ul(), x => x.Title.Contains("parou no meio"));

        Assert.Equal(CheckSeverity.Problem, i.Severity);
        Assert.Contains("Devolver o ul.cfg antigo", i.Explanation);
    }

    [Fact]
    public async Task Stopped_repair_with_the_list_gone_only_sends_to_undo()
    {
        var (_, _, c) = await ThreeGamesAsync();
        File.Delete(_s.Cfg);
        _s.Interrupt();   // stopped while ul.cfg was being swapped

        var issues = Ul();

        var i = Assert.Single(issues);
        Assert.Contains("parou no meio", i.Title);
        Assert.Contains("Devolver o ul.cfg antigo", i.Explanation);
        Assert.DoesNotContain(issues, x => x.Explanation.Contains("Corrigir") || x.Explanation.Contains("Recuperar jogos")
            || x.Explanation.Contains("Apagar sobras") || x.Fix is not null);
    }

    [Fact]
    public async Task Record_with_two_loose_copies_is_not_said_to_have_no_parts()
    {
        await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        var other = Path.Combine(_s.Dir, "other");
        Directory.CreateDirectory(other);
        var copy = await _s.PutAsync("SLUS_203.12", "Copia", root: other);
        for (int i = 0; i < copy.Parts; i++) File.Copy(Path.Combine(other, copy.PartFileName(i)), Path.Combine(_s.Root, copy.PartFileName(i)));
        SetRecord(0, r => { r.AsSpan(0, 32).Clear(); "Outro Nome"u8.CopyTo(r); });

        var issues = Ul();

        Assert.DoesNotContain(issues, x => x.Title.Contains("as partes não estão no pendrive"));
        var issue = Assert.Single(issues, x => x.Title.Contains("Outro Nome"));
        Assert.Contains("2 cópias", issue.Explanation);
        Assert.Null(issue.Fix);
    }
}
