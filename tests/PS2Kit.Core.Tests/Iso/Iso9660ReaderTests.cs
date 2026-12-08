using System.Text;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Iso;

public sealed class Iso9660ReaderTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    private const string Cnf = "BOOT2 = cdrom0:\\SLUS_203.12;1\r\n";

    [Fact]
    public void Reads_root_file_case_insensitive_and_with_version()
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes(Cnf)).Build(_tmp);
        using var r = Iso9660Reader.Open(iso);
        Assert.Equal(Cnf, Encoding.ASCII.GetString(r.ReadRootFile("system.cnf")!));
        Assert.Equal(Cnf, Encoding.ASCII.GetString(r.ReadRootFile("SYSTEM.CNF;1")!));
        Assert.True(r.RootFileExists("System.Cnf"));
    }

    [Fact]
    public void A_huge_SYSTEM_CNF_is_refused_instead_of_loaded_into_memory()
    {
        // The real file has about 100 bytes; a hostile or broken image may declare hundreds of MB.
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", new byte[Iso9660Reader.MaxSystemCnfBytes + 1]).Build(_tmp);
        using (var r = Iso9660Reader.Open(iso))
        {
            Assert.Throws<InvalidIsoException>(() => r.ReadRootFile("SYSTEM.CNF", Iso9660Reader.MaxSystemCnfBytes));
            Assert.Equal(Iso9660Reader.MaxSystemCnfBytes + 1, r.ReadRootFile("SYSTEM.CNF")!.Length);   // who asks for no limit still reads it
        }

        Assert.Throws<InvalidIsoException>(() => PS2Kit.Core.Games.DiscInspector.Inspect(iso));
    }

    [Fact]
    public void Ignores_broken_udf()
    {
        var iso = new TestIsoBuilder().WithGarbageUdf().AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes(Cnf)).Build(_tmp);
        using var r = Iso9660Reader.Open(iso);
        Assert.Equal(Cnf, Encoding.ASCII.GetString(r.ReadRootFile("SYSTEM.CNF")!));
    }

    [Fact]
    public void Missing_file_returns_null()
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", new byte[] { 1 }).Build(_tmp);
        using var r = Iso9660Reader.Open(iso);
        Assert.Null(r.ReadRootFile("NOPE.TXT"));
        Assert.False(r.RootFileExists("NOPE.TXT"));
        Assert.Null(r.ReadFileByPath("GAME\\NOPE.ELF"));
    }

    [Fact]
    public void Not_an_iso_throws_InvalidIsoException()
    {
        Directory.CreateDirectory(_tmp);
        var p = Path.Combine(_tmp, "zeros.iso");
        File.WriteAllBytes(p, new byte[64 * 1024]);
        Assert.Throws<InvalidIsoException>(() => Iso9660Reader.Open(p));
    }

    [Fact]
    public void Tiny_file_throws_InvalidIsoException()
    {
        Directory.CreateDirectory(_tmp);
        var p = Path.Combine(_tmp, "tiny.iso");
        File.WriteAllBytes(p, new byte[10]);
        Assert.Throws<InvalidIsoException>(() => Iso9660Reader.Open(p));
    }

    [Fact]
    public void Reads_file_in_subdirectory()
    {
        var elf = Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray();
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", new byte[] { 1 })
            .AddFile("GAME", "SLUS_203.12", elf).AddFile("GAME\\SUB", "X.BIN", new byte[] { 9 }).Build(_tmp);
        using var r = Iso9660Reader.Open(iso);
        Assert.Equal(elf, r.ReadFileByPath("GAME\\SLUS_203.12"));
        Assert.Equal(elf, r.ReadFileByPath("\\game\\slus_203.12;1"));
        Assert.Equal(new byte[] { 9 }, r.ReadFileByPath("GAME\\SUB\\X.BIN"));
        Assert.Null(r.ReadRootFile("GAME")); // a directory is not a file
        Assert.True(r.FileExistsByPath("\\game\\slus_203.12;1"));
        Assert.True(r.FileExistsByPath("GAME\\SUB\\X.BIN"));
        Assert.False(r.FileExistsByPath("GAME\\NOPE.ELF"));
        Assert.False(r.FileExistsByPath("GAME"));   // a directory is not a file
    }

    [Fact]
    public void Volume_size_matches_pvd()
    {
        var iso = new TestIsoBuilder().AddRootFile("A.TXT", new byte[3000]).Build(_tmp);
        using var r = Iso9660Reader.Open(iso);
        Assert.Equal(new FileInfo(iso).Length, r.VolumeSizeBytes);
        Assert.Equal(0, r.VolumeSizeBytes % 2048);
    }

    [Fact]
    public void Directory_loop_terminates()
    {
        var iso = new TestIsoBuilder().AddFile("A", "F.TXT", new byte[] { 1 }).Build(_tmp);
        // Point directory A back at the root extent (sector 20): A -> root -> A -> ...
        var bytes = File.ReadAllBytes(iso);
        int off = 20 * 2048;
        off += bytes[off];   // skip '.'
        off += bytes[off];   // skip '..'; now at record A
        BitConverter.GetBytes(20).CopyTo(bytes, off + 2);
        File.WriteAllBytes(iso, bytes);
        using var r = Iso9660Reader.Open(iso);
        Assert.Null(r.ReadFileByPath("A\\A\\A\\A\\F.TXT"));
    }

    [Fact]
    public void Corrupt_directory_record_throws_InvalidIsoException()
    {
        var iso = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", new byte[] { 1 }).Build(_tmp);
        var bytes = File.ReadAllBytes(iso);
        int off = 20 * 2048;
        off += bytes[off];
        off += bytes[off];          // third record (SYSTEM.CNF)
        bytes[off + 32] = 250;      // name length runs past the record
        File.WriteAllBytes(iso, bytes);
        using var r = Iso9660Reader.Open(iso);
        Assert.Throws<InvalidIsoException>(() => r.ReadRootFile("SYSTEM.CNF"));
    }
}
