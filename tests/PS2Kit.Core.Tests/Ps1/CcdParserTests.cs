using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class CcdParserTests
{
    internal const string TwoTracks = """
        [CloneCD]
        Version=3
        [Disc]
        TocEntries=5
        Sessions=1
        [Entry 0]
        Session=1
        Point=0xa0
        [TRACK 1]
        MODE=2
        INDEX 1=0
        [TRACK 2]
        MODE=0
        INDEX 0=10
        INDEX 1=12
        """;

    private static string NoTracks => CcdParser.NoTracksText;
    private static string Malformed => CcdParser.MalformedText;

    [Fact]
    public void Reads_tracks_modes_and_positions()
    {
        var sheet = CcdParser.Parse(TwoTracks, "Jogo.img");

        Assert.Equal(["Jogo.img"], sheet.Files);
        Assert.Equal(2, sheet.Tracks.Count);
        var t1 = sheet.Tracks[0];
        Assert.Equal((1, true, 0, "MODE2/2352", 0L, 0L), (t1.Number, t1.IsData, t1.FileIndex, t1.Mode, t1.Index0Sectors, t1.Index1Sectors));
        var t2 = sheet.Tracks[1];
        Assert.Equal((2, false, 0, "AUDIO", 10L, 12L), (t2.Number, t2.IsData, t2.FileIndex, t2.Mode, t2.Index0Sectors, t2.Index1Sectors));
    }

    [Fact]
    public void Mode_1_is_data()
    {
        var sheet = CcdParser.Parse("[track 1]\r\nmode=1\r\nindex 1=0\r\n", "a.img");
        Assert.Equal("MODE1/2352", Assert.Single(sheet.Tracks).Mode);
    }

    [Fact]
    public void Index_0_is_optional()
    {
        var sheet = CcdParser.Parse(TwoTracks.Replace("INDEX 0=10\n", "").Replace("INDEX 0=10\r\n", ""), "a.img");
        Assert.Equal(12, sheet.Tracks[1].Index0Sectors);
    }

    [Fact]
    public void Without_tracks_is_refused()
    {
        var e = Assert.Throws<Ps1FormatException>(() => CcdParser.Parse("[CloneCD]\nVersion=3\n[Entry 0]\nSession=1\n", "a.img"));
        Assert.Equal(NoTracks, e.Message);
    }

    [Fact]
    public void First_track_must_be_data()
    {
        var e = Assert.Throws<Ps1FormatException>(() => CcdParser.Parse("[TRACK 1]\nMODE=0\nINDEX 1=0\n", "a.img"));
        Assert.Contains("não é de dados", e.Message);
    }

    [Theory]
    [InlineData("INDEX 1=-1")]
    [InlineData("INDEX 1=abc")]
    [InlineData("INDEX 1=99999999999")]
    [InlineData("INDEX 1=")]
    [InlineData("MODE=7")]
    [InlineData("MODE=x")]
    public void Broken_numbers_are_refused(string line)
    {
        var text = $"[TRACK 1]\nMODE=2\nINDEX 1=0\n[TRACK 2]\nMODE=0\nINDEX 1=5\n".Replace(
            line.StartsWith("MODE") ? "MODE=0" : "INDEX 1=5", line);
        var e = Assert.Throws<Ps1FormatException>(() => CcdParser.Parse(text, "a.img"));
        Assert.Equal(Malformed, e.Message);
    }

    [Theory]
    [InlineData("[TRACK 0]")]
    [InlineData("[TRACK 100]")]
    [InlineData("[TRACK x]")]
    public void Track_numbers_out_of_a_cd_are_refused(string header)
    {
        var e = Assert.Throws<Ps1FormatException>(() => CcdParser.Parse($"[TRACK 1]\nMODE=2\nINDEX 1=0\n{header}\nMODE=0\nINDEX 1=5\n", "a.img"));
        Assert.Equal(Malformed, e.Message);
    }

    [Fact]
    public void More_than_99_tracks_is_refused()
    {
        var text = string.Concat(Enumerable.Range(1, 100).Select(n => $"[TRACK {Math.Min(n, 99)}]\nMODE={(n == 1 ? 2 : 0)}\nINDEX 1={n * 10}\n"));
        Assert.Throws<Ps1FormatException>(() => CcdParser.Parse(text, "a.img"));
    }

    [Theory]
    [InlineData("[TRACK 1]\nMODE=2\nINDEX 1=20\n[TRACK 2]\nMODE=0\nINDEX 1=10\n")]   // second track before the first
    [InlineData("[TRACK 1]\nMODE=2\nINDEX 1=0\n[TRACK 2]\nMODE=0\nINDEX 0=15\nINDEX 1=12\n")]   // pause after the start
    [InlineData("[TRACK 1]\nMODE=2\nINDEX 1=0\n[TRACK 1]\nMODE=0\nINDEX 1=12\n")]   // the same track twice
    [InlineData("[TRACK 2]\nMODE=2\nINDEX 1=0\n[TRACK 1]\nMODE=0\nINDEX 1=12\n")]   // numbers going down
    public void Positions_must_go_up(string text)
    {
        var e = Assert.Throws<Ps1FormatException>(() => CcdParser.Parse(text, "a.img"));
        Assert.Equal(Malformed, e.Message);
    }

    [Fact]
    public void A_track_without_mode_or_start_is_refused()
    {
        Assert.Equal(Malformed, Assert.Throws<Ps1FormatException>(() => CcdParser.Parse("[TRACK 1]\nINDEX 1=0\n", "a.img")).Message);
        Assert.Equal(Malformed, Assert.Throws<Ps1FormatException>(() => CcdParser.Parse("[TRACK 1]\nMODE=2\n", "a.img")).Message);
    }
}
