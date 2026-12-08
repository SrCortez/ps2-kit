using System.Reflection;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public class CueSheetTests
{
    internal static string LoadResource(string name)
    {
        using var s = typeof(CueSheetTests).Assembly.GetManifestResourceStream("ps1/" + name)
                      ?? throw new InvalidOperationException(name);
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    [Fact]
    public void ParsesMultiFileAudio()
    {
        var cue = CueParser.Parse(LoadResource("FIFA97.cue"));
        Assert.Equal(7, cue.Tracks.Count);
        Assert.Equal(7, cue.Files.Count);
        var t2 = cue.Tracks[1];
        Assert.Equal(2, t2.Number);
        Assert.False(t2.IsData);
        Assert.Equal(0, t2.Index0Sectors);
        Assert.Equal(150, t2.Index1Sectors);
        Assert.Equal(1, t2.FileIndex);
    }

    [Fact]
    public void Mode2SecondTrackParsed()
    {
        var cue = CueParser.Parse(LoadResource("SFA3.cue"));
        Assert.Equal(2, cue.Tracks.Count);
        Assert.True(cue.Tracks[1].IsData);
    }

    [Fact]
    public void ParsesLfLineEndings()
    {
        var text = LoadResource("RoadRash3D.cue").Replace("\r\n", "\n");
        var cue = CueParser.Parse(text);
        Assert.Single(cue.Tracks);
        Assert.Equal(cue.Tracks[0].Index0Sectors, cue.Tracks[0].Index1Sectors);
    }

    [Fact]
    public void RejectsPregap()
    {
        const string text = "FILE \"a.bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n  TRACK 02 AUDIO\r\n    PREGAP 00:02:00\r\n    INDEX 01 00:00:00\r\n";
        Assert.Throws<Ps1FormatException>(() => CueParser.Parse(text));
    }

    [Fact]
    public void RejectsNonBinaryFile()
    {
        const string text = "FILE \"a.wav\" WAVE\r\n  TRACK 01 AUDIO\r\n    INDEX 01 00:00:00\r\n";
        Assert.Throws<Ps1FormatException>(() => CueParser.Parse(text));
    }

    [Theory]
    [InlineData("TRACK 99999999999 MODE2/2352", "INDEX 01 00:00:00")]   // does not fit in an int
    [InlineData("TRACK 00 MODE2/2352", "INDEX 01 00:00:00")]
    [InlineData("TRACK 100 MODE2/2352", "INDEX 01 00:00:00")]
    [InlineData("TRACK 01 MODE2/2352", "INDEX 01 99999999999:00:00")]
    [InlineData("TRACK 01 MODE2/2352", "INDEX 01 00:60:00")]
    [InlineData("TRACK 01 MODE2/2352", "INDEX 01 00:00:75")]
    [InlineData("TRACK 01 MODE2/2352", "INDEX 99999999999 00:00:00")]
    [InlineData("TRACK ٠١ MODE2/2352", "INDEX 01 00:00:00")]   // digits that are not ASCII
    public void HostileNumbersAreAMalformedCueNotACrash(string track, string index)
    {
        var text = $"FILE \"a.bin\" BINARY\r\n  {track}\r\n    {index}\r\n";

        var e = Assert.Throws<Ps1FormatException>(() => CueParser.Parse(text));

        Assert.Contains("CUE", e.Message);
    }

    [Fact]
    public void TooManyTracksAreAMalformedCue()
    {
        var sb = new System.Text.StringBuilder("FILE \"a.bin\" BINARY\r\n");
        for (var i = 0; i < 100; i++)
            sb.Append($"  TRACK {i % 99 + 1:00} {(i == 0 ? "MODE2/2352" : "AUDIO")}\r\n    INDEX 01 00:00:00\r\n");

        var e = Assert.Throws<Ps1FormatException>(() => CueParser.Parse(sb.ToString()));

        Assert.StartsWith("O CUE está malformado: tem faixas demais", e.Message);
    }

    [Fact]
    public void RejectsNoTracksAndAudioFirst()
    {
        Assert.Throws<Ps1FormatException>(() => CueParser.Parse("FILE \"a.bin\" BINARY\r\n"));
        Assert.Throws<Ps1FormatException>(() => CueParser.Parse("FILE \"a.bin\" BINARY\r\n TRACK 01 AUDIO\r\n  INDEX 01 00:00:00\r\n"));
    }

    [Fact]
    public void FindsBinCaseInsensitiveInSubfolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ps2kit-cue-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "sub"));
            var file = Path.Combine(folder, "sub", "Game.BIN");
            File.WriteAllBytes(file, [1]);
            Assert.Equal(file, CueParser.Resolve(folder, "sub/game.bin"));
            Assert.Null(CueParser.Resolve(folder, "sub/other.bin"));
        }
        finally { Directory.Delete(folder, true); }
    }
}
