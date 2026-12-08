using System.Text;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1CodeTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    private string BuildIso(string cnf) =>
        new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Encoding.ASCII.GetBytes(cnf)).Build(_tmp);

    /// <summary>Wraps each 2048-byte sector in a 2352-byte raw sector (mode 2 form 1 by default).</summary>
    internal static byte[] ToRaw(byte[] iso, byte mode = 2)
    {
        var raw = new byte[iso.Length / 2048 * 2352];
        int dataOffset = mode == 2 ? 24 : 16;
        for (int i = 0; i < iso.Length / 2048; i++)
        {
            var s = raw.AsSpan(i * 2352, 2352);
            s[0] = 0;
            s.Slice(1, 10).Fill(0xFF);
            s[11] = 0;
            s[12] = 0; s[13] = 2; s[14] = (byte)(i % 75); // MSF
            s[15] = mode;
            iso.AsSpan(i * 2048, 2048).CopyTo(s[dataOffset..]);
        }
        return raw;
    }

    private string WriteRaw(string cnf, byte mode = 2, int prefix = 0)
    {
        var iso = File.ReadAllBytes(BuildIso(cnf));
        var raw = ToRaw(iso, mode);
        var path = Path.Combine(_tmp, Guid.NewGuid().ToString("N") + ".bin");
        using var fs = File.Create(path);
        fs.Write(new byte[prefix]);
        fs.Write(raw);
        return path;
    }

    private const string Cnf = "BOOT = cdrom:\\SLUS_007.94;1\r\nTCB = 4\r\n";

    [Fact]
    public void ReadsCodeFromRawBin() =>
        Assert.Equal("SLUS_007.94", Ps1Code.FromBin(WriteRaw(Cnf))!.Value.Value);

    [Fact]
    public void ReadsCodeFromMode1Bin() =>
        Assert.Equal("SLUS_007.94", Ps1Code.FromBin(WriteRaw(Cnf, mode: 1))!.Value.Value);

    [Fact]
    public void ReadsCodeFromVcd() =>
        Assert.Equal("SLUS_007.94", Ps1Code.FromVcd(WriteRaw(Cnf, prefix: VcdHeader.Size))!.Value.Value);

    [Fact]
    public void ReadsCodeFromStream()
    {
        using var ms = new MemoryStream(ToRaw(File.ReadAllBytes(BuildIso(Cnf))));
        Assert.Equal("SLUS_007.94", Ps1Code.FromStream(ms)!.Value.Value);
        Assert.True(ms.CanRead); // caller keeps ownership
    }

    [Fact]
    public void NoBootLineGivesNull() =>
        Assert.Null(Ps1Code.FromBin(WriteRaw("TCB = 4\r\n")));

    [Fact]
    public void NotAnIsoGivesNull()
    {
        var path = Path.Combine(_tmp, "junk.bin");
        Directory.CreateDirectory(_tmp);
        File.WriteAllBytes(path, new byte[2352 * 40]);
        Assert.Null(Ps1Code.FromBin(path));
        File.WriteAllBytes(path, new byte[10]);
        Assert.Null(Ps1Code.FromBin(path));
    }

    [Fact]
    public void MissingFileThrows() =>
        Assert.ThrowsAny<IOException>(() => Ps1Code.FromBin(Path.Combine(_tmp, "nope.bin")));

    [Fact]
    public void RawSectorStreamExposesUserDataOnly()
    {
        var iso = File.ReadAllBytes(BuildIso(Cnf));
        using var raw = new RawSectorStream(new MemoryStream(ToRaw(iso)), 0, iso.Length / 2048 * 2352, leaveOpen: false);
        Assert.Equal(iso.Length, raw.Length);
        var buf = new byte[3000];
        raw.Position = 16 * 2048 + 2040; // crosses a sector boundary
        raw.ReadExactly(buf);
        Assert.Equal(iso.AsSpan(16 * 2048 + 2040, 3000).ToArray(), buf);
        Assert.False(raw.CanWrite);
        Assert.Throws<NotSupportedException>(() => raw.Write(buf, 0, 1));
    }
}
