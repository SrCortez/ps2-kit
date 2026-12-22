using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Formatting;

/// <summary>
/// PARTITION_INFORMATION_EX (winioctl.h), only with the MBR side of the union. BOOLEAN is one byte. The GPT side
/// (PARTITION_INFORMATION_GPT: type @32, id @48, attributes @64, name @72) is written and read by position in <see cref="DiskNative"/>.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 144)]
internal struct PartitionInformationEx
{
    [FieldOffset(0)] public int PartitionStyle;
    [FieldOffset(8)] public long StartingOffset;
    [FieldOffset(16)] public long PartitionLength;
    [FieldOffset(24)] public int PartitionNumber;
    [FieldOffset(28)] public byte RewritePartition;
    [FieldOffset(29)] public byte IsServicePartition;
    [FieldOffset(32)] public byte MbrType;
    [FieldOffset(33)] public byte BootIndicator;
    [FieldOffset(34)] public byte RecognizedPartition;
    [FieldOffset(36)] public uint HiddenSectors;
}

/// <summary>DRIVE_LAYOUT_INFORMATION_EX up to the partition list.</summary>
[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct DriveLayoutInformationEx
{
    [FieldOffset(0)] public int PartitionStyle;
    [FieldOffset(4)] public int PartitionCount;
    [FieldOffset(8)] public uint MbrSignature;
    [FieldOffset(8)] public Guid GptDiskId;
}

/// <summary>A used entry of the partition table. <paramref name="MbrType"/> is 0 on a GPT disk.</summary>
/// <param name="GptType">The partition type on a GPT disk; null on an MBR one.</param>
internal sealed record PartitionEntry(int Number, long Offset, long Length, byte MbrType, bool IsActive, Guid? GptType = null);

/// <param name="LayoutId">Written as in <see cref="DiskInfo.LayoutId"/>.</param>
internal sealed record DiskTable(string? LayoutId, bool IsMbr, IReadOnlyList<PartitionEntry> Partitions);

/// <summary>What a disk handle says about itself.</summary>
internal sealed record DiskFacts(int BusType, string? Serial, long Length, DiskTable Table);

internal sealed record VolumeExtent(int Disk, long Offset, long Length);

/// <summary>Byte layouts and decisions of the native disk calls. Pure: opens nothing. The calls are in <see cref="DiskDevice"/>.</summary>
internal static class DiskNative
{
    private const int StyleMbr = 0;
    private const int StyleGpt = 1;
    private const int StyleRaw = 2;
    private static readonly int HeaderSize = Marshal.SizeOf<DriveLayoutInformationEx>();
    private static readonly int EntrySize = Marshal.SizeOf<PartitionInformationEx>();

    /// <summary>GPT "basic data" partition: the type Windows gives a data volume. Not MSR, not EFI, which the PS2 skips.</summary>
    internal static readonly Guid BasicData = new("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7");

    /// <summary>Entries of the GPT array: the usual 128, in sectors 2 to 33 with 512-byte sectors.</summary>
    private const int GptEntries = 128;
    /// <summary>Protective MBR, GPT header and the entry array (34 sectors), and the copy at the end without the MBR (33).</summary>
    private const int GptSectorsAtStart = 34;
    private const int GptSectorsAtEnd = 33;
    private const int GptTypeOffset = 32;

    /// <summary>
    /// STORAGE_DEVICE_DESCRIPTOR: bus type and serial. The serial goes through the same cleaning as the WMI catalog, and
    /// nothing else: on the USB, SATA and NVMe disks measured (02/12/2026) both sources gave the same characters.
    /// </summary>
    public static (int BusType, string? Serial) ParseDescriptor(ReadOnlySpan<byte> data)
    {
        const int header = 36; // up to RawPropertiesLength, included
        if (data.Length < header) throw Unreadable(Texts.DiskNative_ParseDescriptor);
        var offset = BinaryPrimitives.ReadInt32LittleEndian(data[24..]);
        var bus = BinaryPrimitives.ReadInt32LittleEndian(data[28..]);
        if (offset is 0 or -1) return (bus, null); // the disk has no serial
        if (offset < header || offset >= data.Length) throw Unreadable(Texts.DiskNative_ParseDescriptor2);
        var text = data[offset..];
        var end = text.IndexOf((byte)0);
        if (end < 0) throw Unreadable(Texts.DiskNative_ParseDescriptor2);
        return (bus, DiskInfo.Clean(Encoding.Latin1.GetString(text[..end])));
    }

    public static DiskTable ParseTable(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize) throw Unreadable(Texts.DiskNative_ParseTable);
        var head = MemoryMarshal.Read<DriveLayoutInformationEx>(data);
        if (head.PartitionStyle == StyleRaw) return new(null, false, []);
        if (head.PartitionStyle is not (StyleMbr or StyleGpt)) throw Unreadable(Texts.DiskNative_ParseTable);
        if (head.PartitionCount < 0 || (data.Length - HeaderSize) / EntrySize < head.PartitionCount) throw Unreadable(Texts.DiskNative_ParseTable);

        var mbr = head.PartitionStyle == StyleMbr;
        var used = new List<PartitionEntry>();
        for (var i = 0; i < head.PartitionCount; i++)
        {
            var e = MemoryMarshal.Read<PartitionInformationEx>(data[(HeaderSize + i * EntrySize)..]);
            if (mbr ? e.MbrType != 0 || e.PartitionLength != 0 : e.PartitionLength != 0)
                used.Add(new(e.PartitionNumber, e.StartingOffset, e.PartitionLength, mbr ? e.MbrType : (byte)0, mbr && e.BootIndicator != 0,
                    mbr ? null : new Guid(data.Slice(HeaderSize + i * EntrySize + GptTypeOffset, 16))));
        }
        return new(mbr ? MbrId(head.MbrSignature) : GptId(head.GptDiskId), mbr, used);
    }

    public static string MbrId(uint signature) => string.Create(CultureInfo.InvariantCulture, $"MBR:{signature:X8}");

    /// <summary>Written as in <see cref="DiskInfo.LayoutId"/>: <c>GPT:{…}</c>, upper case.</summary>
    public static string GptId(Guid diskId) => "GPT:" + diskId.ToString("B").ToUpperInvariant();

    /// <summary>VOLUME_DISK_EXTENTS.</summary>
    public static List<VolumeExtent> ParseExtents(ReadOnlySpan<byte> data)
    {
        const int header = 8, size = 24;
        if (data.Length < header) throw Unreadable(Texts.DiskNative_ParseExtents);
        var count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count < 0 || (data.Length - header) / size < count) throw Unreadable(Texts.DiskNative_ParseExtents);
        var result = new List<VolumeExtent>();
        for (var i = 0; i < count; i++)
        {
            var e = data[(header + i * size)..];
            result.Add(new(
                BinaryPrimitives.ReadInt32LittleEndian(e),
                BinaryPrimitives.ReadInt64LittleEndian(e[8..]),
                BinaryPrimitives.ReadInt64LittleEndian(e[16..])));
        }
        return result;
    }

    /// <summary>Input of IOCTL_DISK_SET_DRIVE_LAYOUT_EX: one partition, not active, and the other 3 entries erased.</summary>
    public static byte[] BuildMbrLayout(uint signature, FormatPlan p, int sectorSize)
    {
        var b = new byte[HeaderSize + 4 * EntrySize];
        MemoryMarshal.Write(b, new DriveLayoutInformationEx { PartitionStyle = StyleMbr, PartitionCount = 4, MbrSignature = signature });
        MemoryMarshal.Write(b.AsSpan(HeaderSize), new PartitionInformationEx
        {
            PartitionStyle = StyleMbr,
            StartingOffset = p.OffsetBytes,
            PartitionLength = p.PartitionBytes,
            PartitionNumber = 1,
            RewritePartition = 1,
            MbrType = p.Profile.MbrType,
            RecognizedPartition = 1,
            HiddenSectors = checked((uint)(p.OffsetBytes / sectorSize)),
        });
        for (var i = 1; i < 4; i++)
            MemoryMarshal.Write(b.AsSpan(HeaderSize + i * EntrySize), new PartitionInformationEx { PartitionStyle = StyleMbr, RewritePartition = 1 });
        return b;
    }

    /// <summary>CREATE_DISK: style, then a union whose largest side (GPT) has 20 bytes.</summary>
    public static byte[] BuildCreateMbr(uint signature)
    {
        var b = new byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(b, StyleMbr);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), signature);
        return b;
    }

    /// <summary>CREATE_DISK, GPT side: style 1, the disk id @4 and the size of the entry array @20.</summary>
    public static byte[] BuildCreateGpt(Guid diskId)
    {
        if (diskId == Guid.Empty) throw new ArgumentException(Texts.DiskNative_BuildCreateGpt, nameof(diskId));
        var b = new byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(b, StyleGpt);
        diskId.TryWriteBytes(b.AsSpan(4));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(20), GptEntries);
        return b;
    }

    /// <summary>
    /// Input of IOCTL_DISK_SET_DRIVE_LAYOUT_EX for a GPT of exactly one basic data partition, no MSR, no EFI, no
    /// attributes. Same bytes as the preparation of the VHD tests, which Windows accepted. Refuses, before any write, a plan
    /// that does not fit the usable area of this disk, or a sector that is not of 512 bytes (the PS2 reads only those).
    /// </summary>
    public static byte[] BuildGptLayout(Guid diskId, Guid partitionId, FormatPlan p, long diskBytes, int sectorSize)
    {
        if (diskId == Guid.Empty || partitionId == Guid.Empty || diskId == partitionId)
            throw new ArgumentException(Texts.DiskNative_BuildGptLayout);
        if (sectorSize != 512) throw new ArgumentException(Texts.DiskNative_BuildGptLayout2, nameof(sectorSize));
        var firstUsable = (long)GptSectorsAtStart * sectorSize;
        var usable = diskBytes - firstUsable - (long)GptSectorsAtEnd * sectorSize;
        if (usable <= 0 || p.OffsetBytes < firstUsable || p.PartitionBytes <= 0 || p.OffsetBytes % sectorSize != 0
            || p.PartitionBytes % sectorSize != 0 || p.OffsetBytes + p.PartitionBytes > firstUsable + usable)
            throw new ArgumentException(Texts.DiskNative_BuildGptLayout3, nameof(p));

        var b = new byte[HeaderSize + EntrySize];
        BinaryPrimitives.WriteInt32LittleEndian(b, StyleGpt);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 1);
        diskId.TryWriteBytes(b.AsSpan(8));
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(24), firstUsable);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(32), usable);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40), GptEntries);

        var e = b.AsSpan(HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(e, StyleGpt);
        BinaryPrimitives.WriteInt64LittleEndian(e[8..], p.OffsetBytes);
        BinaryPrimitives.WriteInt64LittleEndian(e[16..], p.PartitionBytes);
        BinaryPrimitives.WriteInt32LittleEndian(e[24..], 1);
        e[28] = 1; // RewritePartition
        BasicData.TryWriteBytes(e[GptTypeOffset..]);
        partitionId.TryWriteBytes(e[48..]);
        // Attributes @64 and name @72 stay zero.
        return b;
    }

    /// <summary>
    /// Why the disk behind a handle is not the chosen one; null when everything matches. An internal bus is refused even
    /// if the catalog agrees with it. Two disks without serial match on it, so the other values must tell them apart.
    /// </summary>
    /// <param name="expectedLayoutId">The table id the disk must have now: the chosen one, or the one just written.</param>
    public static string? WhyDifferent(DiskInfo d, DiskFacts facts, string? expectedLayoutId, bool allowVirtual)
    {
        if (facts.BusType is not (7 or 12 or 13) && !(allowVirtual && facts.BusType == 15))
            return TextFormat.With(Texts.DiskNative_WhyDifferent, facts.BusType);
        if (d.BusType != facts.BusType) return TextFormat.With(Texts.DiskNative_WhyDifferent2, facts.BusType, d.BusType);
        if (!string.Equals(DiskInfo.Clean(d.Serial), facts.Serial, StringComparison.Ordinal)) return Texts.DiskNative_WhyDifferent3;
        if (d.SizeBytes <= 0 || d.SizeBytes != facts.Length) return TextFormat.With(Texts.DiskNative_WhyDifferent4, facts.Length, d.SizeBytes);

        // Measured on an empty card reader: the catalog says RAW and the handle says MBR with signature 0 and no partition.
        var blank = expectedLayoutId is null && facts.Table is { LayoutId: "MBR:00000000", Partitions.Count: 0 };
        if (!blank && !string.Equals(expectedLayoutId, facts.Table.LayoutId, StringComparison.Ordinal))
            return TextFormat.With(Texts.DiskNative_WhyDifferent5, facts.Table.LayoutId ?? Texts.DiskNative_EmptyLayout, expectedLayoutId ?? Texts.DiskNative_EmptyLayout);
        return null;
    }

    /// <summary>
    /// After the old table was erased. Removable media without a table may be shown as one partition over the whole disk,
    /// starting at 0; anything else means that Windows still believes in the old table.
    /// </summary>
    public static bool IsTableGone(DiskTable table) => table.Partitions is [] or [{ Offset: 0 }];

    /// <summary>FILE_PROCESS_IDS_USING_FILE_INFORMATION on 64 bits: a 4-byte count, 4 of padding, 8 bytes for each process.</summary>
    public static List<long> ParseProcessIds(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4) throw Unreadable(Texts.DiskNative_ParseProcessIds);
        var count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count < 0 || (count > 0 && (data.Length - 8) / 8 < count)) throw Unreadable(Texts.DiskNative_ParseProcessIds);
        var result = new List<long>();
        for (var i = 0; i < count; i++) result.Add(BinaryPrimitives.ReadInt64LittleEndian(data[(8 + i * 8)..]));
        return result;
    }

    /// <summary>Parts of Windows (and its antivirus): telling the user to close them is useless or harmful.</summary>
    private static readonly HashSet<string> WindowsPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost",
        "MsMpEng", "MsMpEngCP", "MpDefenderCoreService", "NisSrv", "SecurityHealthService", "SearchIndexer", "SearchProtocolHost",
        "SearchFilterHost", "explorer", "dllhost", "WmiPrvSE", "unsecapp", "vds", "vdsldr", "VSSVC", "TrustedInstaller", "TiWorker",
        "spoolsv", "dwm", "sihost", "taskhostw", "RuntimeBroker", "conhost", "fontdrvhost", "audiodg", "WUDFHost", "dasHost",
    };

    /// <summary>
    /// 1 to 3 program names for the user, or nothing. Windows itself is never named. A volume without file system answers with almost every process of the
    /// PC (measured), and that list accuses nobody; one process without a name makes the list incomplete.
    /// </summary>
    public static IReadOnlyList<string> FewPrograms(IEnumerable<long> processIds, long own, Func<long, string?> nameOf)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in processIds.Where(id => id != own))
        {
            var name = new string((nameOf(id) ?? "").Where(c => !char.IsControl(c)).Take(40).ToArray()).Trim();
            if (name.Length == 0) return [];
            if (!WindowsPrograms.Contains(name)) names.Add(name);
            if (names.Count > 3) return [];
        }
        return [.. names];
    }

    /// <summary>
    /// The answer of MSFT_Volume.Format measured while another program held the new volume open (docs/formatacao.md). Its
    /// documented text is "the drive is read only", but the disk and the volume were not.
    /// </summary>
    public static bool IsFormatRefusal(uint? returnValue) => returnValue == 43006;

    /// <summary>
    /// What went wrong in a storage management method, or null. These methods report failure in their return values
    /// instead of throwing. Any text in ExtendedStatus counts as a failure, whatever the code says.
    /// </summary>
    public static string? StorageError(uint? returnValue, string? extendedMessage) =>
        returnValue == 0 && string.IsNullOrWhiteSpace(extendedMessage)
            ? null
            : TextFormat.With(Texts.DiskNative_StorageError, returnValue?.ToString(CultureInfo.InvariantCulture) ?? Texts.DiskNative_NoCode, extendedMessage).TrimEnd();

    /// <summary>
    /// The errors that mean another program holds the volume: access denied (the usual answer of FSCTL_LOCK_VOLUME),
    /// sharing violation, lock violation and busy.
    /// </summary>
    public static bool IsInUse(IOException e) => (e.HResult & 0xFFFF) is 5 or 32 or 33 or 170;

    /// <summary>
    /// Runs <paramref name="use"/> on the volume that <paramref name="find"/> returns, up to 3 times, but only when the
    /// failure comes with the volume no longer answering by that path: right after a new table Windows may replace it.
    /// <paramref name="find"/> must prove the disk every time.
    /// </summary>
    public static T UseVolume<T>(Func<string> find, Func<string, bool> isStillThere, Func<string, T> use)
    {
        IOException? previous = null;
        for (var attempt = 1; ; attempt++)
        {
            string path;
            try
            {
                path = find();
            }
            catch (IOException e) when (previous is not null)
            {
                throw new IOException(e.Message, previous);
            }
            try
            {
                return use(path);
            }
            catch (IOException e) when (attempt < 3 && !isStillThere(path))
            {
                previous = e;
            }
        }
    }

    /// <summary>Serial in the first sector of a FAT32 volume; null when it is not one.</summary>
    public static uint? Fat32Serial(ReadOnlySpan<byte> start) =>
        start.Length >= 512 && start[66] == 0x29 && start.Slice(82, 8).SequenceEqual("FAT32   "u8) && start[510] == 0x55 && start[511] == 0xAA
            ? BinaryPrimitives.ReadUInt32LittleEndian(start[67..])
            : null;

    /// <summary>
    /// One look for the volume Windows just formatted: null means "look again", also when a question fails for a moment,
    /// because a forced Format may have dismounted the volume. A failed <paramref name="prove"/> is never tolerated.
    /// </summary>
    public static string? FormattedVolume(Action prove, Func<string?> find, Func<string, string?> fileSystemOf, string wanted)
    {
        prove();
        try
        {
            return find() is { } path && fileSystemOf(path) == wanted ? path : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Runs one access to a volume; a refusal that means "in use" comes out as <see cref="VolumeInUseException"/>, with who
    /// uses it. Only for the access itself: a proof that fails inside it must not look like a busy volume.
    /// </summary>
    public static T ExplainInUse<T>(Func<T> access, string text, Func<IReadOnlyList<string>> programs)
    {
        try
        {
            return access();
        }
        catch (IOException e) when (e is not DiskChangedException && IsInUse(e))
        {
            throw new VolumeInUseException(text, e) { Programs = programs() };
        }
    }

    private static IOException Unreadable(string what) => new(TextFormat.With(Texts.DiskNative_Unreadable, what));
}
