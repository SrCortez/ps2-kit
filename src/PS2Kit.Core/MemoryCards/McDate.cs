namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// The 8-byte date of a memory card entry, kept as the raw <see cref="ulong"/> (little-endian) so a save goes out exactly as
/// it came in: byte 0 reserved, 1 second, 2 minute, 3 hour, 4 day, 5 month, 6–7 year, in decimal, always in Japan time (UTC+9).
/// </summary>
internal static class McDate
{
    private static readonly TimeSpan Japan = TimeSpan.FromHours(9);

    /// <summary>The date in Japan time; null when it cannot be a date (month 0, 31/02, all 0xFF…).</summary>
    public static DateTimeOffset? Read(ulong raw)
    {
        int second = (int)(raw >> 8 & 0xFF), minute = (int)(raw >> 16 & 0xFF), hour = (int)(raw >> 24 & 0xFF);
        int day = (int)(raw >> 32 & 0xFF), month = (int)(raw >> 40 & 0xFF), year = (int)(raw >> 48 & 0xFFFF);
        if (year is < 1 or > 9999 || month is < 1 or > 12 || hour > 23 || minute > 59 || second > 59) return null;
        if (day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        return new DateTimeOffset(year, month, day, hour, minute, second, Japan);
    }

    /// <summary>The raw date of <paramref name="when"/>, converted to Japan time.</summary>
    public static ulong Write(DateTimeOffset when)
    {
        var t = when.ToOffset(Japan);
        return (ulong)t.Second << 8 | (ulong)t.Minute << 16 | (ulong)t.Hour << 24
            | (ulong)t.Day << 32 | (ulong)t.Month << 40 | (ulong)t.Year << 48;
    }
}
