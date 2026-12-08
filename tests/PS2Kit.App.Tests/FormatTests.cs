using PS2Kit.App;

namespace PS2Kit.App.Tests;

public sealed class FormatTests
{
    [Theory]
    [InlineData(12.5 * 1024 * 1024, "12,5 MB/s")]
    [InlineData(0, "0,0 MB/s")]
    public void Speed_uses_brazilian_decimal_comma(double bytesPerSecond, string expected) =>
        Assert.Equal(expected, Format.Speed(bytesPerSecond));

    [Theory]
    [InlineData(2_684_354_560L, "2,5 GB")]
    [InlineData(734_003_200L, "700 MB")]
    [InlineData(0L, "0 MB")]
    public void Size_switches_to_megabytes_below_one_gigabyte(long bytes, string expected) =>
        Assert.Equal(expected, Format.Size(bytes));
}
