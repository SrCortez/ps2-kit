using PS2Kit.Core.Check;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

/// <summary>"Apagar sobras…" of split games: never a whole game, never while a repair stopped in the middle.</summary>
public sealed class UlOrphanDeleteTests : IDisposable
{
    private readonly UlSample _s = new();

    public void Dispose() => _s.Dispose();

    /// <summary>ul.cfg has only Ico; GT4 is whole but out of the list; FFX is out of the list and lost its part 2.</summary>
    private async Task<(UlEntry Ico, UlEntry Gt4, UlEntry Ffx)> MixedAsync()
    {
        var ico = await _s.PutAsync("SCUS_971.13", "Ico");
        var gt4 = await _s.PutAsync("SLES_500.01", "Gran Turismo 4");
        var ffx = await _s.PutAsync("SLUS_203.12", "Final Fantasy X");
        UlCfgFile.RemoveRecord(_s.Root, gt4);
        UlCfgFile.RemoveRecord(_s.Root, ffx);
        File.Delete(_s.PartPath(ffx, 1));
        return (ico, gt4, ffx);
    }

    [Fact]
    public async Task Check_never_sends_incomplete_parts_to_apagar_sobras()
    {
        await MixedAsync();
        foreach (var f in DriveChecker.ExpectedFolders) Directory.CreateDirectory(Path.Combine(_s.Root, f));
        var issues = DriveChecker.Check(_s.Root, new CheckOptions(new VolumeFacts("FAT32", 32_768), UlPartBytes: UlSample.Part)).Issues;

        Assert.Contains(issues, i => i.Title == "Partes de SLUS_203.12 sem registro no ul.cfg.");
        Assert.DoesNotContain(issues, i => i.Explanation.Contains("Apagar sobras"));
    }

    [Fact]
    public async Task Following_the_advice_never_deletes_a_whole_game()
    {
        var (_, gt4, ffx) = await MixedAsync();

        var plan = UlCfgFile.PlanOrphanDelete(_s.Root, UlSample.Limits);
        Assert.Equal([_s.PartPath(ffx, 0), _s.PartPath(ffx, 2)], plan.Deletable);
        Assert.Equal(["SLES_500.01"], plan.WholeGames);
        Assert.False(plan.Interrupted);

        Assert.Equal(2, UlCfgFile.DeleteOrphanParts(_s.Root, UlSample.Limits));

        for (int i = 0; i < gt4.Parts; i++) Assert.True(File.Exists(_s.PartPath(gt4, i)));
        Assert.False(File.Exists(_s.PartPath(ffx, 0)));
        Assert.False(File.Exists(_s.PartPath(ffx, 2)));
    }

    [Fact]
    public async Task Set_that_cannot_be_read_is_kept()
    {
        await _s.PutAsync("SCUS_971.13", "Ico");
        // One short part whose content is not a disc: complete by its numbering, but its disc cannot be read.
        var odd = Path.Combine(_s.Root, "ul.12345678.SLUS_209.99.00");
        File.WriteAllBytes(odd, new byte[1000]);

        var plan = UlCfgFile.PlanOrphanDelete(_s.Root, UlSample.Limits);

        Assert.Empty(plan.Deletable);
        Assert.Equal(["SLUS_209.99"], plan.Unchecked);
        Assert.Equal(0, UlCfgFile.DeleteOrphanParts(_s.Root, UlSample.Limits));
        Assert.True(File.Exists(odd));
    }

    [Fact]
    public async Task Nothing_is_deleted_while_a_repair_stopped_in_the_middle()
    {
        var (_, _, ffx) = await MixedAsync();
        _s.Interrupt();

        var plan = UlCfgFile.PlanOrphanDelete(_s.Root, UlSample.Limits);

        Assert.True(plan.Interrupted);
        Assert.Empty(plan.Deletable);
        Assert.Equal(0, UlCfgFile.DeleteOrphanParts(_s.Root, UlSample.Limits));
        Assert.True(File.Exists(_s.PartPath(ffx, 0)));
    }
}
