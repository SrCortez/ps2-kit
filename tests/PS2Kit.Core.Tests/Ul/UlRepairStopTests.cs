using PS2Kit.Core.Client;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

/// <summary>
/// Every repair that renames parts, stopped after each rename and after writing ul.cfg, with the list as left, changed or
/// gone: "Devolver" always has a way out, and every part stays, all under one name.
/// </summary>
public sealed class UlRepairStopTests : IDisposable
{
    private readonly UlSample _s = new();

    public void Dispose() => _s.Dispose();

    private static readonly UlSample.Titles Base = new(("SLUS_203.12", "Final Fantasy X"), ("SLES_500.01", "Gran Turismo 4"), ("SCUS_971.13", "Ico"));

    public enum Kind { MatchName, AddNewName, CodeChange }
    public enum ListAfter { AsLeft, Changed, Gone }

    /// <summary>0: after writing ul.cfg; 1 to 3: after that rename.</summary>
    public static TheoryData<Kind, int, ListAfter> All()
    {
        var d = new TheoryData<Kind, int, ListAfter>();
        foreach (var k in Enum.GetValues<Kind>())
            foreach (var stop in new[] { 1, 2, 3, 0 })
                foreach (var l in Enum.GetValues<ListAfter>())
                    d.Add(k, stop, l);
        return d;
    }

    private async Task<(UlRepairPlan Plan, List<UlChoice> Choices)> SetUpAsync(Kind kind)
    {
        var ffx = await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        switch (kind)
        {
            case Kind.MatchName:
            {
                // The record stays "Final Fantasy X"; the parts carry another name. The repair renames them to the record's.
                await _s.PutAsync("SCUS_971.13", "Ico");
                var other = new UlEntry("Nome Esquecido", ffx.Code, ffx.Parts, ffx.Media);
                for (int i = 0; i < ffx.Parts; i++) File.Move(_s.PartPath(ffx, i), Path.Combine(_s.Root, other.PartFileName(i)));
                break;
            }
            case Kind.AddNewName:
            {
                File.Delete(_s.Cfg);
                var other = new UlEntry("Nome Esquecido", ffx.Code, ffx.Parts, ffx.Media);
                for (int i = 0; i < ffx.Parts; i++) File.Move(_s.PartPath(ffx, i), Path.Combine(_s.Root, other.PartFileName(i)));
                break;
            }
            case Kind.CodeChange:
                File.Delete(_s.Cfg);
                for (int i = 0; i < ffx.Parts; i++)
                    File.Move(_s.PartPath(ffx, i), Path.Combine(_s.Root, $"ul.{UsbaCrc32.Compute("Final Fantasy X"):X8}.SLUS_999.99.{i:x2}"));
                break;
        }
        var p = UlRepair.Examine(_s.Root, Base, UlSample.Limits);
        var row = Assert.Single(p.Rows, r => r.Kind is UlFixKind.MatchName or UlFixKind.Add && r.CanChoose);
        Assert.Equal(kind == Kind.MatchName ? UlFixKind.MatchName : UlFixKind.Add, row.Kind);
        return (p, [new UlChoice(row)]);
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task Stopped_repair_always_has_a_way_out_with_every_part_under_one_name(Kind kind, int stop, ListAfter list)
    {
        var (p, choices) = await SetUpAsync(kind);
        var renames = UlRepair.Preview(p, choices).Renames;
        Assert.Equal(3, renames.Count);
        var bytes = renames.Sum(r => r.Length);
        int n = 0;
        Assert.ThrowsAny<Exception>(() => UlRepair.Apply(p, choices, Base, UlSample.Limits, DateTime.Now, s =>
        {
            if (stop == 0 ? s == UlRepairStep.CfgWritten : s == UlRepairStep.PartRenamed && ++n == stop) throw new IOException("pendrive saiu");
        }, rollBack: false));
        switch (list)
        {
            case ListAfter.Changed: UlCfgFile.Add(_s.Root, new UlEntry("Outro", new GameCode("SLUS_200.00"), 1, DiscMedia.CD)); break;
            case ListAfter.Gone: File.Delete(_s.Cfg); break;
        }
        var info = UlRepairUndo.Latest(_s.Root)!;
        Assert.True(info.Interrupted);

        UlRepairUndo.Undo(_s.Root, info);   // never refuses

        bool atFrom = renames.All(r => File.Exists(Path.Combine(_s.Root, r.From))) && !renames.Any(r => File.Exists(Path.Combine(_s.Root, r.To)));
        bool atTo = renames.All(r => File.Exists(Path.Combine(_s.Root, r.To))) && !renames.Any(r => File.Exists(Path.Combine(_s.Root, r.From)));
        Assert.True(atFrom || atTo, "as partes ficaram divididas entre os dois nomes");
        Assert.Equal(bytes, renames.Sum(r => new FileInfo(Path.Combine(_s.Root, atFrom ? r.From : r.To)).Length));
        Assert.NotEqual(true, UlRepairUndo.Latest(_s.Root)?.Interrupted);
        Assert.False(UlRepair.Examine(_s.Root, Base, UlSample.Limits).Interrupted);
    }
}
