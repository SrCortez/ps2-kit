using System.Security.Cryptography;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Formatting;

/// <summary>
/// One open handle of the chosen disk, with every volume of the disk locked by the caller. All the writes of
/// <see cref="TableWriter"/> go through it, so the proof and the writes are always about the same disk.
/// </summary>
internal interface IDiskTarget
{
    /// <summary>The disk behind the handle is the chosen one and has this table id. Throws when it is not.</summary>
    void RequireChosen(string? layoutId);

    /// <summary>
    /// As above without the table id: bus, serial, size and not the Windows disk. A card reader may pass it with another
    /// card inside, so it never stands alone: see <see cref="MarkedDisk"/>.
    /// </summary>
    void RequireSameDisk();

    void Write(long offset, byte[] data);
    byte[] Read(long offset, int count);
    void Flush();
    void DeleteTable();
    void UpdateProperties();
    DiskTable ReadTable();
    void CreateDisk(byte[] createDisk);
    void SetLayout(byte[] layout);

    /// <summary>Gives Windows a short time to forget the old volumes. Not seeing them go is not an error (removable media).</summary>
    void WaitForOldVolumes();
}

/// <summary>
/// Order of the writes that replace what is on the disk. With <c>early</c>, the file system is written before the table
/// exists, so that Windows never shows a new volume without file system: other programs open such a volume and hold it
/// (docs/formatacao.md, "Por que o FAT32 vem antes da tabela").
/// </summary>
internal static class TableWriter
{
    private const int MiB = 1_048_576;

    /// <summary>Returns the id of the new table, read back from the disk.</summary>
    /// <param name="beforeFirstWrite">Called between the last proof and the first write: until then nothing was touched.</param>
    /// <param name="diskId">GPT only, as <paramref name="partitionId"/>: both are required when the plan asks for GPT, and refused otherwise.</param>
    /// <exception cref="ArgumentException">The ids do not match the plan: thrown before the first write.</exception>
    public static string Write(
        IDiskTarget disk, DiskInfo d, FormatPlan p, Fat32Layout? early, uint signature, uint serial,
        IProgress<double>? progress, Action beforeFirstWrite, Guid? diskId = null, Guid? partitionId = null)
    {
        // Every byte of the new table is built before the first write: what cannot be built is refused with the disk intact.
        if (p.UseGpt != (diskId is not null) || p.UseGpt != (partitionId is not null))
            throw new ArgumentException(Texts.TableWriter_Write);
        if (p.UseGpt && !p.Profile.AllowsGpt) throw new ArgumentException(Texts.TableWriter_Write2);
        var create = p.UseGpt ? DiskNative.BuildCreateGpt(diskId!.Value) : DiskNative.BuildCreateMbr(signature);
        var layout = p.UseGpt
            ? DiskNative.BuildGptLayout(diskId!.Value, partitionId!.Value, p, d.SizeBytes, d.LogicalSectorSize)
            : DiskNative.BuildMbrLayout(signature, p, d.LogicalSectorSize);
        var id = p.UseGpt ? DiskNative.GptId(diskId!.Value) : DiskNative.MbrId(signature);
        var zeros = new byte[MiB];
        var hidden = checked((uint)(p.OffsetBytes / Fat32Layout.SectorSize));
        if (early is not null) Fat32Writer.RequireValid(early, p.Profile.Label, hidden);
        var mark = RandomNumberGenerator.GetBytes(MarkedDisk.MarkBytes);
        var first = new byte[MiB];
        if (early is not null) mark.CopyTo(first, MarkedDisk.MarkOffset);

        disk.RequireChosen(d.LayoutId); // last thing before the first write, on the handle that writes
        beforeFirstWrite();
        disk.Write(0, first);                      // old table, or a file system without table. It brings the mark along
        var marked = new MarkedDisk(disk, mark);
        if (early is not null) marked.RequireMark();
        disk.Write(d.SizeBytes - MiB, zeros);      // spare GPT
        if (early is not null) marked.RequireMark();
        disk.Write(p.OffsetBytes, zeros);          // an old file system starting at the same place

        if (early is not null)
        {
            marked.RequireMark();
            try
            {
                disk.DeleteTable();
            }
            catch (IOException)
            {
                // The sectors of the table are zeros already; what Windows sees now is checked below.
            }
            disk.UpdateProperties();
            marked.RequireMarkAndNoTable();
            disk.WaitForOldVolumes();
            disk.RequireSameDisk();
            marked.RequireMarkAndNoTable();
            using (var partition = new PartitionStream(p.OffsetBytes, p.PartitionBytes, marked.Write, marked.Flush))
            {
                // Not cancellable: the old contents are gone.
                Fat32Writer.Write(partition, early, p.Profile.Label, serial, hidden, progress, CancellationToken.None);
            }
            disk.RequireSameDisk();
            // The mark stays: erasing it here would leave the table as the only write without a proof right before it.
            // Nothing reads that gap, and the next formatting writes over it.
            marked.RequireMarkAndNoTable();
        }

        disk.CreateDisk(create);
        disk.SetLayout(layout);
        disk.UpdateProperties();

        var now = disk.ReadTable();
        if (now.LayoutId != id || now.IsMbr == p.UseGpt || now.Partitions is not [var only]
            || only.Offset != p.OffsetBytes || only.Length != p.PartitionBytes || only.IsActive
            || (p.UseGpt ? only.GptType != DiskNative.BasicData : only.MbrType != p.Profile.MbrType || only.GptType is not null))
            throw new IOException(Texts.TableWriter_Write3);
        return id;
    }
}

