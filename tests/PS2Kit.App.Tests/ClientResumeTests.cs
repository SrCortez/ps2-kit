using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Settings;
using static PS2Kit.App.Tests.Fakes.ClientSample;

namespace PS2Kit.App.Tests;

/// <summary>
/// A half-done job ("continuar de onde parou"), the 1-day backup cleanup and how the main window treats the update
/// screen, with fakes only.
/// </summary>
public sealed class ClientResumeTests
{
    private const string BackupFolder = @"D:\PS2 Kit - backups\2026-12-03 10-00 PS2";

    private readonly FakeClientBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDialogs _dialogs = new();

    private static readonly InstalledGame Ffx = Iso("SLUS_203.12", "Final Fantasy X", 2 * Gib);
    private static readonly InstalledGame Gow = Iso("SCUS_973.99", "God of War", 3 * Gib);

    private static DiskChoice Disk(DriveType type = DriveType.Removable) =>
        new(FakeFormat.Disk(4, volumes: FakeFormat.Volume(Root)), _ => type);

    private static ClientPlan KeepSomePlan() =>
        ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, Reading([Ffx, Gow]))
        {
            Kept = new HashSet<string> { StickExam.KeyOf(Ffx) },
            Profile = ProfileId.Ps2ExFat,
        });

    private static JobState Job(JobStage stage, string? folder = BackupFolder) =>
        new("job-1", KeepSomePlan(), stage, Root, DateTime.UtcNow) { BackupFolder = folder, BackupId = folder is null ? null : "bk-1" };

    private static BackupEntry Entry(string id, int games, long size) =>
        new(id, @"D:\PS2 Kit - backups\" + id, new DateTime(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc), "PS2", games, size);

    private ClientViewModel Screen() => new(_backend, _art, _dialogs);

    private static async Task Until(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("A condição esperada não aconteceu.");
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task Pending_job_shows_stage_and_choices()
    {
        _backend.Pending = Job(JobStage.BackingUp);
        _backend.Disk = new StickDisk(Disk(), null);
        var vm = Screen();

        await vm.CheckPendingAsync();

        Assert.Equal("Um trabalho no pendrive PS2 ficou pela metade em cópia para o backup.", vm.PendingText);
        Assert.True(vm.ContinueCommand.CanExecute(null));
        Assert.True(vm.DiscardCommand.CanExecute(null));
        Assert.True(vm.ShowBackupCommand.CanExecute(null));
        Assert.False(vm.FormatAgainCommand.CanExecute(null));   // the backup is not ready yet: nothing to format
        Assert.False(vm.StartCommand.CanExecute(null));

        vm.ShowBackupCommand.Execute(null);
        Assert.Equal([BackupFolder], _dialogs.OpenedFolders);

        // Choosing the stick on top does not read it while a job is half done: it only finds its disk.
        await vm.SetDriveAsync(Target());
        Assert.Empty(_backend.Reads);
        Assert.NotNull(vm.PendingText);

        _backend.Outcome = new JobOutcome.WaitingForFormat("O backup está guardado e conferido em " + BackupFolder + ". Clique em Formatar quando quiser.");
        _backend.Pending = Job(JobStage.BackupVerified);
        await vm.ContinueCommand.ExecuteAsync(null);

        var resume = Assert.Single(_backend.Resumes);
        Assert.Equal(Root, resume.StickRoot);
        Assert.Null(resume.Format);   // "Continuar" never formats
        Assert.Empty(_backend.FormatSteps);
        Assert.StartsWith("O backup está guardado", vm.PendingText);
    }

    [Fact]
    public async Task Pending_job_in_the_ps1_stage_says_so()
    {
        _backend.Pending = Job(JobStage.AddingPs1);
        var vm = Screen();

        await vm.CheckPendingAsync();

        Assert.Equal("Um trabalho no pendrive PS2 ficou pela metade em gravação dos jogos de PS1.", vm.PendingText);
    }

    [Fact]
    public async Task No_pending_job_shows_nothing()
    {
        var vm = Screen();
        await vm.CheckPendingAsync();

        Assert.Null(vm.PendingText);
        Assert.False(vm.ContinueCommand.CanExecute(null));
        Assert.False(vm.DiscardCommand.CanExecute(null));
        Assert.False(vm.FormatAgainCommand.CanExecute(null));
    }

    [Fact]
    public async Task Format_again_needs_the_same_confirmation()
    {
        _backend.Pending = Job(JobStage.Formatting);
        _backend.Disk = new StickDisk(Disk(), null);
        var vm = Screen();
        await vm.CheckPendingAsync();
        Assert.Equal("Um trabalho no pendrive PS2 ficou pela metade em formatação.", vm.PendingText);
        Assert.False(vm.FormatAgainCommand.CanExecute(null));   // no stick chosen on top
        Assert.Equal(Strings.Client_ChooseStickOnTop, vm.StickDiskProblem);

        await vm.SetDriveAsync(Target());
        Assert.NotNull(vm.StickDisk);
        Assert.Equal(string.Format(Format.Culture, Strings.Format_Instruction, "E:"), vm.Instruction);
        Assert.Equal(Strings.Format_DontSwap, vm.DontSwapText);
        Assert.False(vm.FormatAgainCommand.CanExecute(null));   // no letter typed
        vm.Typed = "X:";
        Assert.False(vm.FormatAgainCommand.CanExecute(null));
        vm.Typed = "E:";
        Assert.True(vm.FormatAgainCommand.CanExecute(null));

        var shown = vm.StickDisk;
        _backend.Pending = null;
        await vm.FormatAgainCommand.ExecuteAsync(null);

        var step = Assert.Single(_backend.FormatSteps);
        Assert.Same(shown, step.Disk);
        Assert.Equal(ProfileId.Ps2ExFat, step.Profile);   // the job's own profile
        var resume = Assert.Single(_backend.Resumes);
        Assert.NotNull(resume.Format);
        Assert.Equal(Root, resume.StickRoot);
        Assert.Null(vm.PendingText);
        Assert.Equal(ClientStep.Result, vm.Step);
    }

    [Fact]
    public async Task Format_again_asks_knows_all_when_the_disk_needs_it()
    {
        _backend.Pending = Job(JobStage.Formatting);
        _backend.Disk = new StickDisk(Disk(DriveType.Fixed), null);
        var vm = Screen();
        await vm.SetDriveAsync(Target());
        await vm.CheckPendingAsync();

        vm.Typed = "E:";
        Assert.True(vm.NeedsKnowsAll);
        Assert.False(vm.FormatAgainCommand.CanExecute(null));
        vm.KnowsAll = true;
        Assert.True(vm.FormatAgainCommand.CanExecute(null));
    }

    [Fact]
    public async Task Discard_asks_and_never_deletes_the_backup()
    {
        _backend.Pending = Job(JobStage.Restoring);
        var vm = Screen();
        await vm.CheckPendingAsync();

        _dialogs.Answers.Enqueue(false);
        await vm.DiscardCommand.ExecuteAsync(null);
        Assert.Equal(0, _backend.Discards);
        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains("só no backup", question);
        Assert.Contains(BackupFolder, question);
        Assert.NotNull(vm.PendingText);

        _dialogs.Answers.Enqueue(true);
        await vm.DiscardCommand.ExecuteAsync(null);
        Assert.Equal(1, _backend.Discards);
        Assert.Empty(_backend.Deleted);   // the backup itself is never deleted
        Assert.Null(vm.PendingText);
        Assert.False(vm.DiscardCommand.CanExecute(null));
    }

    [Fact]
    public void Discard_runs_off_the_screen_thread() => Ui.Run(async () =>
    {
        // B-14: it writes the job file and the list of backups. On the real screen thread: a pool thread could pick the work up itself.
        _backend.Pending = Job(JobStage.BackingUp);
        var vm = Screen();
        await vm.CheckPendingAsync();
        var screen = Environment.CurrentManagedThreadId;

        _dialogs.Answers.Enqueue(true);
        await vm.DiscardCommand.ExecuteAsync(null);

        Assert.Equal(1, _backend.Discards);
        Assert.NotEqual(0, _backend.DiscardThread);
        Assert.NotEqual(screen, _backend.DiscardThread);
        Assert.Equal(screen, Environment.CurrentManagedThreadId);
        Assert.Null(vm.PendingText);
    });

    [Fact]
    public async Task Discard_that_fails_keeps_the_job_and_says_what_to_do()
    {
        // B-14: the job file is in use. Nothing is forgotten, and the text is ours, never the exception's.
        _backend.Pending = Job(JobStage.Restoring);
        _backend.DiscardError = new IOException("The process cannot access the file because it is being used by another process.", unchecked((int)0x80070020));
        var vm = Screen();
        await vm.CheckPendingAsync();

        _dialogs.Answers.Enqueue(true);
        await vm.DiscardCommand.ExecuteAsync(null);

        Assert.NotNull(vm.PendingText);
        Assert.True(vm.DiscardCommand.CanExecute(null));
        Assert.True(vm.ContinueCommand.CanExecute(null));
        Assert.Equal($"{Strings.Client_DiscardFailed} {Strings.Error_DoInUse}", vm.JobMessage);
        Assert.DoesNotContain("process cannot access", vm.JobMessage);
        Assert.True(vm.HasJobError);
        Assert.Contains(Strings.Client_DiscardFailed, TestErrorLog.Read());

        _backend.DiscardError = null;
        _dialogs.Answers.Enqueue(true);
        await vm.DiscardCommand.ExecuteAsync(null);
        Assert.Equal(1, _backend.Discards);
        Assert.Null(vm.PendingText);
        Assert.Null(vm.JobMessage);
    }

    [Fact]
    public async Task Unreadable_job_shows_a_fixed_warning_with_the_file_and_the_backup_folder()
    {
        // B-04: the job file could not be read. The screen says so, names the file kept and where the backup is.
        const string file = @"C:\PS2Kit\dados\trabalho-pendrive.ilegivel.json";
        _backend.Unreadable = new UnreadableJob(file, [BackupFolder]);
        var vm = Screen();
        Assert.Null(vm.UnreadableJobText);

        await vm.CheckPendingAsync();

        Assert.Equal(string.Format(Format.Culture, Strings.Client_UnreadableJob, file, BackupFolder), vm.UnreadableJobText);
        Assert.Contains(file, vm.UnreadableJobText);
        Assert.Contains(BackupFolder, vm.UnreadableJobText);
        Assert.Null(vm.PendingText);   // nothing to continue
        Assert.Equal(0, _backend.Discards);
        Assert.Empty(_backend.Deleted);

        // It stays through a reading of the stick: only the file going away removes it.
        _backend.Reading = Reading([Ffx]);
        await vm.SetDriveAsync(Target());
        Assert.NotNull(vm.UnreadableJobText);

        _backend.Unreadable = null;
        await vm.CheckPendingAsync();
        Assert.Null(vm.UnreadableJobText);
    }

    [Fact]
    public async Task Unreadable_job_without_a_known_backup_says_where_to_look()
    {
        const string file = @"C:\PS2Kit\dados\trabalho-pendrive.ilegivel.json";
        _backend.Unreadable = new UnreadableJob(file, []);
        var vm = Screen();

        await vm.CheckPendingAsync();

        Assert.Equal(string.Format(Format.Culture, Strings.Client_UnreadableJobNoBackup, file, BackupWriter.ParentFolder), vm.UnreadableJobText);
    }

    [Fact]
    public async Task Unreadable_job_with_two_backups_names_both()
    {
        _backend.Unreadable = new UnreadableJob("x.json", [@"D:\PS2 Kit - backups\a", @"E:\PS2 Kit - backups\b"]);
        var vm = Screen();

        await vm.CheckPendingAsync();

        Assert.Contains(@"D:\PS2 Kit - backups\a", vm.UnreadableJobText);
        Assert.Contains(@"E:\PS2 Kit - backups\b", vm.UnreadableJobText);
    }

    [Fact]
    public async Task Discard_then_reads_the_chosen_stick()
    {
        _backend.Pending = Job(JobStage.BackingUp);
        _backend.Reading = Reading([Ffx]);
        var vm = Screen();
        await vm.CheckPendingAsync();
        await vm.SetDriveAsync(Target());
        Assert.Empty(_backend.Reads);

        _dialogs.Answers.Enqueue(true);
        await vm.DiscardCommand.ExecuteAsync(null);

        Assert.Equal([Root], _backend.Reads);
        Assert.NotNull(vm.Reading);
    }

    // ---- main window ----

    private (MainViewModel Main, FakeGamesBackend Games) Main(FormatViewModel? format = null)
    {
        var drives = new FakeDriveService();
        var games = new FakeGamesBackend();
        var main = new MainViewModel(new DriveViewModel(drives, _dialogs), new GamesViewModel(games, _art, drives, _dialogs),
            format ?? FakeFormat.Screen(_dialogs), Screen(), new SettingsViewModel(_backend, _dialogs), Ui.Apps(), Ui.Themes());
        return (main, games);
    }

    private async Task AtAddOnlyReview(ClientViewModel vm, ClientMode mode = ClientMode.AddOnly)
    {
        _backend.Reading = Reading([Ffx, Gow]);
        _backend.Disk = new StickDisk(Disk(), null);
        _backend.Settings = new AppSettings(@"C:\acervo");
        _backend.Library = [new LibraryGame(@"C:\acervo\God Hand.iso", "God Hand", Gib, DateTime.UtcNow, new GameCode("SLUS_212.60"), DiscMedia.DVD, null)];
        _backend.BackupDrives = [new BackupDrive(@"D:\", "Dados", 200 * Gib, null)];
        await vm.SetDriveAsync(null);   // a fresh start: the same stick chosen again would keep the last result
        await vm.SetDriveAsync(Target());
        await vm.NextCommand.ExecuteAsync(null);
        vm.Mode = mode;
        vm.Results.Single().IsChosen = true;
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Review, vm.Step);
    }

    [Fact]
    public async Task Client_work_locks_other_screens_and_formatting_refuses_close()
    {
        var (main, _) = Main();
        await AtAddOnlyReview(main.Client);
        _backend.JobGate = new TaskCompletionSource();
        var run = main.Client.StartCommand.ExecuteAsync(null);
        await Until(() => main.Drive.IsLocked);

        Assert.True(main.Games.IsLocked);
        Assert.True(main.FormatPage.IsLocked);
        Assert.Null(main.BusyNotice);   // the update screen is the one open: it tells for itself
        main.ShowGames.Execute(null);
        Assert.Equal(Strings.Main_ClientNotice, main.BusyNotice);
        Assert.Null(main.CloseRefusal);
        List<string> asked = [];
        Assert.False(main.AllowsClosing(q => { asked.Add(q); return false; }, _ => { }));
        Assert.Equal([Strings.Main_CloseWhileClientWork], asked);
        Assert.True(main.AllowsClosing(_ => true, _ => { }));

        _backend.JobGate.SetResult();
        await run;
        Assert.False(main.Drive.IsLocked);
        Assert.False(main.Games.IsLocked);
        Assert.False(main.FormatPage.IsLocked);
        Assert.True(main.AllowsClosing(_ => throw new InvalidOperationException("não devia perguntar"), _ => { }));

        // Formatting: the window may not close, whatever the answer would be.
        await AtAddOnlyReview(main.Client, ClientMode.KeepSome);
        main.Client.Typed = "E:";
        _backend.CallsFormat = true;
        _backend.JobGate = null;
        _backend.Step.Gate = new TaskCompletionSource();
        run = main.Client.StartCommand.ExecuteAsync(null);
        await Until(() => main.Client.IsFormatting);

        Assert.Equal(Strings.Main_CloseWhileFormatting, main.CloseRefusal);
        List<string> told = [];
        Assert.False(main.AllowsClosing(_ => true, told.Add));
        Assert.Equal([Strings.Main_CloseWhileFormatting], told);

        _backend.Step.Gate.SetResult();
        await run;
        Assert.Null(main.CloseRefusal);
    }

    [Fact]
    public async Task Other_screens_working_lock_the_client()
    {
        var client = new FakeFormatClient { Gate = new TaskCompletionSource() };
        var format = FakeFormat.Screen(_dialogs, new FakeDiskCatalog(FakeFormat.Disk(5, volumes: FakeFormat.Volume(@"G:\"))), client);
        var (main, _) = Main(format);
        await AtAddOnlyReview(main.Client);
        Assert.True(main.Client.StartCommand.CanExecute(null));

        await format.RefreshAsync();
        format.Selected = format.Disks[0];
        format.Objective = format.Objectives[0];
        format.Typed = "G";
        var formatting = format.FormatCommand.ExecuteAsync(null);
        await Until(() => format.IsFormatting);

        Assert.True(main.Client.IsLocked);
        Assert.False(main.Client.StartCommand.CanExecute(null));
        client.Gate.SetResult();
        await formatting;
        Assert.False(main.Client.IsLocked);
        Assert.True(main.Client.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Choosing_a_drive_on_top_reaches_the_client_screen()
    {
        var drives = new FakeDriveService();
        drives.Drives.Add(new DriveChoice(Root, "PS2", "exFAT", 10 * Gib, 32 * Gib, false));
        drives.Targets[Root] = Target();
        _backend.Reading = Reading([Ffx]);
        var main = new MainViewModel(new DriveViewModel(drives, _dialogs), new GamesViewModel(new FakeGamesBackend(), _art, drives, _dialogs),
            FakeFormat.Screen(_dialogs), Screen(), new SettingsViewModel(_backend, _dialogs), Ui.Apps(), Ui.Themes());
        await main.Drive.Refresh.ExecuteAsync(null);

        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        Assert.Equal([Root], _backend.Reads);
        Assert.Equal(Root, main.Client.Target?.Root);
        main.IsSettingsPage = true;
        Assert.Same(main.Settings, main.CurrentPage);
        main.IsClientPage = true;
        Assert.Same(main.Client, main.CurrentPage);
        main.Client.OpenSettings!();
        Assert.True(main.IsSettingsPage);
    }

    [Fact]
    public async Task Startup_with_a_half_done_job_opens_the_client_screen()
    {
        _backend.Pending = Job(JobStage.Formatting);
        var (main, _) = Main();

        await main.StartupAsync();

        Assert.True(main.IsClientPage);
        Assert.NotNull(main.Client.PendingText);
    }

    [Fact]
    public async Task Startup_cleanup_lists_confirms_and_deletes_only_the_chosen()
    {
        var a = Entry("a", 3, 2 * Gib);
        var b = Entry("b", 5, 4 * Gib);
        var c = Entry("c", 1, Gib);
        _backend.Cleanup = [a, b, c];
        _dialogs.OnPickBackups = vm =>
        {
            foreach (var row in vm.Rows.Where(r => r.Entry.Id != "b")) row.Checked = true;
            return vm.Chosen;
        };
        _dialogs.Answers.Enqueue(true);
        var (main, _) = Main();

        await main.StartupAsync();

        Assert.True(main.IsClientPage);   // nothing half done: the start page
        var window = Assert.Single(_dialogs.CleanupWindows);
        Assert.Equal("Há 3 backups de pendrives atualizados (7,0 GB). Deseja limpar?", window.HeaderText);
        Assert.Equal(3, window.Rows.Count);
        Assert.EndsWith(" · 1 jogo · 1,0 GB", window.Rows.Single(r => r.Entry.Id == "c").Text);
        Assert.EndsWith(" · 3 jogos · 2,0 GB", window.Rows.Single(r => r.Entry.Id == "a").Text);
        Assert.Equal(["Apagar 2 backups (3,0 GB)? Não dá para desfazer."], _dialogs.Questions);
        var deleted = Assert.Single(_backend.Deleted);
        Assert.Equal(["a", "c"], deleted.Select(e => e.Id));
    }

    [Fact]
    public void One_backup_is_said_in_the_singular()
    {
        var window = new BackupCleanupViewModel([Entry("a", 1, Gib)]);
        Assert.Equal("Há 1 backup de pendrives atualizados (1,0 GB). Deseja limpar?", window.HeaderText);
        Assert.Equal("1 jogo", Format.Games(1));
        Assert.Equal("0 jogos", Format.Games(0));
        Assert.Equal("1 backup", Format.Backups(1));
        Assert.Equal("2 backups", Format.Backups(2));
    }

    [Fact]
    public async Task Startup_cleanup_now_now_deletes_nothing()
    {
        _backend.Cleanup = [Entry("a", 3, 2 * Gib)];
        var (main, _) = Main();

        await main.StartupAsync();   // "Agora não": the dialog answers null

        Assert.Single(_dialogs.CleanupWindows);
        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_backend.Deleted);

        // Saying no at the final question deletes nothing either.
        _dialogs.OnPickBackups = vm =>
        {
            Assert.All(vm.Rows, r => Assert.False(r.Checked));   // nothing chosen until the technician checks it
            foreach (var row in vm.Rows) row.Checked = true;
            return vm.Chosen;
        };
        _dialogs.Answers.Enqueue(false);
        await main.StartupAsync();
        Assert.Single(_dialogs.Questions);
        Assert.Empty(_backend.Deleted);
    }

    [Fact]
    public async Task Startup_without_backups_to_clean_opens_no_window()
    {
        var (main, _) = Main();
        await main.StartupAsync();

        Assert.Equal(1, _backend.CleanupRequests);
        Assert.Empty(_dialogs.CleanupWindows);
    }

    [Fact]
    public void Cleanup_window_rows_start_unchecked_and_can_be_checked()
    {
        var vm = new BackupCleanupViewModel([Entry("a", 3, 2 * Gib), Entry("b", 1, Gib)]);

        Assert.All(vm.Rows, r => Assert.False(r.Checked));   // two clicks must never delete every old backup
        Assert.Empty(vm.Chosen);
        Assert.Contains("PS2", vm.Rows[0].Text);
        Assert.Contains("3 jogos", vm.Rows[0].Text);
        Assert.Contains("2,0 GB", vm.Rows[0].Text);
        vm.Rows[1].Checked = true;
        Assert.Equal(["b"], vm.Chosen.Select(e => e.Id));
        vm.Rows[1].Checked = false;
        Assert.Empty(vm.Chosen);
    }

    [Fact]
    public async Task After_a_client_job_the_games_screen_reads_the_stick_again()
    {
        var drives = new FakeDriveService();
        drives.Drives.Add(new DriveChoice(Root, "PS2", "exFAT", 10 * Gib, 32 * Gib, false));
        drives.Targets[Root] = Target();
        var games = new FakeGamesBackend();
        _backend.Reading = Reading([Ffx, Gow]);
        _backend.Settings = new AppSettings(@"C:\acervo");
        _backend.Library = [new LibraryGame(@"C:\acervo\God Hand.iso", "God Hand", Gib, DateTime.UtcNow, new GameCode("SLUS_212.60"), DiscMedia.DVD, null)];
        var main = new MainViewModel(new DriveViewModel(drives, _dialogs), new GamesViewModel(games, _art, drives, _dialogs),
            FakeFormat.Screen(_dialogs), Screen(), new SettingsViewModel(_backend, _dialogs), Ui.Apps(), Ui.Themes());
        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.Equal(TargetFileSystem.ExFat, main.Games.Target?.FileSystem);
        var client = main.Client;
        await client.NextCommand.ExecuteAsync(null);
        client.Mode = ClientMode.AddOnly;
        client.Results.Single().IsChosen = true;
        await client.NextCommand.ExecuteAsync(null);

        _backend.JobGate = new TaskCompletionSource();
        var run = client.StartCommand.ExecuteAsync(null);
        await Until(() => main.Games.IsLocked);
        await main.Games.AddPathsAsync([@"C:\isos"]);
        Assert.Equal(Strings.Games_WaitForClient, main.Games.StatusMessage);   // not the formatting text

        // The job reformatted the stick as FAT32 and filled it.
        drives.Targets[Root] = new DriveTarget(Root, TargetFileSystem.Fat32, 3 * Gib);
        _backend.JobGate.SetResult();
        await run;
        await main.GamesRefresh;

        Assert.Equal(TargetFileSystem.Fat32, main.Games.Target?.FileSystem);
        Assert.Equal(3 * Gib, main.Games.Target?.FreeBytes);
        Assert.Equal(ClientStep.Result, client.Step);   // the update screen keeps its result
        Assert.Single(_backend.Reads);
    }
}
