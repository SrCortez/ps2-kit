using System.Text;
using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

public sealed class Snes9xConfigTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-snescfg-" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_root, "snes9x", "ps2.cfg");

    public Snes9xConfigTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public void Reading_a_missing_file_gives_the_ports_defaults()
    {
        var c = Snes9xConfig.Read(_root);
        Assert.Equal((0, 0, -1, 2, 1), (c.VideoMode, c.Filter, c.Frameskip, c.Sound, c.Renderer));
    }

    [Fact]
    public void Writing_keeps_the_keys_it_does_not_know()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "# ajustes\r\nrecent_rom=mass:/SNES/a.sfc\r\nvideo_mode=1\r\nlast_dir=mass:/SNES/\r\nfilter=9\r\n");
        var c = Snes9xConfig.Read(_root);
        Assert.Equal(1, c.VideoMode);
        Assert.Equal(0, c.Filter);   // 9 is out of range: the default
        c.VideoMode = 3;
        c.Sound = 0;
        c.Write(_root);

        Assert.Equal("# ajustes\nrecent_rom=mass:/SNES/a.sfc\nvideo_mode=3\nlast_dir=mass:/SNES/\nfilter=0\nframeskip=-1\nsound=0\nrenderer=1\n",
            File.ReadAllText(File_));
        var again = Snes9xConfig.Read(_root);
        Assert.Equal((3, 0), (again.VideoMode, again.Sound));
    }

    [Fact]
    public void A_value_out_of_range_is_refused()
    {
        var c = Snes9xConfig.Read(_root);
        Assert.Throws<ArgumentOutOfRangeException>(() => c.VideoMode = 6);
        Assert.Throws<ArgumentOutOfRangeException>(() => c.Frameskip = -2);
        Assert.Throws<ArgumentOutOfRangeException>(() => c.Renderer = 2);
        Assert.Equal(0, c.VideoMode);
    }

    [Fact]
    public void Writes_LF_without_BOM_and_leaves_no_part()
    {
        Snes9xConfig.Read(_root).Write(_root);
        var bytes = File.ReadAllBytes(File_);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal("video_mode=0\nfilter=0\nframeskip=-1\nsound=2\nrenderer=1\n", Encoding.UTF8.GetString(bytes));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(File_)!));
    }

    [Fact]
    public void Bytes_that_are_not_utf8_and_comments_come_back_as_they_were()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllBytes(File_, [.. Encoding.Latin1.GetBytes("video_mode=3 # meu\nlast_dir=mass:/caf\u00E9\n")]);
        var c = Snes9xConfig.Read(_root);
        c.VideoMode = 1;
        c.Write(_root);
        Assert.StartsWith("video_mode=1 # meu\nlast_dir=mass:/caf\u00E9\n", Encoding.Latin1.GetString(File.ReadAllBytes(File_)));
    }

    [Fact]
    public void A_huge_file_is_not_read()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "video_mode=3\n" + new string('#', 100_000));
        Assert.Equal(0, Snes9xConfig.Read(_root).VideoMode);
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_never_replaced_by_the_defaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "video_mode=3\nlast_dir=mass:/x\n");
        Snes9xConfig config;
        using (File.Open(File_, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            config = Snes9xConfig.Read(_root);   // locked: only the defaults can be shown
            Assert.Throws<IOException>(() => config.Write(_root));
        }
        Assert.Equal("video_mode=3\nlast_dir=mass:/x\n", File.ReadAllText(File_));

        config.Write(_root);   // readable again: what the program does not know stays
        Assert.Contains("last_dir=mass:/x", File.ReadAllText(File_));
        Assert.Contains("video_mode=0", File.ReadAllText(File_));
    }

    [Fact]
    public void A_config_the_drive_did_not_keep_is_refused_and_leaves_no_part()
    {
        PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = path => { var b = File.ReadAllBytes(path); b[0] ^= 0xFF; return new MemoryStream(b); };
        try
        {
            Assert.Throws<PS2Kit.Core.Copy.WriteNotKeptException>(() => Snes9xConfig.Read(_root).Write(_root));
        }
        finally { PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = null; }
        Assert.False(File.Exists(File_));
        Assert.False(File.Exists(File_ + ".part"));
    }
}
