using System.Diagnostics;
using System.Runtime.Versioning;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Sharing;

namespace PS2Kit.Core.Tests.Sharing;

/// <summary>The real Windows answers, on folders and a junction made inside the test's own temporary folder.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsFolderFactsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-facts-" + Guid.NewGuid().ToString("N"));

    private sealed class NoDisks : IDiskCatalog
    {
        public IReadOnlyList<DiskInfo> List() => [];
    }

    public WindowsFolderFactsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        // The junction first, by itself: deleting it never touches its target.
        var link = Path.Combine(_dir, "atalho");
        if (Directory.Exists(link)) Directory.Delete(link);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "mklink /J falhou");
    }

    [Fact]
    public void A_junction_is_a_link_and_its_real_path_is_the_target()
    {
        var target = Directory.CreateDirectory(Path.Combine(_dir, "alvo")).FullName;
        var link = Path.Combine(_dir, "atalho");
        Junction(link, target);
        var facts = new WindowsFolderFacts(new NoDisks());

        Assert.True(facts.IsLink(link));
        Assert.False(facts.IsLink(target));
        Assert.False(facts.IsLink(Path.Combine(_dir, "nao-existe")));
        Assert.Equal(facts.RealPathOf(target), facts.RealPathOf(link), ignoreCase: true);
        Assert.Equal(facts.PhysicalVolumeOf(target), facts.PhysicalVolumeOf(link));
    }

    [Fact]
    public void Junction_inside_a_chosen_folder_is_refused_by_the_rule()
    {
        var target = Directory.CreateDirectory(Path.Combine(_dir, "alvo")).FullName;
        var lib = Directory.CreateDirectory(Path.Combine(_dir, "lib")).FullName;
        var facts = new WindowsFolderFacts(new NoDisks());
        var rule = new NetworkLibrary(facts);
        var library = new NetworkFolder(facts.RealPathOf(lib)!, facts.PhysicalVolumeOf(lib)!);

        var dvd = Path.Combine(lib, "DVD");
        Junction(dvd, target);
        try
        {
            Assert.Throws<NetworkLibraryException>(() => rule.RequireInside(library, Path.Combine(dvd, "a.iso")));
        }
        finally { Directory.Delete(dvd); }
        Assert.True(Directory.Exists(target));
    }

    [Fact]
    public void Temp_folder_is_writable_and_its_disk_is_unknown_without_a_catalog()
    {
        var facts = new WindowsFolderFacts(new NoDisks());
        Assert.False(facts.IsReadOnly(_dir));
        Assert.Equal(DiskPlace.Unknown, facts.PlaceOf(_dir));
        Assert.Empty(facts.Entries(_dir));
        Assert.NotNull(facts.PhysicalVolumeOf(_dir));
    }

    [Fact]
    public void Short_name_resolves_to_the_long_one()
    {
        var longName = Directory.CreateDirectory(Path.Combine(_dir, "Pasta com nome comprido")).FullName;
        var facts = new WindowsFolderFacts(new NoDisks());
        var real = facts.RealPathOf(longName)!;
        Assert.EndsWith("Pasta com nome comprido", real);
        // Short names may be off on this volume; when there is one, it leads to the same real place.
        var shortName = ShortPath(longName);
        if (shortName is not null && !string.Equals(shortName, longName, StringComparison.OrdinalIgnoreCase))
            Assert.Equal(real, facts.RealPathOf(shortName), ignoreCase: true);
    }

    private static string? ShortPath(string path)
    {
        var buffer = new System.Text.StringBuilder(1024);
        return GetShortPathNameW(path, buffer, (uint)buffer.Capacity) == 0 ? null : buffer.ToString();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetShortPathNameW(string longPath, System.Text.StringBuilder shortPath, uint length);

    [Fact]
    public void The_walk_finds_a_junction_deep_inside_without_entering_it()
    {
        var lib = Directory.CreateDirectory(Path.Combine(_dir, "PS2Rede", "DVD", "sub")).Parent!.Parent!.FullName;
        File.WriteAllText(Path.Combine(lib, "DVD", "a.iso"), "a");
        Assert.Null(WindowsFolderFacts.FindProblemInside(lib));

        var target = Directory.CreateDirectory(Path.Combine(_dir, "alvo")).FullName;
        var link = Path.Combine(lib, "DVD", "sub", "atalho");
        Junction(link, target);
        try
        {
            Assert.Equal(new InsideProblem(link, false), WindowsFolderFacts.FindProblemInside(lib));
            Assert.Equal(new InsideProblem(link, false), new WindowsFolderFacts(new NoDisks()).ProblemInside(lib));
        }
        finally { Directory.Delete(link); }   // the junction by itself: its target is never touched
        Assert.True(Directory.Exists(target));
    }

    [Fact]
    public void The_walk_of_a_folder_that_is_gone_is_a_problem_not_a_pass()
    {
        var gone = Path.Combine(_dir, "sumiu");
        Assert.Equal(new InsideProblem(gone, true), WindowsFolderFacts.FindProblemInside(gone));
    }
}
