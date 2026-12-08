namespace PS2Kit.Core.Copy;

/// <summary>Progress report for long copy operations (split, join, copy to drive).</summary>
public sealed record CopyProgress(long BytesDone, long BytesTotal, double BytesPerSecond, string Stage);
