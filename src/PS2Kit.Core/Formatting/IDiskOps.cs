using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Formatting;

/// <summary>
/// The steps that touch a disk. <see cref="DiskFormatter"/> owns the order; an implementation must still prove, on the
/// handle it writes to, that it is the disk in <see cref="DiskInfo"/>.
/// </summary>
public interface IDiskOps
{
    /// <summary>
    /// Locks, then dismounts, every volume of the disk, and keeps them locked until the result is disposed. Erases
    /// nothing. Throws when any volume cannot be locked, with all of them released.
    /// </summary>
    /// <exception cref="VolumeInUseException">Another program is using a volume. Other errors: the disk could not be read or opened.</exception>
    IDisposable LockVolumes(DiskInfo d);

    /// <summary>
    /// Reads the first sector of the disk, after proving on that very handle that it is the chosen one, and returns its
    /// bytes (512 or 4096), for the caller to look for the classic PS2 format (<see cref="ApaHeader"/>). Writes nothing.
    /// Only valid while the result of <see cref="LockVolumes"/> is alive.
    /// </summary>
    /// <exception cref="IOException">The sector could not be read, or the disk not proved: the caller stops without writing.</exception>
    byte[] ReadFirstSector(DiskInfo d);

    /// <summary>
    /// Erases the old contents and writes the new partition table (MBR, or GPT when <see cref="FormatPlan.UseGpt"/>), with a FAT32 already inside the partition when
    /// <see cref="FormatPlan.EarlyFat32"/> asks for it. Only valid while the result of <see cref="LockVolumes"/> is alive.
    /// Cannot be cancelled.
    /// </summary>
    /// <exception cref="VolumeInUseException">Windows refused a write because a volume there is in use.</exception>
    /// <exception cref="DiskUntouchedException">Refused before the first write. Any other exception may come after it.</exception>
    void WriteSinglePartition(DiskInfo d, FormatPlan p, IProgress<double>? progress);

    /// <summary>
    /// Makes the partition just written ready (its FAT32 may be there already) and returns the root of its volume (<c>G:\</c>).
    /// </summary>
    /// <exception cref="VolumeInUseException">Windows refused to format.</exception>
    string FormatVolume(DiskInfo d, FormatPlan p, IProgress<double>? progress, CancellationToken ct);

    /// <summary>
    /// For the log only: the value of Force in the last call to the Windows Format, whether it worked or not. Null when Windows
    /// was not called to format.
    /// </summary>
    bool? FormatForced { get; }

    /// <summary>What Windows now says about the disk. Writes nothing.</summary>
    DiskReadBack ReadBack(int diskNumber);
}

/// <param name="Layout">Compared with the plan, field by field.</param>
/// <param name="LayoutId">
/// Id of the very table <paramref name="Layout"/> was read from, written as in <see cref="DiskInfo.LayoutId"/>. It is
/// random, so it is not in the plan: it only tells later whether this is still the disk that was formatted. Null when unknown.
/// </param>
public sealed record DiskReadBack(ActualLayout Layout, string? LayoutId);

/// <param name="PartitionType">The type of the partition on a GPT disk; null on an MBR one, where <paramref name="MbrType"/> says it.</param>
public sealed record ActualLayout(
    bool IsMbr,
    int PartitionCount,
    byte MbrType,
    bool IsActive,
    long OffsetBytes,
    string FileSystem,
    int ClusterBytes,
    string Label,
    string Root,
    Guid? PartitionType = null);

/// <summary>Another program is using a volume of the disk, so Windows refused to lock, write or format.</summary>
public sealed class VolumeInUseException(string message, Exception? inner = null) : IOException(message, inner)
{
    /// <summary>Who has the volume open: 1 to 3 names, or empty when unknown. Only for the screen and the local log.</summary>
    public IReadOnlyList<string> Programs { get; init; } = [];
}

/// <summary>In the middle of the writes, the disk behind the handle stopped being (or could not be proved to be) the one being written.</summary>
public sealed class DiskChangedException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>
/// The operation stopped with a guarantee: this formatting had not written anything to the disk. Never thrown once the
/// table was replaced.
/// </summary>
public sealed class DiskUntouchedException(string message, Exception? inner = null) : IOException(message, inner);
