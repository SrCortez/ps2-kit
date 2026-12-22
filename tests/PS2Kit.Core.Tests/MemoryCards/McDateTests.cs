using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>The 8-byte date of a memory card entry: decimal fields, Japan time (UTC+9) whatever the time zone of the console.</summary>
public sealed class McDateTests
{
    private static ulong Raw(params byte[] b) => BitConverter.ToUInt64(b, 0);

    [Fact]
    public void Date_is_written_in_japan_time()
    {
        var raw = McDate.Write(new DateTimeOffset(2026, 12, 13, 23, 30, 0, TimeSpan.FromHours(-3)));

        Assert.Equal(new byte[] { 0x00, 0x00, 0x1E, 0x0B, 0x0E, 0x0C, 0xEA, 0x07 }, BitConverter.GetBytes(raw));
    }

    [Fact]
    public void Date_round_trips()
    {
        var when = new DateTimeOffset(2004, 2, 29, 5, 6, 7, TimeSpan.Zero);

        var back = McDate.Read(McDate.Write(when));

        Assert.Equal(when, back);
        Assert.Equal(TimeSpan.FromHours(9), back!.Value.Offset);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0, 1, 0, 0xEA, 0x07 })]       // mês 0
    [InlineData(new byte[] { 0, 0, 0, 0, 1, 13, 0xEA, 0x07 })]      // mês 13
    [InlineData(new byte[] { 0, 0, 0, 0, 31, 2, 0xEA, 0x07 })]      // 31/02
    [InlineData(new byte[] { 0, 0, 0, 24, 1, 1, 0xEA, 0x07 })]      // hora 24
    [InlineData(new byte[] { 0, 60, 0, 0, 1, 1, 0xEA, 0x07 })]      // segundo 60
    [InlineData(new byte[] { 0, 0, 0, 0, 1, 1, 0, 0 })]             // ano 0
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF })]
    public void Impossible_dates_are_null(byte[] bytes) => Assert.Null(McDate.Read(Raw(bytes)));
}
