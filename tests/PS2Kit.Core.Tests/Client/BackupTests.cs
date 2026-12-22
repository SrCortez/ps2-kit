using System.Security.Cryptography;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Client;

public sealed class BackupTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-backup-" + Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_tmp, "pendrive");
    private string Drive => Path.Combine(_tmp, "unidade");

    public BackupTests()
    {
        Directory.CreateDirectory(Stick);
        Directory.CreateDirectory(Drive);
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private static readonly GameCode Code = new("SLUS_203.12");

    private string Put(string relative, byte[] data)
    {
        var path = Path.Combine(Stick, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static byte[] Bytes(int n, int seed = 7)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        return b;
    }

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private string NewFolder() => BackupWriter.CreateFolder(Drive, "PS2", new DateTime(2026, 12, 3, 14, 5, 9));

    private static InstalledGame IsoGame(string path, long size) =>
        new(Code, "Final Fantasy X", GameStorage.IsoDvd, path, size, []);

    // ---- unidade ----

    [Fact]
    public void Backup_on_the_same_physical_disk_is_refused()
    {
        var disks = new FakeDiskOfPath().Map(@"E:\", 4).Map(@"F:\", 4);
        var why = BackupDrivePolicy.WhyNot(@"F:\", @"E:\", disks);
        Assert.NotNull(why);
        Assert.Contains("mesmo pendrive", why);
        Assert.Null(BackupDrivePolicy.WhyNot(@"F:\", @"E:\", new FakeDiskOfPath().Map(@"E:\", 4).Map(@"F:\", 5)));
    }

    [Fact]
    public void Backup_inside_the_stick_folder_is_refused()
    {
        var inside = Path.Combine(Stick, "bk");
        var disks = new FakeDiskOfPath().Map(_tmp, 1);
        Assert.Contains("mesmo pendrive", BackupDrivePolicy.WhyNot(inside, Stick, disks));
        // a sibling whose name merely starts like the stick is not inside it
        var sibling = new FakeDiskOfPath().Map(Stick, 1).Map(Stick + "2", 2);
        Assert.Null(BackupDrivePolicy.WhyNot(Stick + "2", Stick, sibling));
    }

    [Fact]
    public void Unknown_disk_is_refused()
    {
        var onlyStick = new FakeDiskOfPath().Map(@"E:\", 4);
        Assert.Contains("Não consegui confirmar", BackupDrivePolicy.WhyNot(@"F:\", @"E:\", onlyStick));
        var onlyBackup = new FakeDiskOfPath().Map(@"F:\", 5);
        Assert.Contains("Não consegui confirmar", BackupDrivePolicy.WhyNot(@"F:\", @"E:\", onlyBackup));
        var unknownBoth = new FakeDiskOfPath().Map(@"E:\", null).Map(@"F:\", null);
        Assert.Contains("Não consegui confirmar", BackupDrivePolicy.WhyNot(@"F:\", @"E:\", unknownBoth));
    }

    [Fact]
    public void Not_enough_space_says_how_much_is_missing()
    {
        const long gib = 1024L * 1024 * 1024;
        var why = BackupDrivePolicy.WhyNotEnough(@"F:\", 2 * gib, 3 * gib);
        Assert.NotNull(why);
        Assert.Contains("faltam 1,1 GB", why);   // 1 GiB + 64 MiB margin
        Assert.Contains(@"F:\", why);
        Assert.Contains("Libere espaço", why);
        // exactly needed + margin fits; one byte less does not
        Assert.Null(BackupDrivePolicy.WhyNotEnough(@"F:\", 3 * gib + BackupDrivePolicy.MarginBytes, 3 * gib));
        Assert.NotNull(BackupDrivePolicy.WhyNotEnough(@"F:\", 3 * gib + BackupDrivePolicy.MarginBytes - 1, 3 * gib));
    }

    [Theory]
    [InlineData(TargetFileSystem.Fat32, 4_294_967_296L, "Esta unidade é FAT32 e não guarda arquivos maiores que 4 GB. Escolha outra unidade.")]
    [InlineData(TargetFileSystem.Other, 4_294_967_296L, "Não consegui confirmar que esta unidade guarda arquivos maiores que 4 GB. Escolha outra unidade (NTFS ou exFAT).")]
    [InlineData(TargetFileSystem.Fat32, 4_294_967_295L, null)]
    [InlineData(TargetFileSystem.Other, 1_000L, null)]
    [InlineData(TargetFileSystem.ExFat, 9_000_000_000L, null)]
    [InlineData(TargetFileSystem.Ntfs, 9_000_000_000L, null)]
    public void Fat32_or_unknown_drive_cannot_hold_a_file_over_4_gb(TargetFileSystem fs, long largest, string? expected)
    {
        Assert.Equal(expected, BackupDrivePolicy.WhyNotFileSystem(fs, largest));
        Assert.Equal("Esta unidade é FAT32 e não guarda arquivos maiores que 4 GB. Escolha outra unidade.", BackupDrivePolicy.Fat32BigFileText);
    }

    [Fact]
    public void Largest_backup_file_counts_iso_games_and_loose_files_but_not_ul_parts()
    {
        var iso = new InstalledGame(new GameCode("SLUS_203.12"), "A", GameStorage.IsoDvd, @"X:\DVD\a.iso", 7_000_000_000, []);
        var ul = new InstalledGame(new GameCode("SCUS_973.28"), "B", GameStorage.Ul, @"X:\ul.cfg", 8_000_000_000, []);
        var stick = new StickFacts(@"X:\", "PS2", TargetFileSystem.ExFat, 64_000_000_000, 1_000, 1);
        ClientPlan Plan(ClientMode mode, params InstalledGame[] games) => new(mode, stick, null,
            games.Select(g => new PlannedGame(StickExam.KeyOf(g), g, g.Title, g.Storage, g.Title, false)).ToList(),
            [], [], [], [new StrayEntry("video.mkv", 6_000_000_000, false, "x"), new StrayEntry("pasta", 9_000_000_000, true, "x", 3)],
            [], [], new Dictionary<string, ManualArt>(), new SpaceSummary(0, 0, 0, 0, 0), [], []);

        Assert.Equal(6_000_000_000, Plan(ClientMode.KeepSome, ul).LargestBackupFileBytes);
        Assert.Equal(7_000_000_000, Plan(ClientMode.KeepSome, iso, ul).LargestBackupFileBytes);
        Assert.Equal(0, Plan(ClientMode.AddOnly, iso, ul).LargestBackupFileBytes);
    }

    [Fact]
    public void Folder_name_has_date_and_clean_label()
    {
        var now = new DateTime(2026, 12, 3, 14, 5, 9);
        var a = BackupWriter.CreateFolder(Drive, "PS2", now);
        Assert.Equal(Path.Combine(Drive, BackupWriter.ParentFolder, "2026-12-03 14-05-09 PS2"), a);
        Assert.True(Directory.Exists(a));
        Assert.Equal("2026-12-03 14-05-09 AB", Path.GetFileName(BackupWriter.CreateFolder(Drive, "A:B", now)));
        Assert.Equal("2026-12-03 14-05-09 sem nome", Path.GetFileName(BackupWriter.CreateFolder(Drive, "", now)));
        Assert.Equal("2026-12-03 14-05-09 PS2 (2)", Path.GetFileName(BackupWriter.CreateFolder(Drive, "PS2", now)));
        Assert.Equal("2026-12-03 14-05-09 PS2 (3)", Path.GetFileName(BackupWriter.CreateFolder(Drive, "PS2", now)));
    }

    // ---- cópia ----

    [Fact]
    public async Task Iso_game_is_copied_with_its_checksum()
    {
        var data = Bytes(2 * 1024 * 1024 + 123);
        var src = Put(@"DVD\SLUS_203.12.Final Fantasy X.iso", data);
        var folder = NewFolder();
        var item = await new BackupWriter().CopyGameAsync(Stick, folder, IsoGame(src, data.Length), "key1", null, default);

        Assert.Equal("key1", item.Key);
        Assert.Equal(BackupItemKind.Game, item.Kind);
        Assert.Equal(GameStorage.IsoDvd, item.Storage);
        Assert.Equal(DiscMedia.DVD, item.Media);
        var file = Assert.Single(item.Files);
        Assert.Equal(Path.Combine("DVD", "SLUS_203.12.Final Fantasy X.iso"), file.RelativePath);
        Assert.Equal(data.Length, file.SizeBytes);
        Assert.Equal(Sha(data), file.Sha256);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(folder, file.RelativePath)));
        Assert.Empty(Directory.GetFiles(folder, "*.ps2kit.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Ul_game_backup_has_its_parts_and_own_ul_cfg()
    {
        var entry = new UlEntry("Final Fantasy X", Code, 2, DiscMedia.DVD);
        var p0 = Bytes(300_000, 1);
        var p1 = Bytes(1234, 2);
        Put(entry.PartFileName(0), p0);
        Put(entry.PartFileName(1), p1);
        // another game stays in the stick's ul.cfg but is not part of this backup
        var other = new UlEntry("Outro Jogo", new GameCode("SLES_500.01"), 1, DiscMedia.DVD);
        Put(other.PartFileName(0), Bytes(10));
        UlCfgFile.Add(Stick, other);
        UlCfgFile.Add(Stick, entry);

        var game = new InstalledGame(Code, "Final Fantasy X", GameStorage.Ul, Path.Combine(Stick, "ul.cfg"), p0.Length + p1.Length, []);
        var folder = NewFolder();
        var item = await new BackupWriter().CopyGameAsync(Stick, folder, game, "ul:SLUS_203.12", null, default);

        Assert.Equal(GameStorage.Ul, item.Storage);
        Assert.Equal("Final Fantasy X", item.UlName);
        Assert.Equal(2, item.Files.Count);
        Assert.Equal(Sha(p0), item.Files[0].Sha256);
        Assert.Equal(Sha(p1), item.Files[1].Sha256);
        Assert.Equal(p0, File.ReadAllBytes(Path.Combine(folder, entry.PartFileName(0))));
        Assert.Equal(p1, File.ReadAllBytes(Path.Combine(folder, entry.PartFileName(1))));
        var only = Assert.Single(UlCfgFile.Read(folder));
        Assert.Equal(Code, only.Code);
        Assert.Equal(2, only.Parts);
        Assert.Equal("Final Fantasy X", only.Name);
        Assert.Empty(Directory.GetFiles(folder, "*.ps2kit.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Two_ul_copies_of_one_code_leave_one_record_in_the_backup()
    {
        var a = new UlEntry("Copia A", Code, 1, DiscMedia.DVD);
        var b = new UlEntry("Copia B", Code, 1, DiscMedia.DVD);
        Put(a.PartFileName(0), Bytes(5000, 1));
        Put(b.PartFileName(0), Bytes(5000, 2));
        // two raw records with the same code (UlCfgFile.Add would merge them)
        File.WriteAllBytes(Path.Combine(Stick, "ul.cfg"), a.ToBytes().Concat(b.ToBytes()).ToArray());

        var game = new InstalledGame(Code, "Copia A", GameStorage.Ul, Path.Combine(Stick, "ul.cfg"), 5000, []);
        var folder = NewFolder();
        var writer = new BackupWriter();
        await writer.CopyGameAsync(Stick, folder, game, "ul:SLUS_203.12", null, default);

        var rec = Assert.Single(UlCfgFile.Read(folder));
        Assert.Equal("Copia A", rec.Name);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writer.CopyGameAsync(Stick, folder, game with { Title = "Copia B" }, "ul:SLUS_203.12", null, default));
        Assert.Single(UlCfgFile.Read(folder));
    }

    [Fact]
    public async Task Copying_the_same_ul_game_again_replaces_it_and_keeps_one_record()
    {
        var entry = new UlEntry("Final Fantasy X", Code, 2, DiscMedia.DVD);
        Put(entry.PartFileName(0), Bytes(20_000, 1));
        Put(entry.PartFileName(1), Bytes(500, 2));
        UlCfgFile.Add(Stick, entry);
        var game = new InstalledGame(Code, "Final Fantasy X", GameStorage.Ul, Path.Combine(Stick, "ul.cfg"), 20_500, []);
        var folder = NewFolder();
        var writer = new BackupWriter();
        await writer.CopyGameAsync(Stick, folder, game, "ul:SLUS_203.12", null, default);

        var damaged = Path.Combine(folder, entry.PartFileName(1));
        File.WriteAllBytes(damaged, Bytes(500, 99));
        var again = await writer.CopyGameAsync(Stick, folder, game, "ul:SLUS_203.12", null, default);

        Assert.Empty(await writer.VerifyAsync(Stick, folder, [again], true, null, default));
        Assert.Single(UlCfgFile.Read(folder));
        Assert.Empty(Directory.GetFiles(folder, "*.ps2kit.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Only_the_art_of_the_kept_game_is_copied()
    {
        var cov = Bytes(900, 3);
        Put(@"ART\SLUS_203.12_COV.png", cov);
        Put(@"ART\SLUS_203.12_ICO.jpg", Bytes(300, 4));
        Put(@"ART\SLES_500.01_COV.png", Bytes(500, 5));
        Put(@"ART\SLUS_203.121_COV.png", Bytes(500, 6));
        var folder = NewFolder();
        var item = await new BackupWriter().CopyArtAsync(Stick, folder, Code, default);

        Assert.Equal(BackupItemKind.Art, item.Kind);
        Assert.Equal(Code, item.Code);
        Assert.Equal(2, item.Files.Count);
        Assert.All(item.Files, f => Assert.StartsWith("ART" + Path.DirectorySeparatorChar + "SLUS_203.12_", f.RelativePath));
        Assert.Equal(cov, File.ReadAllBytes(Path.Combine(folder, "ART", "SLUS_203.12_COV.png")));
        Assert.False(File.Exists(Path.Combine(folder, "ART", "SLES_500.01_COV.png")));
        Assert.False(File.Exists(Path.Combine(folder, "ART", "SLUS_203.121_COV.png")));
    }

    [Fact]
    public async Task Art_of_a_game_without_art_is_an_empty_item()
    {
        var item = await new BackupWriter().CopyArtAsync(Stick, NewFolder(), Code, default);
        Assert.Empty(item.Files);
    }

    [Fact]
    public async Task Opl_folder_tree_is_copied()
    {
        var a = Bytes(2000, 8);
        var b = Bytes(10, 9);
        Put(@"VMC\sub\a.bin", a);
        Put(@"VMC\b.bin", b);
        var folder = NewFolder();
        var item = await new BackupWriter().CopyTreeAsync(Stick, folder, "VMC", BackupItemKind.OplFolder, null, default);

        Assert.Equal(BackupItemKind.OplFolder, item.Kind);
        Assert.Equal(2, item.Files.Count);
        Assert.Equal(a, File.ReadAllBytes(Path.Combine(folder, "VMC", "sub", "a.bin")));
        Assert.Equal(b, File.ReadAllBytes(Path.Combine(folder, "VMC", "b.bin")));
        var f = item.Files.Single(x => x.RelativePath.EndsWith("a.bin"));
        Assert.Equal(Path.Combine("VMC", "sub", "a.bin"), f.RelativePath);
        Assert.Equal(Sha(a), f.Sha256);
    }

    [Fact]
    public async Task A_stray_file_is_copied_and_a_path_outside_the_stick_is_refused()
    {
        Put("nota.txt", [1, 2, 3]);
        var folder = NewFolder();
        var writer = new BackupWriter();
        var item = await writer.CopyTreeAsync(Stick, folder, "nota.txt", BackupItemKind.Stray, null, default);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(folder, "nota.txt")));
        Assert.Equal(BackupItemKind.Stray, item.Kind);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            writer.CopyTreeAsync(Stick, folder, @"..\unidade", BackupItemKind.Stray, null, default));
    }

    [Fact]
    public async Task Cancelled_copy_leaves_no_part_files()
    {
        var data = Bytes(1_000_000);
        var src = Put(@"DVD\SLUS_203.12.X.iso", data);
        var folder = NewFolder();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new BackupWriter().CopyGameAsync(Stick, folder, IsoGame(src, data.Length), "k", null, cts.Token));
        Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
    }

    // ---- conferência ----

    [Fact]
    public async Task Verify_finds_a_changed_byte()
    {
        var data = Bytes(3 * 1024 * 1024);
        var src = Put(@"DVD\SLUS_203.12.Final Fantasy X.iso", data);
        var folder = NewFolder();
        var writer = new BackupWriter();
        var item = await writer.CopyGameAsync(Stick, folder, IsoGame(src, data.Length), "key1", null, default);

        Assert.Empty(await writer.VerifyAsync(Stick, folder, [item], true, null, default));

        var copy = Path.Combine(folder, item.Files[0].RelativePath);
        var bytes = File.ReadAllBytes(copy);
        bytes[1_500_000] ^= 0xFF;
        File.WriteAllBytes(copy, bytes);
        var bad = await writer.VerifyAsync(Stick, folder, [item], true, null, default);
        Assert.Equal(["key1"], bad);
    }

    [Fact]
    public async Task Verify_reads_files_that_are_not_whole_mebibytes()
    {
        var data = Bytes(1024 * 1024 + 7);
        var src = Put(@"DVD\SLUS_203.12.Odd.iso", data);
        var folder = NewFolder();
        var writer = new BackupWriter();
        var item = await writer.CopyGameAsync(Stick, folder, IsoGame(src, data.Length), "odd", null, default);
        Assert.Empty(await writer.VerifyAsync(Stick, folder, [item], false, null, default));
    }

    [Fact]
    public async Task Verify_flags_missing_wrong_size_and_changed_stick_file()
    {
        var data = Bytes(10_000);
        var src = Put(@"DVD\SLUS_203.12.A.iso", data);
        var folder = NewFolder();
        var writer = new BackupWriter();
        var item = await writer.CopyGameAsync(Stick, folder, IsoGame(src, data.Length), "a", null, default);

        // the stick file changes size after the copy: only the stick-side check notices
        File.WriteAllBytes(src, Bytes(9_999));
        Assert.Empty(await writer.VerifyAsync(Stick, folder, [item], false, null, default));
        Assert.Equal(["a"], await writer.VerifyAsync(Stick, folder, [item], true, null, default));

        File.WriteAllBytes(src, data);
        File.Delete(Path.Combine(folder, item.Files[0].RelativePath));
        Assert.Equal(["a"], await writer.VerifyAsync(Stick, folder, [item], false, null, default));

        File.WriteAllBytes(Path.Combine(folder, item.Files[0].RelativePath), Bytes(10_001));
        Assert.Equal(["a"], await writer.VerifyAsync(Stick, folder, [item], false, null, default));
    }

    [Fact]
    public async Task Verify_handles_an_empty_file()
    {
        Put(@"VMC\vazio.bin", []);
        var folder = NewFolder();
        var writer = new BackupWriter();
        var item = await writer.CopyTreeAsync(Stick, folder, "VMC", BackupItemKind.OplFolder, null, default);
        Assert.Empty(await writer.VerifyAsync(Stick, folder, [item], true, null, default));
    }

    // ---- registro ----

    [Fact]
    public void Manifest_round_trips_and_marks_the_folder()
    {
        var folder = NewFolder();
        Assert.Null(BackupWriter.ReadManifest(folder));

        var stick = new StickFacts(@"E:\", "PS2", TargetFileSystem.Fat32, 32_000_000_000, 10_000_000_000, 0x1234ABCD);
        var item = new BackupItem("k", BackupItemKind.Game, "Final Fantasy X", Code, GameStorage.Ul, DiscMedia.DVD, "FFX",
            [new BackupFile("ul.x", 5, "ab12")]);
        var m = new BackupManifest(BackupManifest.ProgramMark, 1, "id-1", new DateTime(2026, 12, 3, 17, 5, 9, DateTimeKind.Utc),
            stick, ProfileId.Ps2Fat32, [item]) { SerialAfter = 0xCAFEBABE, JobId = "job-9" };
        BackupWriter.WriteManifest(folder, m);

        Assert.True(File.Exists(Path.Combine(folder, BackupManifest.FileName)));
        Assert.False(File.Exists(Path.Combine(folder, BackupManifest.FileName + ".tmp")));
        var back = BackupWriter.ReadManifest(folder)!;
        Assert.Equal("id-1", back.Id);
        Assert.Equal(m.CreatedUtc, back.CreatedUtc);
        Assert.Equal(stick, back.Stick);
        Assert.Equal(ProfileId.Ps2Fat32, back.Profile);
        Assert.Equal(0xCAFEBABEu, back.SerialAfter);
        Assert.Equal("job-9", back.JobId);
        var bi = Assert.Single(back.Items);
        Assert.Equal(item.Key, bi.Key);
        Assert.Equal(Code, bi.Code);
        Assert.Equal(GameStorage.Ul, bi.Storage);
        Assert.Equal(DiscMedia.DVD, bi.Media);
        Assert.Equal("FFX", bi.UlName);
        Assert.Equal(new BackupFile("ul.x", 5, "ab12"), Assert.Single(bi.Files));

        BackupWriter.WriteManifest(folder, m with { Program = "Outro" });
        Assert.Null(BackupWriter.ReadManifest(folder));
        File.WriteAllText(Path.Combine(folder, BackupManifest.FileName), "{ isto não é json");
        Assert.Null(BackupWriter.ReadManifest(folder));
    }

    [Fact]
    public void Parent_folder_name_is_fixed()
    {
        Assert.Equal("PS2 Kit - backups", BackupWriter.ParentFolder);
    }
}
