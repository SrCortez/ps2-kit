/*----------------------------------------------------------------------------/
/  FatFs - Generic FAT Filesystem Module  R0.16 w/patch 2                     /
/-----------------------------------------------------------------------------/
/
/ Copyright (C) 2025, ChaN, all right reserved.
/
/ FatFs module is an open source software. Redistribution and use of FatFs in
/ source and binary forms, with or without modification, are permitted provided
/ that the following condition is met:
/
/ 1. Redistributions of source code must retain the above copyright notice,
/    this condition and the following disclaimer.
/
/ This software is provided by the copyright holder and contributors "AS IS"
/ and any warranties related to this software are DISCLAIMED.
/ The copyright owner or contributors be NOT LIABLE for any damages caused
/ by use of this software.
/
/----------------------------------------------------------------------------*/
// This file is a C# translation, with changes, of the FAT32 part of f_mkfs and f_setlabel (ff.c). See docs/formato-fat32.md.

using System.Buffers.Binary;

namespace PS2Kit.Core.Formatting;

/// <summary>
/// Writes an empty FAT32 volume. The final bytes are those of FatFs (f_mkfs + f_setlabel over zeros); the order is
/// ours: the boot sector is destroyed first and written last, so an interrupted run never looks like a good volume.
/// </summary>
public static class Fat32Writer
{
    private const int Sector = Fat32Layout.SectorSize;
    private const int FsInfo = 1;
    private const int BackupBoot = 6;
    private const int ChunkSectors = 2048; // 1 MiB
    private const int FlushSectors = 32 * ChunkSectors;

    /// <summary>
    /// <paramref name="volume"/> starts at the first sector of the partition. Every write starts at a multiple of 512
    /// and has a multiple of 512 bytes, as a raw volume asks. A handle opened with FILE_FLAG_NO_BUFFERING also needs
    /// the MEMORY aligned to the sector, which a managed array does not promise: do not use that flag without copying
    /// to an aligned buffer. A FileStream must have bufferSize 0; any other Stream must reach the device in Flush().
    /// <para>Refused arguments or a token already cancelled on entry: nothing is written. From the first write on,
    /// cancellation or error leaves sector 0 zeroed: the old file system is gone and the drive must be formatted again.
    /// If the device itself refuses writes, nothing can be promised.</para>
    /// </summary>
    public static void Write(
        Stream volume, Fat32Layout l, string label, uint serial, uint hiddenSectors, IProgress<double>? p, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(label);
        Check(l, hiddenSectors);
        var labelEntry = LabelEntry(label);
        var boot = BootSector(l, serial, hiddenSectors);
        var info = InfoSector(l);

        long fat1 = l.ReservedSectors, fat2 = fat1 + l.FatSectors;
        var root = fat2 + l.FatSectors;
        var end = root + l.SectorsPerCluster;
        var zeros = new byte[ChunkSectors * Sector];

        // 1. The old volume stops existing. Last chance to leave the drive as it was.
        ct.ThrowIfCancellationRequested();
        Put(volume, 0, zeros.AsSpan(0, Sector));
        Put(volume, BackupBoot, zeros.AsSpan(0, Sector));
        Flush(volume);

        // 2. The rest of the reserved area, both FATs and the root directory, in chunks that end on 1 MiB borders.
        // Flushed every 32 MiB: otherwise the progress would show the Windows cache and a cancel would wait for all of it.
        for (long lba = 1; lba < end;)
        {
            ct.ThrowIfCancellationRequested();
            var n = (int)Math.Min(ChunkSectors - lba % ChunkSectors, end - lba);
            Put(volume, lba, zeros.AsSpan(0, n * Sector));
            lba += n;
            if (lba % FlushSectors == 0) Flush(volume);
            p?.Report(0.99 * lba / end);
        }

        // 3. The structures.
        ct.ThrowIfCancellationRequested();
        var head = FatHead();
        Put(volume, fat1, head);
        Put(volume, fat2, head);
        Put(volume, BackupBoot + FsInfo, info);
        Put(volume, FsInfo, info);
        if (labelEntry is not null) Put(volume, root, labelEntry);
        Put(volume, BackupBoot, boot);
        Flush(volume);

        // 4. Only now does the volume exist. From here on it is not cancellable.
        ct.ThrowIfCancellationRequested();
        try
        {
            Put(volume, 0, boot);
            Flush(volume);
        }
        catch
        {
            // The boot sector may have reached the drive: take it back if the drive still answers.
            try
            {
                Put(volume, 0, zeros.AsSpan(0, Sector));
                Flush(volume);
            }
            catch (Exception)
            {
                // The first error is the one that matters.
            }
            throw;
        }
        p?.Report(1);
    }

    /// <summary>The refusals of <see cref="Write"/>, for a caller that erases something else before it.</summary>
    internal static void RequireValid(Fat32Layout l, string label, uint hiddenSectors)
    {
        Check(l, hiddenSectors);
        LabelEntry(label);
    }

