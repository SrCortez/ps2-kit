using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using PS2Kit.Core.Capacity;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;
using Xunit.Abstractions;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>The whole sequence, for real, inside VHDs that each test creates. Skipped unless <see cref="VhdFactAttribute"/> allows.</summary>
[SupportedOSPlatform("windows")]
public sealed class VhdFormatTests(ITestOutputHelper output)
{
    private const long MiB = 1_048_576;
    private const long GiB = 1024 * MiB;
    private const string TestFile = "copia.bin";

    [VhdFact] public void Ps2_exfat_8_gib() => OnVhd(8 * GiB, v => FormatAndCheck(v, ProfileId.Ps2ExFat, ownFat32: false));

    [VhdFact] public void Ps2_fat32_8_gib() => OnVhd(8 * GiB, v => FormatAndCheck(v, ProfileId.Ps2Fat32, ownFat32: true));

    [VhdFact] public void Ps3_fat32_8_gib() => OnVhd(8 * GiB, v => FormatAndCheck(v, ProfileId.Ps3Fat32, ownFat32: true));

    [VhdFact] public void Ps2_fat32_64_gib_with_our_writer() => OnVhd(64 * GiB, v => FormatAndCheck(v, ProfileId.Ps2Fat32, ownFat32: true));

    [VhdFact] public void Ps3_fat32_64_gib_with_our_writer() => OnVhd(64 * GiB, v => FormatAndCheck(v, ProfileId.Ps3Fat32, ownFat32: true));

    [VhdFact]
    public void Fat32_with_a_partition_of_exactly_32_gib() => OnVhd(32 * GiB + 2 * MiB, v =>
    {
        Assert.Equal(32 * GiB, Plan(v.RequireMine(), ProfileId.Ps2Fat32).PartitionBytes);
        FormatAndCheck(v, ProfileId.Ps2Fat32, ownFat32: true);
    });

    [VhdFact]
    public void Disk_that_had_gpt_and_ntfs_at_the_same_offset_by_windows() => OnVhd(8 * GiB, v =>
    {
        PrepareGptWithNtfs(v);
        FormatAndCheck(v, ProfileId.Ps2ExFat, ownFat32: false);
    });

    [VhdFact]
    public void Disk_that_had_gpt_and_ntfs_at_the_same_offset_by_our_writer() => OnVhd(64 * GiB, v =>
    {
        PrepareGptWithNtfs(v);
        FormatAndCheck(v, ProfileId.Ps2Fat32, ownFat32: true);
    });

    [VhdFact]
    public void Same_profile_twice_in_a_row_by_windows() => OnVhd(8 * GiB, v =>
    {
        FormatAndCheck(v, ProfileId.Ps2ExFat, ownFat32: false);
        FormatAndCheck(v, ProfileId.Ps2ExFat, ownFat32: false);
    });

    [VhdFact]
    public void Same_profile_twice_in_a_row_by_our_writer() => OnVhd(64 * GiB, v =>
    {
        FormatAndCheck(v, ProfileId.Ps2Fat32, ownFat32: true);
        FormatAndCheck(v, ProfileId.Ps2Fat32, ownFat32: true);
    });

    [VhdFact]
    public void Ten_times_in_a_row_exfat_8_gib() => OnVhd(8 * GiB, v => Repeat(v, ProfileId.Ps2ExFat, ownFat32: false));

    [VhdFact]
    public void Ten_times_in_a_row_fat32_64_gib() => OnVhd(64 * GiB, v => Repeat(v, ProfileId.Ps2Fat32, ownFat32: true));

    /// <summary>
    /// The failure measured in 02/12/2026 was intermittent: the first over GPT with NTFS, the others over the last result.
    /// Ten formattings must succeed; <see cref="RefusalRounds"/> says which refusals are only counted.
    /// </summary>
    private void Repeat(TestVhd vhd, ProfileId id, bool ownFat32)
    {
        const int rounds = 10;
        PrepareGptWithNtfs(vhd);
        var extent = new VolumeExtent(vhd.Number, MiB, Plan(vhd.RequireMine(), id).PartitionBytes);
        var ntfs = VolumeAt(extent) ?? throw new IOException("The NTFS of the preparation is gone.");
        vhd.RequireMine();
        WriteTestFile(ntfs + TestFile);
        RefusalRounds.Run(rounds, maxRefusals: 5, Attempt, Remember, output.WriteLine, pause: () => Thread.Sleep(TimeSpan.FromSeconds(5)));

        Func<IReadOnlyList<string>> Remember()
        {
            var before = Snapshot(vhd, extent);
            return () =>
            {
                var now = Snapshot(vhd, extent);
                return [.. before.Keys.Where(k => before[k] != now[k])];
            };
        }

        void Attempt(int round)
        {
            try
            {
                FormatAndCheck(vhd, id, ownFat32, checkDisk: round == rounds);
            }
            catch (Exception e) when (!RefusalRounds.IsRefusalAtLock(e))
            {
                // No more than 3 names ever come out of this question.
                IReadOnlyList<string> programs = [];
                try
                {
                    if (VolumeAt(extent) is { } volume) programs = DiskDevice.ProgramsUsing(volume);
                }
                catch (Exception)
                {
                    // The failure of the round is the one to show.
                }
                var what = e is DiskFormatException f ? f.Failure.What + " " + f.Failure.Details : e.Message;
                throw new InvalidOperationException(
                    $"Rodada {round} de {rounds} falhou. Programas com o volume aberto: {(programs.Count == 0 ? "não informado" : string.Join(", ", programs))}. {what}", e);
            }
        }
    }

