using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;

namespace PS2Kit.Core.Tests.Games;

public sealed class BinCueSourceTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-bincue-" + Guid.NewGuid().ToString("N"));

    public BinCueSourceTests() => Directory.CreateDirectory(_tmp);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { /* best effort */ } }

    private static readonly byte[] Sync = [0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0];

    /// <summary>Wraps each 2048-byte sector of <paramref name="iso"/> in a synthetic 2352-byte raw sector.</summary>
    internal static byte[] Wrap(byte[] iso, int mode)
    {
        int sectors = iso.Length / 2048;
        var raw = new byte[sectors * 2352];
        for (int i = 0; i < sectors; i++)
        {
            int o = i * 2352;
            Sync.CopyTo(raw, o);
            raw[o + 12] = 0; raw[o + 13] = 2; raw[o + 14] = (byte)(i % 75);   // MSF header
            raw[o + 15] = (byte)mode;
            int data = mode == 1 ? 16 : 24;
            if (mode == 2) { raw[o + 18] = raw[o + 22] = 0x08; }              // sub-header
            Array.Copy(iso, i * 2048, raw, o + data, 2048);
            Array.Fill(raw, (byte)0xEE, o + data + 2048, 2352 - data - 2048); // EDC/ECC placeholder
        }
        return raw;
    }

    private string NewIso(string code = "SLUS_203.12") => GameSourceTests.MakeIso(Path.Combine(_tmp, "iso"), code);

    private static byte[] ReadAll(Stream s) { using var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray(); }

    private string WriteCue(string name, string body) { var p = Path.Combine(_tmp, name); File.WriteAllText(p, body); return p; }

    private static string Msf(int frames) => $"{frames / 4500:D2}:{frames % 4500 / 75:D2}:{frames % 75:D2}";

    private void CheckRaw(int mode, string trackType)
    {
        var iso = File.ReadAllBytes(NewIso());
        File.WriteAllBytes(Path.Combine(_tmp, "g.bin"), Wrap(iso, mode));
        var cue = WriteCue("g.cue", $"FILE \"g.bin\" BINARY\r\n  TRACK 01 {trackType}\r\n    INDEX 01 00:00:00\r\n");

        var image = BinCueSource.Resolve(cue);
        Assert.True(image.Raw2352);
        Assert.False(image.HasAudio);
        using var s = GameSource.OpenIso(cue);
        Assert.Equal(iso.Length, s.Length);
        Assert.Equal(iso, ReadAll(s));
        Assert.Equal(SourceKind.BinCue, DiscInspector.Inspect(cue).Source);
    }

    [Fact] public void Cue_mode1_2352_reads_same_iso() => CheckRaw(1, "MODE1/2352");

    [Fact] public void Cue_mode2_2352_reads_same_iso() => CheckRaw(2, "MODE2/2352");

    [Fact]
    public void Cue_mode1_2048_is_plain_range()
    {
        var iso = File.ReadAllBytes(NewIso());
        File.WriteAllBytes(Path.Combine(_tmp, "g.bin"), iso);
        var cue = WriteCue("g.cue", "FILE \"g.bin\" BINARY\n TRACK 01 MODE1/2048\n  INDEX 01 00:00:00\n");
        Assert.False(BinCueSource.Resolve(cue).Raw2352);
        using var s = GameSource.OpenIso(cue);
        Assert.Equal(iso, ReadAll(s));
    }

    [Fact]
    public void Lone_raw_bin_is_detected()
    {
        var iso = File.ReadAllBytes(NewIso());
        var bin = Path.Combine(_tmp, "lone.bin");
        File.WriteAllBytes(bin, Wrap(iso, 2));
        Assert.True(BinCueSource.Resolve(bin).Raw2352);
        using var s = GameSource.OpenIso(bin);
        Assert.Equal(iso, ReadAll(s));
    }

    [Fact]
    public void Lone_2048_bin_is_iso()
    {
        var iso = File.ReadAllBytes(NewIso());
        var bin = Path.Combine(_tmp, "renamed.bin");
        File.WriteAllBytes(bin, iso);
        var image = BinCueSource.Resolve(bin);
        Assert.False(image.Raw2352);
        Assert.Equal(iso.Length, image.Length);
        using var s = GameSource.OpenIso(bin);
        Assert.Equal(iso, ReadAll(s));
        Assert.Equal(SourceKind.BinCue, DiscInspector.Inspect(bin).Source);
    }

    [Fact]
    public void Bin_with_sibling_cue_uses_cue()
    {
        // The cue's data track starts 3 sectors into the file, which sniffing the .bin alone would not find.
        var iso = File.ReadAllBytes(NewIso());
        var raw = Wrap(iso, 2);
        var padded = new byte[3 * 2352 + raw.Length];
        raw.CopyTo(padded, 3 * 2352);
        File.WriteAllBytes(Path.Combine(_tmp, "g.bin"), padded);
        WriteCue("g.cue", "FILE \"g.bin\" BINARY\n TRACK 01 MODE2/2352\n  INDEX 01 00:00:03\n");

        var image = BinCueSource.Resolve(Path.Combine(_tmp, "g.bin"));
        Assert.Equal(3 * 2352, image.Offset);
        using var s = BinCueSource.Open(image);
        Assert.Equal(iso, ReadAll(s));
    }

    [Fact]
    public void Cue_with_audio_sets_HasAudio_and_reads_only_data()
    {
        var iso = File.ReadAllBytes(NewIso());
        var raw = Wrap(iso, 2);
        int dataSectors = raw.Length / 2352;
        var audio = new byte[5 * 2352];
        Array.Fill(audio, (byte)0x55);
        File.WriteAllBytes(Path.Combine(_tmp, "g.bin"), [.. raw, .. audio]);
        var cue = WriteCue("g.cue",
            "FILE \"g.bin\" BINARY\n TRACK 01 MODE2/2352\n  INDEX 01 00:00:00\n" +
            $" TRACK 02 AUDIO\n  INDEX 00 {Msf(dataSectors)}\n  INDEX 01 {Msf(dataSectors + 2)}\n");

        var image = BinCueSource.Resolve(cue);
        Assert.True(image.HasAudio);
        Assert.Equal((long)dataSectors * 2352, image.Length);
        using var s = GameSource.OpenIso(cue);
        Assert.Equal(iso.Length, s.Length);
        Assert.Equal(iso, ReadAll(s));
        Assert.True(DiscInspector.Inspect(cue).HasAudio);
    }

    [Fact]
    public void Ps2_cue_with_the_wrong_name_opens_the_bin()
    {
        var iso = File.ReadAllBytes(NewIso());
        File.WriteAllBytes(Path.Combine(_tmp, "g.bin"), Wrap(iso, 2));
        var cue = WriteCue("g.cue", "FILE \"C:\\rips\\velho.bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n");

        var image = BinCueSource.Resolve(cue);

        Assert.Equal(Path.Combine(_tmp, "g.bin"), image.BinPath);
        using var s = GameSource.OpenIso(cue);
        Assert.Equal(iso, ReadAll(s));
    }

    [Fact]
    public void Ps2_cue_in_doubt_keeps_the_old_message()
    {
        File.WriteAllBytes(Path.Combine(_tmp, "a.bin"), new byte[2352 * 4]);
        File.WriteAllBytes(Path.Combine(_tmp, "b.bin"), new byte[2352 * 4]);
        var cue = WriteCue("g.cue", "FILE \"velho.bin\" BINARY\n TRACK 01 MODE2/2352\n  INDEX 01 00:00:00\n");
        var e = Assert.Throws<InvalidIsoException>(() => BinCueSource.Resolve(cue));
        Assert.Equal("O .cue não aponta para um .bin que exista na mesma pasta. Deixe os dois juntos e tente de novo.", e.Message);
    }

    [Fact]
    public void Ps2_cue_of_2048_byte_sectors_is_not_corrected()
    {
        File.WriteAllBytes(Path.Combine(_tmp, "g.bin"), new byte[2048 * 4]);
        var cue = WriteCue("g.cue", "FILE \"velho.bin\" BINARY\n TRACK 01 MODE1/2048\n  INDEX 01 00:00:00\n");
        Assert.Throws<InvalidIsoException>(() => BinCueSource.Resolve(cue));
    }

    [Fact]
    public void Cue_missing_bin_is_clear_error()
    {
        var cue = WriteCue("g.cue", "FILE \"nao-existe.bin\" BINARY\n TRACK 01 MODE2/2352\n  INDEX 01 00:00:00\n");
        var e = Assert.Throws<InvalidIsoException>(() => BinCueSource.Resolve(cue));
        Assert.Equal("O .cue não aponta para um .bin que exista na mesma pasta. Deixe os dois juntos e tente de novo.", e.Message);
    }

    [Fact]
    public void Cue_without_data_track_is_clear_error()
    {
        File.WriteAllBytes(Path.Combine(_tmp, "g.bin"), new byte[2352 * 4]);
        var cue = WriteCue("g.cue", "FILE \"g.bin\" BINARY\n TRACK 01 AUDIO\n  INDEX 01 00:00:00\n");
        Assert.Throws<InvalidIsoException>(() => BinCueSource.Resolve(cue));
    }

    private static string RefusalOf(string path) => Assert.Throws<InvalidIsoException>(() => DiscInspector.Inspect(path)).Message;

    [Fact]
    public void Lone_bin_with_music_tracks_asks_for_the_cue()
    {
        var bin = Path.Combine(_tmp, "musica.bin");
        var audio = new byte[5 * 2352];
        Array.Fill(audio, (byte)0x55);
        File.WriteAllBytes(bin, [.. Wrap(File.ReadAllBytes(NewIso()), 2), .. audio]);
        Assert.Equal(BinCueSource.NeedsCueMessage, RefusalOf(bin));
    }

    [Theory]
    [InlineData(100)]          // only the last sector is broken: everything the reader needs is still there
    [InlineData(2352 * 3 + 7)]
    public void Lone_bin_cut_short_says_it_is_incomplete(int missing)
    {
        var bin = Path.Combine(_tmp, "cortado.bin");
        var raw = Wrap(File.ReadAllBytes(NewIso()), 2);
        File.WriteAllBytes(bin, raw[..^missing]);
        Assert.Equal(BinCueSource.CutBinMessage, RefusalOf(bin));
    }

    [Fact]
    public void Bin_that_ends_before_the_next_track_of_the_cue_says_it_is_incomplete()
    {
        var raw = Wrap(File.ReadAllBytes(NewIso()), 2);
        int sectors = raw.Length / 2352;
        File.WriteAllBytes(Path.Combine(_tmp, "g.bin"), raw[..((sectors - 1) * 2352)]);
        var cue = WriteCue("g.cue", "FILE \"g.bin\" BINARY\n TRACK 01 MODE2/2352\n  INDEX 01 00:00:00\n" +
            $" TRACK 02 AUDIO\n  INDEX 01 {Msf(sectors)}\n");
        Assert.Equal(BinCueSource.CutBinMessage, RefusalOf(cue));
    }

    [Fact]
    public void Cue_with_one_file_per_track_is_read()
    {
        var iso = File.ReadAllBytes(NewIso());
        File.WriteAllBytes(Path.Combine(_tmp, "t1.bin"), Wrap(iso, 2));
        File.WriteAllBytes(Path.Combine(_tmp, "t2.bin"), new byte[4 * 2352]);
        var cue = WriteCue("g.cue", "FILE \"t1.bin\" BINARY\n TRACK 01 MODE2/2352\n  INDEX 01 00:00:00\n" +
            "FILE \"t2.bin\" BINARY\n TRACK 02 AUDIO\n  INDEX 00 00:00:00\n  INDEX 01 00:02:00\n");
        var disc = DiscInspector.Inspect(cue);
        Assert.True(disc.HasAudio);
        Assert.Equal(iso.Length, disc.SizeBytes);
    }

    [Theory]
    [InlineData("REM vazio\n")]
    [InlineData("FILE \"g.bin\" BINARY\n TRACK 01 AUDIO\n  INDEX 01 00:00:00\n")]
    public void Errors_of_a_ps2_cue_do_not_talk_about_ps1(string body) =>
        Assert.DoesNotContain("PS1", RefusalOf(WriteCue("ruim.cue", body)));
}
