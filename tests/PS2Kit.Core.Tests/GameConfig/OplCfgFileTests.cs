using System.Text;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

public class OplCfgFileTests
{
    private static byte[] Ascii(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Parses_lf_crlf_and_bom()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Ascii("a=1\nb=2\r\n")).ToArray();
        var f = OplCfgFile.Parse(bytes);
        Assert.Equal("1", f.Get("a"));
        Assert.Equal("2", f.Get("b"));
        Assert.Equal(2, f.Entries.Count);
    }

    [Fact]
    public void Writes_crlf_without_bom()
    {
        var f = OplCfgFile.Parse(Ascii("a=1\nb=2\r\n"));
        var bytes = f.ToBytes();
        Assert.Equal(Ascii("a=1\r\nb=2\r\n"), bytes);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    [Fact]
    public void Unknown_keys_survive_save_in_order()
    {
        var f = OplCfgFile.Parse(Ascii("$DMA=3\r\nX=y\r\n$Compatibility=1"));
        f.SetInt("$Compatibility", 5);
        Assert.Equal(new[] { "$DMA", "X", "$Compatibility" }, f.Entries.Select(e => e.Key).ToArray());
        Assert.Equal("5", f.Get("$Compatibility"));
        Assert.Equal(Ascii("$DMA=3\r\nX=y\r\n$Compatibility=5\r\n"), f.ToBytes());
    }

    [Fact]
    public void New_key_goes_to_the_end()
    {
        var f = OplCfgFile.Parse(Ascii("a=1\r\n"));
        f.Set("b", "2");
        Assert.Equal(new[] { "a", "b" }, f.Entries.Select(e => e.Key).ToArray());
    }

    [Fact]
    public void Zero_or_empty_removes_key()
    {
        var f = OplCfgFile.Parse(Ascii("a=1\r\nb=2\r\nc=3\r\n"));
        f.SetInt("a", 0);
        f.Set("b", "");
        f.Set("c", null);
        Assert.True(f.IsEmpty);
        Assert.Empty(f.ToBytes());
        Assert.Equal(0, f.GetInt("a"));
    }

    [Fact]
    public void Value_keeps_spaces_and_equals()
    {
        var f = OplCfgFile.Parse(Ascii("Description=a = b \r\n"));
        Assert.Equal("a = b ", f.Get("Description"));
    }

    [Fact]
    public void Comments_blank_and_malformed_are_dropped()
    {
        var f = OplCfgFile.Parse(Ascii("# comment\r\n\r\nnoequals\r\n  \t k = v\r\n=novalue\r\nempty=\r\nok=1\r\n"));
        Assert.Equal(new[] { "k ", "ok" }, f.Entries.Select(e => e.Key).ToArray());
        Assert.Equal(" v", f.Get("k "));
    }

    [Fact]
    public void Long_key_and_value_are_cut_like_opl()
    {
        var key = new string('k', 40);
        var value = new string('v', 300);
        var f = OplCfgFile.Parse(Ascii($"{key}={value}\r\n"));
        var e = Assert.Single(f.Entries);
        Assert.Equal(31, e.Key.Length);
        Assert.Equal(255, Encoding.UTF8.GetByteCount(e.Value));
    }

    [Fact]
    public void Value_is_cut_on_a_character_boundary()
    {
        // 'é' takes 2 bytes: 128 of them are 256 bytes, so only 127 fit in 255.
        var f = OplCfgFile.Parse(Ascii("d=" + new string('é', 128) + "\r\n"));
        var v = f.Get("d")!;
        Assert.Equal(127, v.Length);
        Assert.Equal(254, Encoding.UTF8.GetByteCount(v));
    }

    [Fact]
    public void Duplicate_key_last_wins_first_position()
    {
        var f = OplCfgFile.Parse(Ascii("a=1\r\nb=2\r\na=3\r\n"));
        Assert.Equal(new[] { "a", "b" }, f.Entries.Select(e => e.Key).ToArray());
        Assert.Equal("3", f.Get("a"));
    }

    [Fact]
    public void Keys_are_case_sensitive()
    {
        var f = OplCfgFile.Parse(Ascii("a=1\r\n"));
        Assert.Null(f.Get("A"));
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData("  7x", 7)]
    [InlineData("-5", -5)]
    [InlineData("abc", 0)]
    [InlineData("0x10", 0)]
    public void GetInt_behaves_like_atoi(string text, int expected)
    {
        var f = new OplCfgFile();
        f.Set("n", text);
        Assert.Equal(expected, f.GetInt("n"));
        Assert.Equal(0, f.GetInt("missing"));
    }
}