    /// <summary>
    /// What a refusal must leave as it was: the table, the first and the last MiB of the disk (where the erasing starts), the
    /// file system and a file, all read from the device. Only reads. Sectors inside the volume are not compared raw, because
    /// Windows itself may change them while the volume is mounted.
    /// </summary>
    private static Dictionary<string, string> Snapshot(TestVhd vhd, VolumeExtent extent)
    {
        for (var start = Stopwatch.StartNew(); ; Thread.Sleep(500))
        {
            try
            {
                var volume = VolumeAt(extent) ?? throw new IOException("The volume of the VHD is not there.");
                var fs = DiskDevice.ReadFileSystem(volume, out var error) ?? throw new IOException("The volume of the VHD is not mounted.", error);
                var result = new Dictionary<string, string> { ["sistema de arquivos"] = fs.ToString() };
                using (var file = new UncachedReadStream(volume + TestFile)) result["arquivo de teste"] = Hash(SHA256.HashData(file));
                vhd.RequireMine();
                using var disk = DiskDevice.OpenDisk(vhd.Number, DiskDevice.Access.Read);
                var table = DiskDevice.ReadTable(disk);
                result["tabela de partições"] = table.LayoutId + " " + string.Join("; ", table.Partitions);
                result["primeiro MiB"] = Hash(SHA256.HashData(DiskDevice.ReadAt(disk, 0, (int)MiB)));
                result["último MiB"] = Hash(SHA256.HashData(DiskDevice.ReadAt(disk, vhd.Size - MiB, (int)MiB)));
                return result;
            }
            // Right after a refusal the volume may still be coming back.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && start.Elapsed < TimeSpan.FromSeconds(30))
            {
            }
        }

        static string Hash(byte[] hash) => Convert.ToHexString(hash);
    }

    private static byte[] WriteTestFile(string path)
    {
        var data = RandomNumberGenerator.GetBytes((int)(5 * MiB));
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        file.Write(data);
        file.Flush(flushToDisk: true);
        return data;
    }