/// <summary>
/// The disk while it has no table: a random mark, written together with the first zeros, proves that the handle still
/// reaches the same media. A card reader keeps bus, serial and size when the card is swapped. Once a proof fails nothing
/// else is written, not even the sector that <see cref="Fat32Writer"/> takes back after an error.
/// </summary>
internal sealed class MarkedDisk(IDiskTarget disk, byte[] mark)
{
    /// <summary>The last 4 KiB of the first MiB: after the MBR and GPT sectors (0 to 33), before the partition.</summary>
    public const int MarkBytes = 4096;
    public const int MarkOffset = 1_048_576 - MarkBytes;
    private const long CheckEvery = 4 * 1_048_576;

    private long _unproved;
    private bool _lost;

    public void RequireMark()
    {
        RequireNotLost();
        byte[] found;
        try
        {
            found = disk.Read(MarkOffset, MarkBytes);
        }
        catch (IOException e)
        {
            _lost = true;
            throw new DiskChangedException(Texts.TableWriter_RequireMark + e.Message, e);
        }
        if (!found.AsSpan().SequenceEqual(mark))
        {
            _lost = true;
            throw new DiskChangedException(Texts.TableWriter_RequireMark2);
        }
        _unproved = 0;
    }

    public void RequireMarkAndNoTable()
    {
        RequireMark();
        _lost = true; // until the table answers as it must
        if (!DiskNative.IsTableGone(disk.ReadTable()))
            throw new IOException(Texts.TableWriter_RequireMarkAndNoTable);
        _lost = false;
    }

    public void Write(long offset, byte[] data)
    {
        RequireNotLost();
        if (_unproved >= CheckEvery) RequireMark();
        var before = _unproved;
        _unproved = CheckEvery; // a write that fails is followed by a proof
        disk.Write(offset, data);
        _unproved = before + data.Length;
    }

    public void Flush()
    {
        RequireNotLost();
        _unproved = CheckEvery;
        disk.Flush();
        RequireMarkAndNoTable();
    }

    private void RequireNotLost()
    {
        if (_lost) throw new DiskChangedException(Texts.TableWriter_RequireNotLost);
    }
}

/// <summary>
/// A partition as a stream over a handle of the whole disk: position 0 is the first byte of the partition, and a write
/// that would leave the partition is refused before it happens.
/// </summary>
internal sealed class PartitionStream(long start, long length, Action<long, byte[]> writeAt, Action flush) : Stream
{
    public override bool CanRead => false;
    public override bool CanSeek => true;
    public override bool CanWrite => true;
    public override long Length => length;
    public override long Position { get; set; }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        const int sector = Fat32Layout.SectorSize;
        if (Position < 0 || buffer.Length > length - Position || Position % sector != 0 || buffer.Length % sector != 0)
            throw new IOException(Texts.TableWriter_Write4);
        writeAt(checked(start + Position), buffer.ToArray());
        Position += buffer.Length;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Flush() => flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
