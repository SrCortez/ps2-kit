using System.Text;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1OnStickTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid().ToString("N"));

    public Ps1OnStickTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string Put(string relative, int bytes)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public void Single_disc_game_is_listed_with_its_art()
    {
        Put(@"POPS\Crash.VCD", 10);
        Put(@"ART\XX.Crash.ELF_COV.png", 3);

        var g = Assert.Single(Ps1OnStick.Scan(_root));

        Assert.Equal("Crash", g.Title);
        Assert.Equal(GameStorage.Ps1, g.Storage);
        Assert.Equal(10, g.SizeBytes);
        Assert.Equal(["COV"], g.ArtTypesPresent);
        Assert.Equal("XX.Crash.ELF", Ps1OnStick.ArtKey(g));
    }

    [Fact]
    public void Config_column_follows_cheats_txt()
    {
        Put(@"POPS\Crash.VCD", 10);
        Put(@"POPS\D1_FF7.VCD", 5);
        Put(@"POPS\D2_FF7.VCD", 5);
        Put(@"POPS\Spyro.VCD", 5);
        Put(@"POPS\Crash\CHEATS.TXT", 3);
        Put(@"POPS\D2_FF7\CHEATS.TXT", 3);
        Put(@"POPS\Spyro\CHEATS.TXT.bak", 3);
        Put(@"POPS\CHEATS.TXT", 3);   // the one for every game does not mark any of them

        var games = Ps1OnStick.Scan(_root).ToDictionary(g => g.Title);

        Assert.True(games["Crash"].HasConfig);
        Assert.True(games["FF7"].HasConfig);
        Assert.False(games["Spyro"].HasConfig);
        Assert.All(games.Values, g => Assert.False(g.HasCheats));
    }

    [Fact]
    public void Discs_of_one_game_are_grouped()
    {
        Put(@"POPS\D1_FF7.VCD", 5);
        Put(@"POPS\D2_FF7.VCD", 6);
        Put(@"POPS\d3_ff7.VCD", 7);

        var g = Assert.Single(Ps1OnStick.Scan(_root));

        Assert.Equal("FF7", g.Title);
        Assert.Equal(18, g.SizeBytes);
        Assert.EndsWith("D1_FF7.VCD", g.Path);
        var discs = Ps1OnStick.DiscPaths(_root, g);
        Assert.Equal(["D1_FF7.VCD", "D2_FF7.VCD", "d3_ff7.VCD"], discs.Select(Path.GetFileName));
    }

    [Fact]
    public void Multi_disc_without_disc_1_uses_the_lowest_disc()
    {
        Put(@"POPS\D2_X.VCD", 5);
        Put(@"POPS\D3_X.VCD", 5);

        var g = Assert.Single(Ps1OnStick.Scan(_root));

        Assert.EndsWith("D2_X.VCD", g.Path);
        Assert.Equal("XX.D2_X.ELF", Ps1OnStick.ArtKey(g));
    }

    [Fact]
    public void Unreadable_code_is_null()
    {
        Put(@"POPS\Crash.VCD", 10);
        Assert.Null(Assert.Single(Ps1OnStick.Scan(_root)).Code);
    }

    [Fact]
    public void Code_is_read_from_disc_1()
    {
        var tmp = Path.Combine(_root, "tmp");
        var iso = File.ReadAllBytes(new TestIsoBuilder()
            .AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes("BOOT = cdrom:\\SLUS_007.94;1\r\nTCB = 4\r\n"))
            .Build(tmp));
        var raw = Ps1CodeTests.ToRaw(iso);
        var path = Path.Combine(_root, "POPS", "D1_G.VCD");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var fs = File.Create(path)) { fs.Write(new byte[VcdHeader.Size]); fs.Write(raw); }
        Put(@"POPS\D2_G.VCD", 10);

        var g = Assert.Single(Ps1OnStick.Scan(_root));

        Assert.Equal("SLUS_007.94", g.Code!.Value.Value);
    }

    [Fact]
    public void Part_files_and_popstarter_files_are_ignored()
    {
        Put(@"POPS\X.VCD.part", 5);
        Put(@"POPS\POPSTARTER.ELF", 5);
        Put(@"POPS\POPS_IOX.PAK", 5);

        Assert.Empty(Ps1OnStick.Scan(_root));
    }

    [Fact]
    public void Apps_folder_is_found_by_the_launcher_name()
    {
        Put(@"POPS\Crash.VCD", 10);
        Put(@"APPS\Crash (2)\XX.Crash.ELF", 4);
        var g = Assert.Single(Ps1OnStick.Scan(_root));

        Assert.Equal(Path.Combine(_root, "APPS", "Crash (2)"), Ps1OnStick.AppsFolder(_root, g));

        File.Delete(Path.Combine(_root, "APPS", "Crash (2)", "XX.Crash.ELF"));
        Assert.Null(Ps1OnStick.AppsFolder(_root, g));
    }

    [Fact]
    public void Missing_pops_folder_gives_an_empty_list() =>
        Assert.Empty(Ps1OnStick.Scan(_root));
}
