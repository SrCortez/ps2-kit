namespace PS2Kit.Core.Disks;

/// <summary>
/// A volume of a disk. <paramref name="Root"/> is its drive letter (<c>G:\</c>), the folder it is mounted in when it
/// has no letter, or null when it has neither.
/// </summary>
public sealed record VolumeInfo(string? Root, string Label, string FileSystem, long SizeBytes, long FreeBytes)
{
    /// <summary>Every way to reach the volume: letter, mounted folders and <c>\\?\Volume{...}\</c>.</summary>
    public IReadOnlyList<string> AccessPaths { get; init; } = [];
}

/// <summary>A physical disk as Windows reports it. A null property means Windows did not say: never a "no".</summary>
public sealed record DiskInfo(
    int Number,
    string Model,
    string? Serial,
    string? UniqueId,
    int? BusType,
    long SizeBytes,
    bool? IsSystem,
    bool? IsBoot,
    bool? IsReadOnly,
    int LogicalSectorSize,
    IReadOnlyList<VolumeInfo> Volumes)
{
    /// <summary>
    /// True only when every volume of the disk was found and read. The default (false) makes
    /// <see cref="DiskPolicy"/> refuse the disk.
    /// </summary>
    public bool VolumesComplete { get; init; }

    /// <summary>
    /// Windows did not tell the partitions at all: listed only so that the user learns why it is refused. Whoever waits for
    /// a disk to be readable again must treat it as absent.
    /// </summary>
    public bool PartitionsUnread { get; init; }

    /// <summary>
    /// Id written in the partition table: <c>MBR:</c> + signature or <c>GPT:</c> + disk GUID; null for a RAW disk.
    /// It comes from the disk alone, never from the volume list, which may be longer for an elevated process.
    /// </summary>
    public string? LayoutId { get; init; }

    public DiskIdentity Identity => new(Number, Serial, UniqueId, SizeBytes, LayoutId);

    /// <summary>
    /// Trims blanks and NULs; null when nothing is left. Every text of a disk goes through here, from WMI or from the
    /// disk handle, so that both can be compared.
    /// </summary>
    internal static string? Clean(string? text) =>
        text?.Trim().Trim((char)0).Trim() is { Length: > 0 } clean ? clean : null;
}

/// <summary>What tells one disk from another; checked again right before the first write.</summary>
/// <remarks>
/// The <c>UniqueId</c> of a USB stick without serial usually comes from the port, so <paramref name="LayoutId"/> is what
/// tells two equal sticks apart. Two blank (RAW) sticks of the same model and size, without serial and swapped in the
/// same port, stay indistinguishable. The same goes for sticks whose MBR signature is equal (zero or cloned).
/// </remarks>
public sealed record DiskIdentity(int Number, string? Serial, string? UniqueId, long SizeBytes, string? LayoutId)
{
    /// <summary>
    /// For caution only, never to allow anything: false when the two are surely different sticks. Number, port and table may
    /// have changed since.
    /// </summary>
    public bool MayBeSameStick(DiskIdentity other) => SizeBytes == other.SizeBytes && Serial == other.Serial;
}
