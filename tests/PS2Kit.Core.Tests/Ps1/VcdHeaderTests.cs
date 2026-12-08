using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public class VcdHeaderTests
{
    // BIN sizes from Data/LEIA.md.
    private static readonly Dictionary<string, long[]> Sizes = new()
    {
        ["RoadRash3D"] = [610621536],
        ["WorldCup98"] = [710640336],
        ["SFA3"] = [484081584, 43248576],
        ["FIFA97"] = [432826800, 29684592, 29449392, 23016672, 21389088, 12402096, 22162896],
    };

    private static byte[] LoadBytes(string name)
    {
        using var s = typeof(VcdHeaderTests).Assembly.GetManifestResourceStream("ps1/" + name)
                      ?? throw new InvalidOperationException(name);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    [Theory]
    [InlineData("RoadRash3D")]
    [InlineData("WorldCup98")]
    [InlineData("SFA3")]
    [InlineData("FIFA97")]
    public void MatchesPsxvcd(string key)
    {
        var cue = CueParser.Parse(CueSheetTests.LoadResource(key + ".cue"));
        var header = VcdHeader.Build(cue, Sizes[key]);
        var expected = LoadBytes(key + ".hdr");

        Assert.Equal(0x100000, header.Length);
        Assert.Equal(0x410, expected.Length);
        Assert.Equal(expected, header[..0x410]);
        Assert.All(header[0x410..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void LooksValidAcceptsPsxvcdHeader()
    {
        var cue = CueParser.Parse(CueSheetTests.LoadResource("RoadRash3D.cue"));
        var header = VcdHeader.Build(cue, Sizes["RoadRash3D"]);
        Assert.True(VcdHeader.LooksValid(header.AsSpan(0, 0x410), 0x100000 + 610621536L));
        Assert.False(VcdHeader.LooksValid(header.AsSpan(0, 0x410), 0x100000 + 610621536L + 2352));
        Assert.Equal(610621536L / 2352, VcdHeader.TotalSectors(header));
    }

    [Fact]
    public void RejectsMoreTracksThanTheTableHolds()
    {
        // Built by hand: the parser already refuses it, but the header must not write past its table either.
        var tracks = Enumerable.Range(0, 200_000).Select(i => new CueTrack(i % 99 + 1, i == 0, 0, 0, 0)).ToList();
        var cue = new CueSheet(["a.bin"], tracks);

        Assert.Throws<Ps1FormatException>(() => VcdHeader.Build(cue, [2352L * 10]));
    }

    [Fact]
    public void RejectsSizeNotMultipleOfSector()
    {
        var cue = CueParser.Parse(CueSheetTests.LoadResource("RoadRash3D.cue"));
        Assert.Throws<Ps1FormatException>(() => VcdHeader.Build(cue, [610621537]));
    }
}
