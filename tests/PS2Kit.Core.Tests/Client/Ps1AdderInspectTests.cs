using System.Text;
using PS2Kit.Core.Client;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Tests.Ps1;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Client;

/// <summary>What a resume finds on the stick about a PS1 game written before the crash. Reads only.</summary>
public sealed class Ps1AdderInspectTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-ps1inspect-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_tmp, "pendrive");
    private string Pops => Path.Combine(Root, "POPS");

    public Ps1AdderInspectTests() => Directory.CreateDirectory(Pops);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private static Ps1Game Game(string name, int discs) =>
        new(@"D:\PS1\" + name + ".cue", name, Ps1Names.OplTitle(name),
            Enumerable.Range(1, discs).Select(n => new Ps1Disc(n, Ps1SourceKind.Cue, $@"D:\PS1\{name} (Disc {n}).cue", 1, DateTime.UtcNow)).ToList(),
            null, null);

    /// <summary>A VCD whose disc has a SYSTEM.CNF booting <paramref name="code"/>.</summary>
    private string Vcd(string fileName, string code)
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes($"BOOT = cdrom:\\{code};1\r\n"))
            .Build(Path.Combine(_tmp, "iso-" + Guid.NewGuid().ToString("N")));
        var raw = Ps1CodeTests.ToRaw(File.ReadAllBytes(iso));
        var path = Path.Combine(Pops, fileName);
        File.WriteAllBytes(path, new byte[VcdHeader.Size].Concat(raw).ToArray());
        return path;
    }

    [Fact]
    public void Inspect_reads_code_extents_and_cover()
    {
        var g = Game("Final Fantasy VII (USA)", 2);
        Vcd("D1_Final Fantasy VII (USA).VCD", "SCUS_941.63");
        var d2 = Vcd("D2_Final Fantasy VII (USA).VCD", "SCUS_941.64");
        Directory.CreateDirectory(Path.Combine(Root, "ART"));
        File.WriteAllBytes(Path.Combine(Root, "ART", Ps1Names.ElfName(g) + "_COV.jpg"), [1]);
        var asked = new List<string>();

        var found = Ps1Adder.InspectOnStick(g, Root, p => { asked.Add(p); return p == d2 ? 3 : 1; });

        Assert.Equal(new Ps1Inspection(new GameCode("SCUS_941.63"), true, true), found);   // the code of disc 1
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public void Only_the_png_or_jpg_cover_counts()
    {
        var g = Game("Crash Bandicoot (USA)", 1);
        Vcd("Crash Bandicoot (USA).VCD", "SCUS_944.26");
        Directory.CreateDirectory(Path.Combine(Root, "ART"));
        File.WriteAllBytes(Path.Combine(Root, "ART", Ps1Names.ElfName(g) + "_ICO.png"), [1]);

        Assert.False(Ps1Adder.InspectOnStick(g, Root, _ => 1).HasCover);

        File.WriteAllBytes(Path.Combine(Root, "ART", Ps1Names.ElfName(g) + "_COV.png"), [1]);
        Assert.True(Ps1Adder.InspectOnStick(g, Root, _ => 1).HasCover);
    }

    [Fact]
    public void Inspect_of_a_missing_file_is_unknown()
    {
        var g = Game("Crash Bandicoot (USA)", 1);

        var found = Ps1Adder.InspectOnStick(g, Root, _ => throw new FileNotFoundException("x"));

        Assert.Equal(new Ps1Inspection(null, false, false), found);
    }

    [Fact]
    public void A_vcd_that_is_not_a_disc_has_no_code()
    {
        var g = Game("Crash Bandicoot (USA)", 1);
        File.WriteAllBytes(Path.Combine(Pops, "Crash Bandicoot (USA).VCD"), new byte[VcdHeader.Size + 2352 * 3]);

        Assert.Equal(new Ps1Inspection(null, false, false), Ps1Adder.InspectOnStick(g, Root, _ => 1));
    }

    [Fact]
    public void Inspect_writes_nothing()
    {
        var g = Game("Crash Bandicoot (USA)", 1);
        var vcd = Vcd("Crash Bandicoot (USA).VCD", "SCUS_944.26");
        var before = File.ReadAllBytes(vcd);

        Ps1Adder.InspectOnStick(g, Root, _ => 1);

        Assert.Equal(before, File.ReadAllBytes(vcd));
        Assert.Equal([vcd], Directory.GetFiles(Root, "*", SearchOption.AllDirectories));
    }
}
