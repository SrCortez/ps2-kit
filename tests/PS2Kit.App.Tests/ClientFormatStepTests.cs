using PS2Kit.App.Elevation;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Settings;
using static PS2Kit.App.Tests.Fakes.FakeFormat;

namespace PS2Kit.App.Tests;

/// <summary>
/// <see cref="ClientFormatStep"/> and <see cref="ClientBackend"/> with fakes only: no disk, volume or drive list of this
/// PC is ever read. Sticks and backup drives are temp folders or made-up letters that are never opened.
/// </summary>
public sealed class ClientFormatStepTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-clientbk-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClientVolumes _volumes = new();
    private readonly FakeClientDisks _disks = new();
    private readonly FakeFormatClient _client = new();
    private FakeDiskCatalog _catalog = new();
    private Func<ProtectedPaths> _paths = () => new ProtectedPaths([@"C:\"]);
    private IReadOnlyList<string> _roots = [];
    private int _titleCalls;

    public ClientFormatStepTests() => Directory.CreateDirectory(_tmp);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch (IOException) { } }

    private string DataDir => Path.Combine(_tmp, "dados");

    private ClientBackend Backend() => new(
        new ClientDataPaths(DataDir),
        new ClientPorts(_volumes, _disks, _ => 1, new UnusedGameAdder(), new UnusedArtFiller(), () => Now),
        _catalog, () => _paths(), _ => DriveType.Removable, () => _roots, _client,
        _ => { _titleCalls++; return Task.FromResult<ITitleLookup>(new NoTitles()); });

    private sealed class NoTitles : ITitleLookup
    {
        public string? Find(GameCode code) => null;
    }

    private static readonly DiskInfo Stick = Disk(4, volumes: Volume(@"G:\"));

    // ---- ClientFormatStep ----

    [Fact]
    public async Task Format_step_hands_the_shown_identity_and_profile_to_the_plan_2_client()
    {
        var shown = new DiskChoice(Stick, _ => DriveType.Removable);
        var step = Backend().FormatStep(shown, ProfileId.Ps2Fat32);
        var progress = new Progress<FormatProgress>();
        using var cts = new CancellationTokenSource();

        var outcome = await step.RunAsync(progress, cts.Token);

        var request = Assert.Single(_client.Requests);
        Assert.Equal(Stick.Identity, request.Disk);
        Assert.Equal(ProfileId.Ps2Fat32, request.Profile);
        Assert.Same(progress, _client.Progress);
        Assert.Equal(cts.Token, _client.Token);
        Assert.Equal(new FormatStepOutcome.Formatted(@"G:\"), outcome);
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("declined")]
    [InlineData("failed")]
    [InlineData("failed-untouched")]
    public async Task Format_step_maps_every_outcome(string kind)
    {
        var failure = new DiskFailure("Não deu.", "Nada foi apagado.", "Tente de novo.", "detalhe") { Untouched = kind == "failed-untouched" };
        _client.Outcome = kind switch
        {
            "ready" => FakeFormatClient.Ready(@"H:\"),
            "declined" => new FormatOutcome.Declined(),
            _ => new FormatOutcome.Failed(failure),
        };
        var step = new ClientFormatStep(_client, Stick.Identity, ProfileId.Ps2ExFat);

        var outcome = await step.RunAsync(new Progress<FormatProgress>(), default);

        switch (kind)
        {
            case "ready":
                Assert.Equal(@"H:\", Assert.IsType<FormatStepOutcome.Formatted>(outcome).NewRoot);
                break;
            case "declined":
                Assert.IsType<FormatStepOutcome.Declined>(outcome);
                break;
            default:
                var failed = Assert.IsType<FormatStepOutcome.Failed>(outcome);
                Assert.Same(failure, failed.Failure);
                Assert.Equal(kind == "failed-untouched", failed.Failure.Untouched);
                break;
        }
        Assert.Equal((Stick.Identity, ProfileId.Ps2ExFat), Assert.Single(_client.Requests));
    }

    [Fact]
    public async Task Format_step_passes_cancellation_on()
    {
        _client.Error = new OperationCanceledException();
        var step = new ClientFormatStep(_client, Stick.Identity, ProfileId.Ps2Fat32);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => step.RunAsync(new Progress<FormatProgress>(), default));
        Assert.Single(_client.Requests);
    }

    // ---- FindStickDiskAsync ----

    [Fact]
    public async Task Stick_disk_is_found_by_letter_and_must_be_eligible()
    {
        var sata = Disk(5, "HD Interno", bus: 11, serial: "S-5", volumes: Volume(@"H:\"));
        _catalog = new FakeDiskCatalog(Internal(), Stick, sata);
        var backend = Backend();

        var found = await backend.FindStickDiskAsync(@"G:\");
        var refused = await backend.FindStickDiskAsync(@"H:\");

        Assert.Null(found.WhyNot);
        Assert.Equal(4, found.Disk!.Disk.Number);
        Assert.Equal("G:", found.Disk.ConfirmText);
        Assert.Null(refused.Disk);
        Assert.Equal(DiskPolicy.WhyNot(sata, _paths()), refused.WhyNot);
        Assert.False(string.IsNullOrWhiteSpace(refused.WhyNot));
    }

    [Fact]
    public async Task Stick_disk_letter_is_matched_without_the_backslash_and_in_lower_case()
    {
        _catalog = new FakeDiskCatalog(Stick);

        var found = await Backend().FindStickDiskAsync("g:");

        Assert.Equal(4, found.Disk!.Disk.Number);
    }

    [Fact]
    public async Task Stick_disk_on_a_protected_volume_is_refused_with_the_policy_reason()
    {
        _catalog = new FakeDiskCatalog(Stick);
        _paths = () => new ProtectedPaths([@"C:\", @"G:\"]);

        var result = await Backend().FindStickDiskAsync(@"G:\");

        Assert.Null(result.Disk);
        Assert.Equal(DiskPolicy.WhyNot(Stick, _paths()), result.WhyNot);
    }

    [Fact]
    public async Task Stick_disk_that_holds_the_games_folder_or_a_backup_is_refused_with_its_own_reason()
    {
        _catalog = new FakeDiskCatalog(Stick);
        _paths = () => new ProtectedPaths([@"C:\"]) { UserRoots = [@"G:\"] };

        var result = await Backend().FindStickDiskAsync(@"G:\");

        Assert.Null(result.Disk);
        Assert.Equal(DiskPolicy.UserData, result.WhyNot);
    }

    [Fact]
    public async Task Backup_on_another_disk_does_not_stop_the_stick_from_being_formatted()
    {
        _catalog = new FakeDiskCatalog(Stick);
        _paths = () => new ProtectedPaths([@"C:\"]) { UserRoots = [@"D:\"] };

        var result = await Backend().FindStickDiskAsync(@"G:\");

        Assert.Equal(4, result.Disk!.Disk.Number);
        Assert.Null(result.WhyNot);
    }

    [Fact]
    public async Task Test_folder_cannot_be_formatted()
    {
        _catalog = new FakeDiskCatalog(Stick);
        var folder = Path.Combine(_tmp, "pendrive");
        Directory.CreateDirectory(folder);

        var result = await Backend().FindStickDiskAsync(folder);

        Assert.Null(result.Disk);
        Assert.Equal("Uma pasta de teste não pode ser formatada. Use Somente adicionar ou escolha um pendrive.", result.WhyNot);
        Assert.Equal(Strings.Client_TestFolderCannotFormat, result.WhyNot);
        Assert.Null(_catalog.LastThread);   // the disks were not even listed
    }

    [Fact]
    public async Task Stick_disk_not_in_the_catalog_says_what_to_do()
    {
        _catalog = new FakeDiskCatalog(Internal());

        var result = await Backend().FindStickDiskAsync(@"G:\");

        Assert.Null(result.Disk);
        Assert.Equal(Strings.Client_StickDiskNotFound, result.WhyNot);
    }

    [Fact]
    public async Task Letter_claimed_by_two_disks_is_refused()
    {
        _catalog = new FakeDiskCatalog(Stick, Disk(6, serial: "S-6", volumes: Volume(@"G:\")));

        var result = await Backend().FindStickDiskAsync(@"G:\");

        Assert.Null(result.Disk);
        Assert.Equal(Strings.Client_StickDiskNotFound, result.WhyNot);
    }

    [Fact]
    public async Task Disk_list_failure_says_what_to_do()
    {
        _catalog = new FakeDiskCatalog { OnList = () => throw new IOException("WMI caiu") };

        var result = await Backend().FindStickDiskAsync(@"G:\");

        Assert.Null(result.Disk);
        Assert.Equal(Strings.Client_StickDiskUnreadable, result.WhyNot);
    }

    // ---- ListBackupDrivesAsync ----

    [Fact]
    public async Task Backup_drives_carry_the_policy_reasons()
    {
        _roots = [@"G:\", @"E:\", @"F:\", @"J:\", @"K:\"];
        _volumes.With(@"G:\", 10_000_000_000, "PS2").With(@"E:\", 50_000_000_000, "BACKUP").With(@"F:\", 50_000_000_000)
            .With(@"J:\", 100_000_000, "PEQUENO");   // K:\ is not ready: left out
        _disks.Numbers[@"G:\"] = 4;
        _disks.Numbers[@"E:\"] = 2;
        _disks.Numbers[@"J:\"] = 3;               // F:\ has no known disk

        var list = await Backend().ListBackupDrivesAsync(@"G:\", 1_000_000_000, 0);

        Assert.Equal([@"G:\", @"E:\", @"F:\", @"J:\"], list.Select(d => d.Root));
        Assert.Equal(BackupDrivePolicy.SameStickText, list[0].WhyNot);
        Assert.Null(list[1].WhyNot);
        Assert.Equal("BACKUP", list[1].Label);
        Assert.Equal(50_000_000_000, list[1].FreeBytes);
        Assert.Equal(BackupDrivePolicy.UnknownDiskText, list[2].WhyNot);
        Assert.Equal(BackupDrivePolicy.WhyNotEnough(@"J:\", 100_000_000, 1_000_000_000), list[3].WhyNot);
        Assert.NotNull(list[3].WhyNot);
    }

    [Fact]
    public async Task The_windows_drive_is_marked_as_system()
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var other = string.Equals(system, @"Q:\", StringComparison.OrdinalIgnoreCase) ? @"R:\" : @"Q:\";
        _roots = [system, other];
        _volumes.With(system, 50_000_000_000, "WINDOWS").With(other, 50_000_000_000, "DADOS");
        _disks.Numbers[@"G:\"] = 4;
        _disks.Numbers[system] = 1;
        _disks.Numbers[other] = 2;

        var list = await Backend().ListBackupDrivesAsync(@"G:\", 1_000_000_000, 0);

        Assert.True(list.Single(d => d.Root == system).IsSystem);
        Assert.False(list.Single(d => d.Root == other).IsSystem);
    }

    [Fact]
    public async Task Fat32_backup_drive_is_refused_when_a_file_is_over_4_gb()
    {
        _roots = [@"E:\", @"F:\", @"H:\"];
        _volumes.With(@"E:\", 50_000_000_000, "FAT", fs: TargetFileSystem.Fat32)
            .With(@"F:\", 50_000_000_000, "EXFAT", fs: TargetFileSystem.ExFat)
            .With(@"H:\", 50_000_000_000, "OUTRO", fs: TargetFileSystem.Other);
        _disks.Numbers[@"G:\"] = 4;
        _disks.Numbers[@"E:\"] = 2;
        _disks.Numbers[@"F:\"] = 3;
        _disks.Numbers[@"H:\"] = 5;

        var big = await Backend().ListBackupDrivesAsync(@"G:\", 6_000_000_000, 5_000_000_000);
        Assert.Equal(BackupDrivePolicy.Fat32BigFileText, big[0].WhyNot);
        Assert.Null(big[1].WhyNot);
        Assert.Equal(BackupDrivePolicy.UnknownFsBigFileText, big[2].WhyNot);

        var small = await Backend().ListBackupDrivesAsync(@"G:\", 6_000_000_000, 4_000_000_000);
        Assert.All(small, d => Assert.Null(d.WhyNot));
    }

    // ---- reading, settings, library, cleanup ----

    [Fact]
    public async Task Read_uses_the_ports_and_the_title_base()
    {
        var stick = Path.Combine(_tmp, "pendrive");
        Directory.CreateDirectory(Path.Combine(stick, "DVD"));
        _volumes.With(stick, 5_000_000_000, "PS2", serial: 77, fs: TargetFileSystem.Fat32);

        var reading = await Backend().ReadAsync(stick, default);

        Assert.Equal("PS2", reading.Stick.Label);
        Assert.Equal(77u, reading.Stick.Serial);
        Assert.Empty(reading.Games);
        Assert.Equal(1, _titleCalls);
        Assert.Contains(stick, _volumes.Asked);
    }

    [Fact]
    public async Task Read_of_a_drive_that_is_not_ready_throws_the_portuguese_message()
    {
        var e = await Assert.ThrowsAsync<IOException>(() => Backend().ReadAsync(Path.Combine(_tmp, "nada"), default));
        Assert.Contains("não está pronta", e.Message);
    }

    [Fact]
    public void Settings_round_trip_in_the_data_folder()
    {
        var backend = Backend();
        Assert.Null(backend.LoadSettings().LibraryFolder);

        backend.SaveSettings(new AppSettings(@"X:\Acervo"));

        Assert.Equal(@"X:\Acervo", Backend().LoadSettings().LibraryFolder);
        Assert.True(File.Exists(Path.Combine(DataDir, "configuracoes.json")));
    }

    [Fact]
    public async Task Library_of_a_missing_folder_says_what_to_do()
    {
        var e = await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            Backend().LoadLibraryAsync(Path.Combine(_tmp, "sem-acervo"), new Progress<(int, int)>(), default));
        Assert.Contains("Configurações", e.Message);
    }

    [Fact]
    public async Task No_pending_job_and_resume_without_one_stops()
    {
        var backend = Backend();
        Assert.Null(backend.PendingJob());

        var outcome = await backend.ResumeAsync(@"G:\", null, new Progress<JobProgress>(), default);

        Assert.IsType<JobOutcome.Stopped>(outcome);
        backend.Discard();   // nothing to discard: no error
        Assert.Null(backend.PendingJob());
    }

    [Fact]
    public void Cleanup_lists_and_deletes_only_registered_backups_with_the_manifest_values()
    {
        var folder = Path.Combine(_tmp, "unidade", BackupRegistry.ParentFolder, "b1");
        Directory.CreateDirectory(folder);
        var stick = new StickFacts(@"E:\", "PS2", TargetFileSystem.Fat32, 1000, 500, 1u);
        BackupItem G(string k, long size) => new(k, BackupItemKind.Game, k, new GameCode("SLUS_203.12"), GameStorage.IsoDvd, DiscMedia.DVD, null,
            [new BackupFile(k + ".iso", size, "ab")]);
        BackupWriter.WriteManifest(folder, new BackupManifest(BackupManifest.ProgramMark, 1, "bk-1", Now.AddDays(-3), stick,
            ProfileId.Ps2Fat32, [G("a", 10), G("b", 20)]));
        new BackupRegistry(new ClientDataPaths(DataDir).Backups).Add(new BackupEntry("bk-1", folder, Now.AddDays(-3), "PS2", 99, 12345));
        var backend = Backend();

        var offered = Assert.Single(backend.BackupsForCleanup());
        Assert.Equal(2, offered.Games);
        Assert.Equal(30, offered.SizeBytes);

        var result = backend.DeleteBackups([offered]);

        Assert.Equal(1, result.Deleted);
        Assert.Empty(result.NotDeleted);
        Assert.False(Directory.Exists(folder));
        Assert.Empty(backend.BackupsForCleanup());
    }
}
