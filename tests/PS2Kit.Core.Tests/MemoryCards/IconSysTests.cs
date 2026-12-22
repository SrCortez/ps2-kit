using System.Buffers.Binary;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

public sealed class IconSysTests
{
    [Fact]
    public void Title_is_read_from_shift_jis_and_wide_letters_become_normal()
    {
        // Full-width letters, as Japanese saves write them, and a Japanese word that must stay.
        var icon = CardBuilder.Icon("ＦＩＮＡＬ　ＦＡＮＴＡＳＹ", "セーブ");

        Assert.Equal("FINAL FANTASY セーブ", IconSys.Title(icon));
    }

    [Fact]
    public void Line_break_out_of_range_gives_one_line()
    {
        var icon = CardBuilder.Icon("Um", "Dois");
        BinaryPrimitives.WriteUInt16LittleEndian(icon.AsSpan(6), 500);

        Assert.Equal("UmDois", IconSys.Title(icon));
    }

    [Fact]
    public void Short_file_or_wrong_magic_is_null()
    {
        var icon = CardBuilder.Icon("Um", "Dois");
        Assert.Null(IconSys.Title(icon.AsSpan(0, 900)));
        icon[0] = (byte)'X';
        Assert.Null(IconSys.Title(icon));
        Assert.Null(IconSys.Title(CardBuilder.Icon("", "")));
    }

    [Fact]
    public void Control_characters_are_dropped()
    {
        var icon = CardBuilder.Icon("A\u0001B", "");
        Assert.Equal("A B", IconSys.Title(icon));
    }
}