    [VhdFact]
    public void Open_file_is_refused_and_stays_readable() => OnVhd(8 * GiB, v =>
    {
        var root = FormatAndCheck(v, ProfileId.Ps2ExFat, ownFat32: false);
        var before = v.WaitFor(d => d.VolumesComplete && d.Volumes.Count == 1);
        var data = RandomNumberGenerator.GetBytes((int)MiB);
        var path = Path.Combine(root, "aberto.bin");
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            file.Write(data);
            file.Flush(flushToDisk: true);

            var e = Assert.Throws<DiskFormatException>(() => Format(v, before, ProfileId.Ps2Fat32));
            output.WriteLine(e.Failure.ToString());
            Assert.Contains("em uso", e.Failure.What);
            Assert.Contains("Nada foi apagado", e.Failure.Safe);

            var back = new byte[data.Length];
            file.Position = 0;
            file.ReadExactly(back);
            Assert.Equal(data, back);
        }
        Assert.Equal(data, File.ReadAllBytes(path));
        Assert.Equal(before.LayoutId, v.RequireMine().LayoutId);
        CheckDisk(root);
    });

    // ---- helpers

    private void OnVhd(long size, Action<TestVhd> test)
    {
        var vhd = new TestVhd(size);
        try
        {
            vhd.Attach();
            output.WriteLine($"VHD de {size} bytes no disco {vhd.Number}");
            test(vhd);
        }
        finally
        {
            try
            {
                if (File.Exists(vhd.Log.FilePath)) output.WriteLine(File.ReadAllText(vhd.Log.FilePath));
            }
            catch (Exception e)
            {
                output.WriteLine("Não consegui ler o log: " + e.Message); // the result of the test is what counts
            }
            finally
            {
                vhd.Dispose();
            }
            output.WriteLine(vhd.Leftover ?? "Limpeza: VHD desanexado e pasta removida.");
        }
        Assert.Null(vhd.Leftover);
    }

    private static FormatPlan Plan(DiskInfo d, ProfileId id) => FormatPlan.Create(d, FormatProfile.All.Single(p => p.Id == id));

    private static DiskReadBack Format(TestVhd vhd, DiskInfo disk, ProfileId profile)
    {
        var ops = new GuardedOps(vhd);
        var result = new DiskFormatter(new WmiDiskCatalog(), ops, ProtectedPaths.Current(), vhd.Log, allowVirtual: true)
            .Run(disk.Identity, profile, null, CancellationToken.None);
        // Our own FAT32 never calls the Windows Format; the final exFAT on 512-byte sectors must have been forced.
        bool? expected = Plan(disk, profile).UseOwnFat32 ? null : disk.LogicalSectorSize == 512;
        Assert.Equal(expected, ops.FormatForced);
        return result;
    }

    private string FormatAndCheck(TestVhd vhd, ProfileId id, bool ownFat32, bool checkDisk = true)
    {
        var disk = vhd.WaitFor(d => d.VolumesComplete);
        var plan = Plan(disk, id);
        Assert.Equal(ownFat32, plan.UseOwnFat32);

        var clock = Stopwatch.StartNew();
        var result = Format(vhd, disk, id);
        var root = result.Layout.Root;
        output.WriteLine($"{id}: {root} em {clock.Elapsed.TotalSeconds:0.0} s");

        var now = new WindowsDiskOps(allowVirtual: true).ReadBack(vhd.Number);
        output.WriteLine(now.ToString());
        Assert.Equal(new(true, 1, plan.Profile.MbrType, false, MiB, plan.Profile.FileSystem, plan.ClusterBytes, plan.Profile.Label, root), now.Layout);
        Assert.Equal(now.Layout, result.Layout);

        // The id the counterfeit test will demand: a new one, and the same that the catalog, another source, shows.
        Assert.Matches(@"^MBR:[0-9A-F]{8}\z", result.LayoutId);
        Assert.NotEqual(disk.LayoutId, result.LayoutId);
        Assert.Equal(now.LayoutId, result.LayoutId);
        Assert.Equal(result.LayoutId, vhd.WaitFor(d => d.VolumesComplete && d.LayoutId != disk.LayoutId).LayoutId);
        Assert.Equal(plan.Profile.Label, new DriveInfo(root).VolumeLabel);
        Assert.All(plan.Profile.Folders, f => Assert.True(Directory.Exists(Path.Combine(root, f))));

        var path = Path.Combine(root, TestFile);
        var data = WriteTestFile(path);
        using (var file = new UncachedReadStream(path)) Assert.Equal(SHA256.HashData(data), SHA256.HashData(file));
        if (checkDisk) CheckDisk(root);
        return root;
    }

    /// <summary>
    /// Without /F: it only reads. On a volume in use it may complain of what Windows or the antivirus is writing at that
    /// moment, so it is repeated; a real defect stays there, and fails all three times.
    /// </summary>
    private void CheckDisk(string root)
    {
        for (var attempt = 1; ; attempt++)
        {
            var code = RunCheckDisk(root);
            if (code == 0) return;
            if (attempt == 3) Assert.Fail($"O chkdsk terminou com o código {code} nas 3 tentativas.");
            Thread.Sleep(TimeSpan.FromSeconds(5));
        }
    }

    private int RunCheckDisk(string root)
    {
        Assert.Matches(@"^[D-Z]:\\$", root);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "chkdsk.exe"), root[..2])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
        };
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var reading = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill();
            Assert.Fail("O chkdsk não terminou em 5 minutos.");
        }
        output.WriteLine(reading.GetAwaiter().GetResult());
        output.WriteLine($"chkdsk {root[..2]}: código {process.ExitCode}");
        return process.ExitCode;
    }

    /// <summary>Leaves the VHD with a GPT and an NTFS volume exactly where the new partition will be.</summary>
    private static void PrepareGptWithNtfs(TestVhd vhd)
    {
        var disk = vhd.RequireMine();
        var extent = new VolumeExtent(vhd.Number, MiB, Plan(disk, ProfileId.Ps2ExFat).PartitionBytes);
        var id = Guid.NewGuid();

        var create = new byte[24]; // CREATE_DISK, GPT side
        create[0] = 1;
        id.TryWriteBytes(create.AsSpan(4));
        BinaryPrimitives.WriteInt32LittleEndian(create.AsSpan(20), 128);

        const long firstUsable = 34 * 512;
        var layout = new byte[48 + 144];
        layout[0] = 1; // GPT
        layout[4] = 1; // one partition
        id.TryWriteBytes(layout.AsSpan(8));
        BinaryPrimitives.WriteInt64LittleEndian(layout.AsSpan(24), firstUsable);
        BinaryPrimitives.WriteInt64LittleEndian(layout.AsSpan(32), vhd.Size - firstUsable - 33 * 512);
        BinaryPrimitives.WriteInt32LittleEndian(layout.AsSpan(40), 128);
        var entry = layout.AsSpan(48);
        entry[0] = 1;
        BinaryPrimitives.WriteInt64LittleEndian(entry[8..], extent.Offset);
        BinaryPrimitives.WriteInt64LittleEndian(entry[16..], extent.Length);
        entry[24] = 1;
        entry[28] = 1; // RewritePartition
        new Guid("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7").TryWriteBytes(entry[32..]); // basic data
        Guid.NewGuid().TryWriteBytes(entry[48..]);

        using (var handle = DiskDevice.OpenDisk(vhd.Number, DiskDevice.Access.ReadWrite))
        {
            vhd.RequireMine();
            var facts = DiskDevice.ReadFacts(handle);
            Assert.Null(DiskNative.WhyDifferent(disk, facts, disk.LayoutId, allowVirtual: true));
            Assert.Equal(15, facts.BusType);
            // As in the product: no volume without file system is shown, or another program may hold it and the NTFS below fails.
            using (var partition = new PartitionStream(
                extent.Offset, extent.Length, (at, data) => DiskDevice.WriteAt(handle, at, data), () => DiskDevice.Flush(handle)))
            {
                Fat32Writer.Write(partition, Fat32Layout.Compute(512 * MiB, 4096), "PREPARO", 1, 2048, null, CancellationToken.None);
            }
            DiskDevice.CreateDisk(handle, create);
            DiskDevice.SetLayout(handle, layout);
            DiskDevice.UpdateProperties(handle);
        }

        // As in the real formatting: Windows may replace the volume right after a new table.
        DiskNative.UseVolume(
            () =>
            {
                vhd.RequireMine();
                for (var i = 0; i < 60; i++)
                {
                    if (VolumeAt(extent) is { } found) return found;
                    Thread.Sleep(500);
                }
                throw new IOException("Windows did not show the NTFS partition of the VHD.");
            },
            path => path.Equals(VolumeAt(extent), StringComparison.OrdinalIgnoreCase),
            path =>
            {
                for (var i = 0; i < 120 && DiskDevice.ReadFileSystem(path, out _)?.FileSystem != "FAT32"; i++) Thread.Sleep(250);
                if (DiskDevice.ReadFileSystem(path, out var error)?.FileSystem != "FAT32") throw new IOException("Windows did not mount the FAT32 of the preparation.", error);
                WindowsDiskOps.FormatWithWindows(path, "NTFS", 4096, "VELHO", force: false, () =>
                {
                    vhd.RequireMine();
                    using var volume = DiskDevice.OpenVolume(path, DiskDevice.Access.Query);
                    Assert.Equal([extent], DiskDevice.ReadExtents(volume));
                });
                return path;
            });
        vhd.WaitFor(d => d.LayoutId == "GPT:" + id.ToString("B").ToUpperInvariant() && d.VolumesComplete && d.Volumes.Any(v => v.FileSystem == "NTFS"));
    }

    /// <summary>The only volume that is exactly this extent; null while there is none, or while Windows cannot say.</summary>
    private static string? VolumeAt(VolumeExtent extent)
    {
        try
        {
            return DiskDevice.VolumesOnDisk(extent.Disk).Where(v => v.Value is [var x] && x == extent).Select(v => v.Key).ToList() is [var only] ? only : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Proves the target is the VHD of the test before each call, besides what the real operations prove.</summary>
    private sealed class GuardedOps(TestVhd vhd) : IDiskOps
    {
        private readonly WindowsDiskOps _real = new(allowVirtual: true);

        public bool? FormatForced => _real.FormatForced;

        private void Guard(int number)
        {
            if (number != vhd.Number) throw new InvalidOperationException($"Disk {number} is not the VHD of this test.");
            vhd.RequireMine();
        }

        public IDisposable LockVolumes(DiskInfo d)
        {
            Guard(d.Number);
            return _real.LockVolumes(d);
        }

        public void WriteSingleMbrPartition(DiskInfo d, FormatPlan p, IProgress<double>? progress)
        {
            Guard(d.Number);
            _real.WriteSingleMbrPartition(d, p, progress);
        }

        public string FormatVolume(DiskInfo d, FormatPlan p, IProgress<double>? progress, CancellationToken ct)
        {
            Guard(d.Number);
            return _real.FormatVolume(d, p, progress, ct);
        }

        public DiskReadBack ReadBack(int diskNumber)
        {
            Guard(diskNumber);
            return _real.ReadBack(diskNumber);
        }
    }
}
