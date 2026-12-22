using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using PS2Kit.Core.Disks;
using Access = PS2Kit.Core.Formatting.DiskDevice.Access;

namespace PS2Kit.Core.Formatting;

/// <summary>
/// The real formatting steps. Needs an elevated process. Each write proves its target on the very handle it uses:
/// the physical disk by bus, serial, size and table id; a volume by the disk and position it sits on. Use one
/// instance per formatting, from one thread. See docs/formatacao.md.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDiskOps : IDiskOps
{
    private const int MiB = 1_048_576;
    private const string Scope = @"root\Microsoft\Windows\Storage";

    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(250);
    /// <summary>For each volume the disk already had. When it is over the formatting is refused: this lock is never forced.</summary>
    private static readonly TimeSpan LockTime = TimeSpan.FromSeconds(10);
    /// <summary>For Windows to stop listing the volumes of the erased table. Short: on removable media one may stay.</summary>
    private static readonly TimeSpan OldVolumeTime = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan VolumeTime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LetterTime = TimeSpan.FromSeconds(5);
    /// <summary>
    /// Asked of WMI, but not a limit to count on: a synchronous InvokeMethod probably ignores it (not measured), so Format
    /// may hang for as long as Windows does. The window deals with that (see "Sem notícia" in docs/formatacao.md).
    /// </summary>
    private static readonly TimeSpan FormatTime = TimeSpan.FromMinutes(10);

    private readonly bool _allowVirtual;
    private VolumeLocks? _locks;

    /// <summary>
    /// The disk this instance partitioned and the random signature it wrote there. From then on that signature, read
    /// back from the disk itself, is what proves a disk number still means the chosen disk.
    /// </summary>
    private (int Number, string LayoutId)? _written;

    /// <summary>Random serial of the FAT32 this instance wrote before the table; null when it wrote none.</summary>
    private uint? _earlySerial;

    public bool? FormatForced { get; private set; }

    public WindowsDiskOps() : this(allowVirtual: false) { }

    /// <summary><paramref name="allowVirtual"/> exists only for tests that format a VHD they created.</summary>
    internal WindowsDiskOps(bool allowVirtual) => _allowVirtual = allowVirtual;

    public IDisposable LockVolumes(DiskInfo d)
    {
        if (_locks is { Released: false } || _written is not null)
            throw new DiskUntouchedException(Texts.WindowsDiskOps_LockVolumes);

        RequireChosenIntact(d);
        var volumes = DiskDevice.VolumesOnDisk(d.Number);
        RequireListed(d, volumes.Keys);

        var handles = new List<SafeFileHandle>();
        try
        {
            foreach (var (path, extents) in volumes)
            {
                var volume = OpenToLock(path);
                handles.Add(volume);
                var now = DiskDevice.ReadExtents(volume);
                if (now.Count != 1 || now[0].Disk != d.Number || !now.SequenceEqual(extents))
                    throw new DiskUntouchedException(TextFormat.With(Texts.WindowsDiskOps_LockVolumes2, path, d.Number));
                Lock(volume, LockTime);
            }
            if (!DiskDevice.VolumesOnDisk(d.Number).Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(volumes.Keys))
                throw new DiskUntouchedException(Texts.WindowsDiskOps_LockVolumes3);

            // With every volume held, the disk is proved again on a new handle; only then the first dismount.
            RequireChosenIntact(d);
            foreach (var volume in handles) DiskDevice.Dismount(volume);
            return _locks = new VolumeLocks(d.Identity, handles);
        }
        catch
        {
            // Closing the handle gives the lock back; Windows mounts the volume again on the next access.
            foreach (var volume in handles) volume.Dispose();
            throw;
        }
    }

    public byte[] ReadFirstSector(DiskInfo d)
    {
        if (_locks is not { Released: false } locks || locks.Disk != d.Identity || _written is not null)
            throw new IOException(Texts.WindowsDiskOps_ReadFirstSector);
        if (d.LogicalSectorSize is not (512 or 4096)) throw new IOException(Texts.WindowsDiskOps_ReadFirstSector2);
        // A handle that cannot write: this step only reads, and proves the disk before reading.
        using var disk = DiskDevice.OpenDisk(d.Number, Access.Read);
        RequireChosen(disk, d, d.LayoutId);
        return DiskDevice.ReadAt(disk, 0, d.LogicalSectorSize);
    }

    public void WriteSinglePartition(DiskInfo d, FormatPlan p, IProgress<double>? progress)
    {
        var writing = false;
        try
        {
            if (_locks is not { Released: false } locks || locks.Disk != d.Identity)
                throw new IOException(Texts.WindowsDiskOps_WriteSinglePartition);
            if (d.LogicalSectorSize is not (512 or 4096) || p.OffsetBytes != MiB || p.PartitionBytes < MiB || p.PartitionBytes % MiB != 0
                || p.OffsetBytes + p.PartitionBytes > d.SizeBytes - MiB)
                throw new IOException(Texts.WindowsDiskOps_WriteSinglePartition2);
            var early = p.EarlyFat32(d.LogicalSectorSize);
            if (early is not null && early.TotalSectors * (long)Fat32Layout.SectorSize > p.PartitionBytes)
                throw new IOException(Texts.WindowsDiskOps_WriteSinglePartition3);
            // GPT only for the goal that allows it, and never above its own size limit.
            if ((p.UseGpt && !p.Profile.AllowsGpt) || d.SizeBytes > p.Profile.MaxDiskBytes)
                throw new IOException(Texts.WindowsDiskOps_WriteSinglePartition4);

            using var disk = DiskDevice.OpenDisk(d.Number, Access.ReadWrite);
            DiskDevice.RequireWritable(disk);
            var serial = NewId();
            Guid? diskId = p.UseGpt ? Guid.NewGuid() : null, partitionId = p.UseGpt ? Guid.NewGuid() : null;
            _written = (d.Number, TableWriter.Write(
                new Target(this, disk, d), d, p, early, NewId(), serial, progress, () => writing = true, diskId, partitionId));
            if (early is not null) _earlySerial = serial;
        }
        catch (Exception e) when (!writing)
        {
            throw new DiskUntouchedException(Texts.WindowsDiskOps_Target + e.Message, e);
        }
        catch (IOException e) when (DiskNative.IsInUse(e))
        {
            // No write is forced: one over a volume that Windows mounted meanwhile is refused by Windows itself.
            throw new VolumeInUseException(Texts.WindowsDiskOps_Target2, e);
        }
    }

    /// <summary>The handle of <see cref="WriteSinglePartition"/>, the only one that writes on the disk.</summary>
    private sealed class Target(WindowsDiskOps ops, SafeFileHandle disk, DiskInfo d) : IDiskTarget
    {
        public void RequireChosen(string? layoutId) => ops.RequireChosen(disk, d, layoutId);
        public void RequireSameDisk() => ops.RequireChosen(disk, d, DiskDevice.ReadTable(disk).LayoutId);
        public void Write(long offset, byte[] data) => DiskDevice.WriteAt(disk, offset, data);
        public byte[] Read(long offset, int count) => DiskDevice.ReadAt(disk, offset, count);
        public void Flush() => DiskDevice.Flush(disk);
        public void DeleteTable() => DiskDevice.DeleteTable(disk);
        public void UpdateProperties() => DiskDevice.UpdateProperties(disk);
        public DiskTable ReadTable() => DiskDevice.ReadTable(disk);
        public void CreateDisk(byte[] createDisk) => DiskDevice.CreateDisk(disk, createDisk);
        public void SetLayout(byte[] layout) => DiskDevice.SetLayout(disk, layout);

        public void WaitForOldVolumes() => Retry(OldVolumeTime, () =>
        {
            try
            {
                return DiskDevice.VolumesOnDisk(d.Number).Count == 0 ? this : null;
            }
            catch (IOException)
            {
                return null; // volumes come and go right now
            }
        });
    }

    public string FormatVolume(DiskInfo d, FormatPlan p, IProgress<double>? progress, CancellationToken ct)
    {
        FormatForced = null;
        ct.ThrowIfCancellationRequested();
        progress?.Report(0);
        var early = p.EarlyFat32(d.LogicalSectorSize) is not null;
        var force = false;
        var final = false;
        OnVolume(d, p, path =>
        {
            var ours = early && WaitForFat32(path) == _earlySerial;
            if (p.UseOwnFat32) return path;
            force = p.MayForceFormat(d.LogicalSectorSize, provisionalIsThere: ours);
            FormatWithWindows(path, d, p, force, () => final = force);
            return path;
        }, isFinal: () => final);
        // A forced Format takes the volume away from whoever had it open, and Windows mounts it again on the next access.
        // The folders and ReadBack come later, by the letter.
        if (force) WaitForFormatted(d, p);
        progress?.Report(1);
        return OnVolume(d, p, path => EnsureLetter(path, OldLetter(d)));
    }

    /// <summary>Each attempt proves the disk by its signature and finds the partition again by disk and position.</summary>
    /// <param name="isFinal">True once a failure must not be tried again, even if the volume path is gone: a forced Format runs once.</param>
    private string OnVolume(DiskInfo d, FormatPlan p, Func<string, string> use, Func<bool>? isFinal = null) =>
        DiskNative.UseVolume(
            () =>
            {
                RequireWritten(d);
                return WaitForVolume(d.Number, p);
            },
            path => isFinal?.Invoke() == true
                || path.Equals(VolumeAt(new(d.Number, p.OffsetBytes, p.PartitionBytes), out _), StringComparison.OrdinalIgnoreCase),
            use);

    public DiskReadBack ReadBack(int diskNumber)
    {
        DiskTable table;
        using (var disk = DiskDevice.OpenDisk(diskNumber, Access.Query)) table = DiskDevice.ReadTable(disk);
        if (_written is { } w && (w.Number != diskNumber || w.LayoutId != table.LayoutId))
            throw new IOException(Texts.WindowsDiskOps_ReadBack);
        if (table.Partitions is not [var part])
            return new(new(table.IsMbr, table.Partitions.Count, 0, false, 0, "", 0, "", ""), table.LayoutId);

        IOException? error = null;
        var found = Retry(VolumeTime, () =>
        {
            if (VolumeAt(new(diskNumber, part.Offset, part.Length), out error) is not { } path) return null;
            return DiskDevice.ReadFileSystem(path, out error) is { } fs ? new Mounted(path, fs.Label, fs.FileSystem, fs.ClusterBytes, fs.Serial) : null;
        }) ?? throw new IOException(Texts.WindowsDiskOps_ReadBack2, error);
        return new(
            new(table.IsMbr, 1, part.MbrType, part.IsActive, part.Offset, found.FileSystem, found.ClusterBytes, found.Label,
                DiskDevice.LetterOf(found.Path) ?? "", part.GptType),
            table.LayoutId);
    }

    private sealed record Mounted(string Path, string Label, string FileSystem, int ClusterBytes, uint Serial);

    // ---- proofs

    /// <summary>
    /// The disk behind this handle is the chosen one, and it is not the disk Windows runs from. A plain
    /// <see cref="IOException"/>: only the caller knows whether something was already written.
    /// </summary>
    private void RequireChosen(SafeFileHandle disk, DiskInfo d, string? layoutId)
    {
        try
        {
            if (DiskDevice.WindowsDisks().Contains(d.Number)) throw new IOException(Texts.WindowsDiskOps_RequireChosen);
            if (DiskNative.WhyDifferent(d, DiskDevice.ReadFacts(disk), layoutId, _allowVirtual) is { } difference)
                throw new IOException(difference);
        }
        catch (IOException e)
        {
            throw new IOException(TextFormat.With(Texts.WindowsDiskOps_RequireChosen2, d.Number, e.Message), e);
        }
    }

    /// <summary>Before any write: a new handle to the physical disk still shows the chosen disk, with its old table.</summary>
    private void RequireChosenIntact(DiskInfo d)
    {
        using var disk = DiskDevice.OpenDisk(d.Number, Access.Read);
        try
        {
            RequireChosen(disk, d, d.LayoutId);
        }
        catch (IOException e)
        {
            throw new DiskUntouchedException(e.Message, e);
        }
    }

    /// <summary>The disk number still means the disk this instance partitioned: it carries our random signature.</summary>
    private void RequireWritten(DiskInfo d)
    {
        if (_written is not { } w || w.Number != d.Number) throw new IOException(Texts.WindowsDiskOps_RequireWritten);
        using var disk = DiskDevice.OpenDisk(d.Number, Access.Read);
        RequireChosen(disk, d, w.LayoutId);
    }

    /// <summary>The volume behind this handle is exactly the partition of the plan, alone.</summary>
    private static void RequirePartition(SafeFileHandle volume, int number, FormatPlan p)
    {
        if (DiskDevice.ReadExtents(volume) is not [var x] || x != new VolumeExtent(number, p.OffsetBytes, p.PartitionBytes))
            throw new IOException(Texts.WindowsDiskOps_RequirePartition);
    }

    /// <summary>Every volume the catalog showed was found on the disk again, so none is left unlocked.</summary>
    private static void RequireListed(DiskInfo d, IEnumerable<string> onDisk)
    {
        var found = onDisk.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var volume in d.Volumes.Where(v => v.AccessPaths.Count > 0 || v.Root is not null))
        {
            var paths = volume.Root is null ? volume.AccessPaths : volume.AccessPaths.Append(volume.Root);
            if (!paths.Any(path => found.Contains(path) || (DiskDevice.VolumeOf(path) is { } real && found.Contains(real))))
                throw new DiskUntouchedException(TextFormat.With(Texts.WindowsDiskOps_RequireListed, volume.Root ?? Texts.WindowsDiskOps_NoLetter, d.Number));
        }
    }

    // ---- steps

    private static SafeFileHandle OpenToLock(string path)
    {
        try
        {
            return DiskDevice.OpenVolume(path, Access.ReadWrite);
        }
        // Access denied here means a process without rights, not a busy volume; only the lock answers that way.
        catch (IOException e) when ((e.HResult & 0xFFFF) != 5 && DiskNative.IsInUse(e))
        {
            throw new VolumeInUseException(Texts.WindowsDiskOps_OpenToLock, e);
        }
    }

    private static void Lock(SafeFileHandle volume, TimeSpan time)
    {
        IOException? error = null;
        if (Retry(time, () => DiskDevice.TryLock(volume, out error) ? volume : null) is not null) return;
        var text = Texts.WindowsDiskOps_text;
        throw error is not null && DiskNative.IsInUse(error)
            ? new VolumeInUseException(text, error) { Programs = DiskDevice.ProgramsUsing(volume) }
            : new IOException(text, error);
    }

    private static string WaitForVolume(int number, FormatPlan p)
    {
        IOException? error = null;
        return Retry(VolumeTime, () => VolumeAt(new(number, p.OffsetBytes, p.PartitionBytes), out error))
            ?? throw new IOException(Texts.WindowsDiskOps_WaitForVolume, error);
    }

    /// <summary>The only volume that is exactly this extent; null while there is none, or while Windows cannot say.</summary>
    private static string? VolumeAt(VolumeExtent wanted, out IOException? error)
    {
        error = null;
        try
        {
            var found = DiskDevice.VolumesOnDisk(wanted.Disk).Where(v => v.Value is [var x] && x == wanted).Select(v => v.Key).ToList();
            return found is [var path] ? path : null;
        }
        catch (IOException e)
        {
            error = e; // volumes come and go right after a new table
            return null;
        }
    }

    /// <summary>
    /// The FAT32 written before the table. Once mounted, the volume is an ordinary one for the other programs. Returns the
    /// serial found.
    /// </summary>
    private static uint WaitForFat32(string path)
    {
        IOException? error = null;
        var found = Retry(VolumeTime, () =>
        {
            // Fails at once when the path is gone, so that the caller looks for the new one.
            using (DiskDevice.OpenVolume(path, Access.Query)) { }
            return DiskDevice.ReadFileSystem(path, out error) is { FileSystem: "FAT32" } fs
                ? new Mounted(path, fs.Label, fs.FileSystem, fs.ClusterBytes, fs.Serial)
                : null;
        });
        // The volume is there and answers, so the cable is not the suspect.
        return found?.Serial
            ?? throw new VolumeInUseException(Texts.WindowsDiskOps_WaitForFat32, error) { Programs = DiskDevice.ProgramsUsing(path) };
    }

    /// <summary>Only looks, with the disk proved each time: a volume that does not answer for a moment is not a failed Format.</summary>
    private void WaitForFormatted(DiskInfo d, FormatPlan p)
    {
        IOException? error = null;
        var found = Retry(VolumeTime, () => DiskNative.FormattedVolume(
            () => RequireWritten(d),
            () => VolumeAt(new(d.Number, p.OffsetBytes, p.PartitionBytes), out error),
            path => DiskDevice.ReadFileSystem(path, out error)?.FileSystem,
            p.Profile.FileSystem));
        if (found is null) throw new IOException(TextFormat.With(Texts.WindowsDiskOps_WaitForFormatted, p.Profile.FileSystem), error);
    }

    /// <param name="noMoreAttempts">Runs right before the call, and before stopping because the provisional FAT32 is gone.</param>
    private void FormatWithWindows(string path, DiskInfo d, FormatPlan p, bool force, Action noMoreAttempts)
    {
        // Windows takes its own lock, so ours cannot be held here: the proofs come right before the call. On removable
        // media the GUID path belongs to the slot and may be the same for another card, so a card swapped in the
        // milliseconds between the proofs and Format would not be noticed. Keeping a query-only handle open during
        // Format was not tried: nobody measured whether it blocks Format or notices a swap. Force makes this gap worse: without
        // it Windows might still refuse a swapped card that is in use. The serial read below leaves only the time from that
        // read to the call. See docs/formatacao.md.
        FormatWithWindows(path, p.Profile.FileSystem, p.ClusterBytes, p.Profile.Label, force, () =>
        {
            RequireWritten(d);
            using (var volume = force ? OrInUse(() => DiskDevice.OpenVolumeUncached(path)) : DiskDevice.OpenVolume(path, Access.Query))
            {
                RequirePartition(volume, d.Number, p);
                if (force && DiskNative.Fat32Serial(OrInUse(() => DiskDevice.ReadAt(volume, 0, 4096))) != _earlySerial)
                {
                    noMoreAttempts();
                    throw new DiskChangedException(Texts.WindowsDiskOps_FormatWithWindows);
                }
            }
            noMoreAttempts();
        }, called: passed => FormatForced = passed);

        T OrInUse<T>(Func<T> access) =>
            DiskNative.ExplainInUse(access, Texts.WindowsDiskOps_FormatWithWindows2, () => DiskDevice.ProgramsUsing(path));
    }

    /// <summary>Quick format by MSFT_Volume.Format. <paramref name="prove"/> runs right before it.</summary>
    /// <param name="clusterBytes">0 only in the test that measures the default of Windows: the size is then not asked.</param>
    /// <param name="force">Only what <see cref="FormatPlan.MayForceFormat"/> allows. On purpose without a default value.</param>
    internal static void FormatWithWindows(string path, string fileSystem, int clusterBytes, string label, bool force, Action prove,
        Action<bool>? called = null)
    {
        using var volume = Retry(VolumeTime, () =>
        {
            // Fails at once when the path is gone, so that the caller looks for the new one.
            using (DiskDevice.OpenVolume(path, Access.Query)) return FindWmiVolume(path);
        }) ?? throw new IOException(Texts.WindowsDiskOps_FormatWithWindows3);
        try
        {
            using var input = volume.GetMethodParameters("Format");
            input["FileSystem"] = fileSystem;
            input["FileSystemLabel"] = label;
            if (clusterBytes > 0) input["AllocationUnitSize"] = (uint)clusterBytes;
            input["Full"] = false;
            input["Force"] = force;

            prove();
            ManagementBaseObject? result;
            try
            {
                result = volume.InvokeMethod("Format", input, new InvokeMethodOptions { Timeout = FormatTime });
            }
            finally
            {
                // After the call, whether it worked or not: nothing may come between the proofs and the call.
                called?.Invoke(force);
            }
            using var output = result;
            if (DiskNative.StorageError(ReturnValue(output), ExtendedMessage(output)) is { } error)
            {
                var text = Texts.WindowsDiskOps_FormatWithWindows4 + error;
                // Not tried again: in the diagnosis the same refusal came back for more than a minute.
                throw DiskNative.IsFormatRefusal(ReturnValue(output))
                    ? new VolumeInUseException(text) { Programs = DiskDevice.ProgramsUsing(path) }
                    : new IOException(text);
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            throw new IOException(Texts.WindowsDiskOps_FormatWithWindows4 + e.Message, e);
        }
    }

    private static uint? ReturnValue(ManagementBaseObject? output) =>
        output?["ReturnValue"] is { } value ? Convert.ToUInt32(value, CultureInfo.InvariantCulture) : null;

    private static string? ExtendedMessage(ManagementBaseObject? output)
    {
        if (output?["ExtendedStatus"] is not { } status) return null;
        using var detail = status as ManagementBaseObject;
        if (detail is null) return Convert.ToString(status, CultureInfo.InvariantCulture);
        return detail.Properties.Cast<PropertyData>().FirstOrDefault(x => x.Name == "Message")?.Value as string;
    }

    private static ManagementObject? FindWmiVolume(string path)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope, "SELECT * FROM MSFT_Volume");
            searcher.Options.Timeout = VolumeTime;
            using var all = searcher.Get();
            var found = new List<ManagementObject>();
            foreach (var item in all.Cast<ManagementObject>())
            {
                if (path.Equals(item["Path"] as string, StringComparison.OrdinalIgnoreCase)) found.Add(item);
                else item.Dispose();
            }
            if (found.Count == 1) return found[0];
            found.ForEach(f => f.Dispose());
            return null;
        }
        catch (Exception e) when (e is ManagementException or COMException)
        {
            return null; // tried again until the time is over
        }
    }

    // ---- drive letter

    private static char? OldLetter(DiskInfo d) =>
        d.Volumes.Select(v => v.Root).FirstOrDefault(r => r is [var c, ':', '\\'] && char.IsAsciiLetter(c)) is { } root ? root[0] : null;

    /// <summary>
    /// Keeps the letter the drive had when it is free; else the one Windows gave; else the first free one. Everything is
    /// addressed by the volume GUID path, so no letter of another drive is ever changed. Side effect: Windows remembers
    /// the letter for this volume on this PC (and, if the program dies between removing one letter and setting the
    /// other, the drive may stay without a letter until one is given in Disk Management).
    /// </summary>
    private static string EnsureLetter(string volume, char? old)
    {
        // Windows usually gives a letter by itself, a moment later.
        var current = Retry(LetterTime, () => DiskDevice.LetterOf(volume));
        if (old is { } wanted && DiskDevice.IsLetterFree(wanted))
        {
            var root = $@"{wanted}:\";
            // A volume has one letter: the present one goes away first, and comes back if the old one is refused.
            if (current is null || (volume.Equals(DiskDevice.VolumeOf(current), StringComparison.OrdinalIgnoreCase) && DiskDevice.TryRemoveLetter(current)))
            {
                if (!DiskDevice.TrySetLetter(root, volume, out _) && current is not null) DiskDevice.TrySetLetter(current, volume, out _);
                current = DiskDevice.LetterOf(volume);
            }
        }

        IOException? error = null;
        for (var letter = 'D'; current is null && letter <= 'Z'; letter++)
            if (DiskDevice.IsLetterFree(letter) && DiskDevice.TrySetLetter($@"{letter}:\", volume, out error))
                current = DiskDevice.LetterOf(volume);

        if (current is null) throw new IOException(Texts.WindowsDiskOps_EnsureLetter, error);
        if (!volume.Equals(DiskDevice.VolumeOf(current), StringComparison.OrdinalIgnoreCase))
            throw new IOException(TextFormat.With(Texts.WindowsDiskOps_EnsureLetter2, current));
        return current;
    }

    // ---- helpers

    private static T? Retry<T>(TimeSpan total, Func<T?> attempt) where T : class
    {
        for (var start = Environment.TickCount64; ; Thread.Sleep(Step))
        {
            if (attempt() is { } result) return result;
            if (Environment.TickCount64 - start >= total.TotalMilliseconds) return null;
        }
    }

    /// <summary>Random and never 0: Windows treats an MBR signature 0 as a disk without one.</summary>
    private static uint NewId()
    {
        while (true)
        {
            var id = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
            if (id != 0) return id;
        }
    }

    private sealed class VolumeLocks(DiskIdentity disk, List<SafeFileHandle> volumes) : IDisposable
    {
        public DiskIdentity Disk { get; } = disk;
        public bool Released { get; private set; }

        public void Dispose()
        {
            Released = true;
            foreach (var volume in volumes) volume.Dispose();
        }
    }
}