    // The messages below are shown to the user: no paramName, or .NET would add an English "(Parameter ...)".
    private static void Check(Fat32Layout l, uint hiddenSectors)
    {
        Fat32Layout? expected = null;
        try
        {
            expected = Fat32Layout.Compute((long)l.TotalSectors * Sector, l.SectorsPerCluster * Sector);
        }
        catch (NotSupportedException)
        {
            // Falls into the refusal below.
        }
        if (l != expected)
            throw new ArgumentException("As medidas do FAT32 não batem com o tamanho da partição. Nada foi gravado.");
        // With another alignment FatFs would choose another layout; and MBR sector numbers have 32 bits.
        if (hiddenSectors % l.SectorsPerCluster != 0 || (long)hiddenSectors + l.TotalSectors > uint.MaxValue)
            throw new ArgumentException("O início da partição não serve para este FAT32. Nada foi gravado.");
    }

    /// <summary>First sector of the root directory, or null when the label is blank (FatFs creates no entry then).</summary>
    private static byte[]? LabelEntry(string label)
    {
        if (label.Length > 11 || label.Any(c => c is not (>= 'A' and <= 'Z' or >= '0' and <= '9' or ' ' or '_')))
            throw new ArgumentException(
                "O nome do pendrive só pode ter letras maiúsculas sem acento, números, espaço e _, com até 11 caracteres. Nada foi gravado.");
        if (label.Trim(' ').Length == 0) return null;

        var s = new byte[Sector];
        s.AsSpan(0, 11).Fill((byte)' ');
        for (var i = 0; i < label.Length; i++) s[i] = (byte)label[i];
        s[11] = 0x08; // DIR_Attr = AM_VOL
        return s;
    }

    private static byte[] BootSector(Fat32Layout l, uint serial, uint hiddenSectors)
    {
        var b = new byte[Sector];
        ((ReadOnlySpan<byte>)[0xEB, 0xFE, 0x90]).CopyTo(b);     // BS_JmpBoot
        "MSDOS5.0"u8.CopyTo(b.AsSpan(3));                       // BS_OEMName
        Put16(b, 11, Sector);                                   // BPB_BytsPerSec
        b[13] = l.SectorsPerCluster;                            // BPB_SecPerClus
        Put16(b, 14, l.ReservedSectors);                        // BPB_RsvdSecCnt
        b[16] = Fat32Layout.FatCount;                           // BPB_NumFATs
        b[21] = 0xF8;                                           // BPB_Media
        Put16(b, 24, 63);                                       // BPB_SecPerTrk
        Put16(b, 26, 255);                                      // BPB_NumHeads
        Put32(b, 28, hiddenSectors);                            // BPB_HiddSec
        Put32(b, 32, l.TotalSectors);                           // BPB_TotSec32 (a FAT32 always has more than 65535 sectors)
        Put32(b, 36, l.FatSectors);                             // BPB_FATSz32
        Put32(b, 44, 2);                                        // BPB_RootClus32
        Put16(b, 48, FsInfo);                                   // BPB_FSInfo32
        Put16(b, 50, BackupBoot);                               // BPB_BkBootSec32
        b[64] = 0x80;                                           // BS_DrvNum32
        b[66] = 0x29;                                           // BS_BootSig32
        Put32(b, 67, serial);                                   // BS_VolID32
        "NO NAME    FAT32   "u8.CopyTo(b.AsSpan(71));           // BS_VolLab32 + BS_FilSysType32: f_setlabel does not change it
        Put16(b, 510, 0xAA55);                                  // BS_55AA
        return b;
    }

    private static byte[] InfoSector(Fat32Layout l)
    {
        var b = new byte[Sector];
        Put32(b, 0, 0x41615252);            // FSI_LeadSig
        Put32(b, 484, 0x61417272);          // FSI_StrucSig
        Put32(b, 488, l.ClusterCount - 1);  // FSI_Free_Count: the root directory uses one
        Put32(b, 492, 2);                   // FSI_Nxt_Free
        Put16(b, 510, 0xAA55);
        return b;
    }

    private static byte[] FatHead()
    {
        var b = new byte[Sector];
        Put32(b, 0, 0xFFFFFFF8);
        Put32(b, 4, 0xFFFFFFFF);
        Put32(b, 8, 0x0FFFFFFF); // root directory at cluster 2, one cluster long
        return b;
    }

    private static void Put(Stream volume, long sector, ReadOnlySpan<byte> data)
    {
        volume.Position = sector * Sector;
        volume.Write(data);
    }

    /// <summary>FileStream.Flush() alone stops at the Windows cache.</summary>
    private static void Flush(Stream volume)
    {
        if (volume is FileStream file) file.Flush(true);
        else volume.Flush();
    }

    private static void Put16(byte[] b, int at, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), v);
    private static void Put32(byte[] b, int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
}
