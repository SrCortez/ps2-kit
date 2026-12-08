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
// This file is a C# translation, with changes, of the FAT32 size arithmetic of f_mkfs (ff.c). See docs/formato-fat32.md.

namespace PS2Kit.Core.Formatting;

/// <summary>
/// Where everything goes in a FAT32 volume with 512-byte sectors and 2 FATs. Same numbers as f_mkfs with
/// FM_FAT32, n_fat = 2 and align = cluster, for a partition whose first sector is a multiple of the cluster.
/// </summary>
public sealed record Fat32Layout(uint TotalSectors, byte SectorsPerCluster, ushort ReservedSectors, uint FatSectors, uint ClusterCount)
{
    internal const int SectorSize = 512;
    internal const int FatCount = 2;
    private const int BaseReserved = 32;            // sz_rsv
    private const long MaxFat16 = 0xFFF5;           // MAX_FAT16
    private const long MaxFat32 = 0x0FFFFFF5;       // MAX_FAT32
    private const long MinFat12 = 32;               // MIN_FAT12
    private const long MaxFatSectors = 0x200000;    // mount_volume refuses a FAT of this size or more

    public static Fat32Layout Compute(long partitionBytes, int clusterBytes)
    {
        if (partitionBytes <= 0 || partitionBytes % SectorSize != 0)
            throw new NotSupportedException(
                "O tamanho informado para a partição FAT32 não é válido. Desconecte o disco, conecte de novo e tente outra vez.");
        if (partitionBytes / SectorSize > uint.MaxValue)
            throw new NotSupportedException(
                "Esta partição é grande demais para o FAT32 (limite de 2 TB). Use um disco de até 2 TB, ou escolha exFAT.");
        if (clusterBytes < SectorSize || clusterBytes > 128 * SectorSize || (clusterBytes & (clusterBytes - 1)) != 0)
            throw new NotSupportedException(
                "O tamanho de cluster pedido não existe no FAT32. Escolha um perfil de formatação da lista.");

        checked
        {
            var total = partitionBytes / SectorSize;                                            // sz_vol
            long perCluster = clusterBytes / SectorSize;                                        // pau
            var clusters = total / perCluster;                                                  // n_clst, first estimate
            if (clusters <= MaxFat16) throw TooSmall();
            if (clusters > MaxFat32) throw ClusterTooSmall();
            var fat = (clusters * 4 + 8 + SectorSize - 1) / SectorSize;                         // sz_fat

            // Align the data area to the cluster by growing the reserved area ("FAT32: Move FAT").
            var data = BaseReserved + fat * FatCount;
            var padding = (data + perCluster - 1) / perCluster * perCluster - data;
            var reserved = BaseReserved + padding;
            data += padding;

            if (total < data + perCluster * MinFat12) throw TooSmall();
            clusters = (total - data) / perCluster;
            if (clusters <= MaxFat16) throw TooSmall();
            if (fat >= MaxFatSectors) throw ClusterTooSmall();

            return new((uint)total, (byte)perCluster, (ushort)reserved, (uint)fat, (uint)clusters);
        }
    }

    private static NotSupportedException TooSmall() => new(
        "Esta partição é pequena demais para o FAT32 com este tamanho de cluster. Use um disco maior, um cluster menor, ou escolha exFAT.");

    private static NotSupportedException ClusterTooSmall() => new(
        "Esta partição é grande demais para o FAT32 com este tamanho de cluster. Use um cluster maior, ou escolha exFAT.");
}
