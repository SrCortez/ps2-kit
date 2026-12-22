using PS2Kit.App.Errors;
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

/// <summary>Step 5 of the "Atualizar pendrive" screen (review and run), with fakes only: no disk is touched.</summary>
public sealed class ClientReviewTests
{
    private const string LibraryFolder = @"C:\acervo-de-teste";

    private readonly FakeClientBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDialogs _dialogs = new();

    private static readonly InstalledGame Ffx = Iso("SLUS_203.12", "Final Fantasy X", 2 * Gib);
    private static readonly InstalledGame Gow = Iso("SCUS_973.99", "God of War", 3 * Gib);
    private static readonly InstalledGame Gt = Ul("SCES_500.00", "Gran Turismo", Gib);
    private static readonly LibraryGame GodHand =
        new(Path.Combine(LibraryFolder, "God Hand (USA).iso"), "God Hand (USA)", 4 * Gib, DateTime.UtcNow, new GameCode("SLUS_212.60"), DiscMedia.DVD, null);

    private static readonly BackupDrive Dados = new(@"D:\", "Dados", 200 * Gib, null);
    private static readonly BackupDrive SameStick = new(Root, "PS2", 30 * Gib, BackupDrivePolicy.SameStickText);
    private static readonly BackupDrive Small = new(@"F:\", "Pequeno", Gib, "Não cabe nesta unidade: faltam 4,0 GB. Escolha outra unidade ou libere espaço.");

    private static DiskChoice Disk(int number = 4, DriveType type = DriveType.Removable) =>
        new(FakeFormat.Disk(number, volumes: FakeFormat.Volume(Root)), _ => type);

    /// <summary>Reads a stick with three games (one with a name to fix and a missing cover), picks one library game, and stops at step 5.</summary>
    private async Task<ClientViewModel> AtReview(ClientMode mode, bool fix = false, InstalledGame[]? uncheck = null, InstalledGame[]? games = null,
        bool chooseGame = true, string? libraryFolder = LibraryFolder, PS2Kit.App.Progress.ITaskbarProgress? taskbar = null)
    {
        var stickGames = games ?? [Ffx, Gow, Gt];
        var exam = fix ? Exam(names: [Fix(Ffx, "Final Fantasy X Internacional")], art: [Gap(Ffx)]) : Exam();
        _backend.Reading = Reading(stickGames, exam);
        _backend.Disk = new StickDisk(Disk(), null);
        _backend.Settings = new AppSettings(libraryFolder);
        _backend.Library = [GodHand];
        if (_backend.BackupDrives.Count == 0) _backend.BackupDrives = [SameStick, Dados];
        var vm = new ClientViewModel(_backend, _art, _dialogs, taskbar);
        await vm.SetDriveAsync(Target());
        await vm.NextCommand.ExecuteAsync(null);              // read -> fix or choose
        if (vm.Step == ClientStep.Fix)
        {
            vm.FixAllCommand.Execute(null);
            await vm.NextCommand.ExecuteAsync(null);          // fix -> choose
        }
        vm.Mode = mode;
        foreach (var g in uncheck ?? []) vm.Keep.Single(k => k.Key == StickExam.KeyOf(g)).Checked = false;
        if (chooseGame) vm.Results.Single().IsChosen = true;
        await vm.NextCommand.ExecuteAsync(null);              // choose -> review
        Assert.Equal(ClientStep.Review, vm.Step);
        return vm;
    }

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
    public async Task Start_button_is_told_it_can_run_on_the_first_arrival_at_step_4()
    {
        // Teste real de 04/12: em "Somente adicionar", o Começar só acendia depois de voltar e avançar de novo.
        _backend.Reading = Reading([Ffx, Gow, Gt], Exam());
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = [GodHand];
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());
        await vm.NextCommand.ExecuteAsync(null);              // read -> choose
        vm.Mode = ClientMode.AddOnly;
        vm.Results.Single().IsChosen = true;

        bool? lastTold = null;   // what the button would show after the last "check again" it got
        vm.StartCommand.CanExecuteChanged += (_, _) => lastTold = vm.StartCommand.CanExecute(null);
        await vm.NextCommand.ExecuteAsync(null);              // choose -> review

        Assert.Equal(ClientStep.Review, vm.Step);
        Assert.True(vm.StartCommand.CanExecute(null));
        Assert.True(lastTold);
    }

    [Fact]
    public async Task Review_lines_follow_the_spec()
    {
        var vm = await AtReview(ClientMode.KeepSome, fix: true, uncheck: [Gow]);

        Assert.Equal(["ENTRA", "SAI", "FICA", "ESPAÇO", "FORMATO DO NOME", "O QUE SERÁ FEITO"], vm.ReviewBlocks.Select(b => b.Title));
        Assert.Equal("1 jogo · 3,0 GB", vm.ReviewBlocks.Single(b => b.Title == "SAI").Summary);
        Assert.Equal("2 jogos · 3,0 GB", vm.ReviewBlocks.Single(b => b.Title == "FICA").Summary);
        Assert.Equal("1 jogo · 4,0 GB", vm.ReviewBlocks.Single(b => b.Title == "ENTRA").Summary);
        Assert.Contains(vm.ReviewBlocks.Single(b => b.Title == "O QUE SERÁ FEITO").Lines, l => l.Text == "Formatar E: como exFAT");
        Assert.Equal([ProfileId.Ps2ExFat, ProfileId.Ps2Fat32], vm.Profiles);
        Assert.Equal(ProfileId.Ps2ExFat, vm.SelectedProfile);
    }

    [Fact]
    public async Task Add_only_review_says_no_formatting()
    {
        var vm = await AtReview(ClientMode.AddOnly);

        Assert.DoesNotContain(vm.ReviewBlocks, b => b.Title == "SAI");
        Assert.Equal("3 jogos · 6,0 GB", vm.ReviewBlocks.Single(b => b.Title == "FICA").Summary);
        Assert.DoesNotContain(vm.ReviewBlocks.Single(b => b.Title == "O QUE SERÁ FEITO").Lines, l => l.Text.StartsWith("Formatar"));
        Assert.Null(vm.Instruction);
        Assert.Empty(vm.BackupDrives);
        Assert.Empty(_backend.BackupDriveRequests);
    }

    [Fact]
    public async Task System_drive_is_never_picked_by_itself()
    {
        var system = new BackupDrive(@"C:\", "Windows", 300 * Gib, null) { IsSystem = true };
        _backend.BackupDrives = [SameStick, system, Dados];

        var vm = await AtReview(ClientMode.KeepSome);

        Assert.Same(Dados, vm.SelectedBackup);
        vm.SelectedBackup = system;   // the user may still choose it
        Assert.Null(vm.BackupProblem);
    }

    [Fact]
    public async Task Only_the_system_drive_usable_leaves_the_choice_to_the_user()
    {
        var system = new BackupDrive(@"C:\", "Windows", 300 * Gib, null) { IsSystem = true };
        _backend.BackupDrives = [SameStick, system];

        var vm = await AtReview(ClientMode.KeepSome);

        Assert.Null(vm.SelectedBackup);
        Assert.Equal(Strings.Client_ChooseBackupDrive, vm.BackupProblem);
        vm.Typed = "E:";
        Assert.False(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Stick_backup_drive_is_listed_as_refused_with_reason()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        var request = Assert.Single(_backend.BackupDriveRequests);
        Assert.Equal(Root, request.StickRoot);
        Assert.Equal(vm.Plan!.BackupBytes, request.NeededBytes);
        Assert.Equal(vm.Plan!.LargestBackupFileBytes, request.LargestFileBytes);

        Assert.Equal(2, vm.BackupDrives.Count);
        Assert.Equal(BackupDrivePolicy.SameStickText, vm.BackupDrives.Single(d => d.Root == Root).WhyNot);
        Assert.Same(Dados, vm.SelectedBackup);   // the first drive that can hold it
        Assert.Null(vm.BackupProblem);

        vm.Typed = "E:";
        Assert.True(vm.StartCommand.CanExecute(null));
        vm.SelectedBackup = SameStick;
        Assert.Equal(BackupDrivePolicy.SameStickText, vm.BackupProblem);
        Assert.False(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Keep_some_start_needs_backup_that_fits_and_the_typed_letter()
    {
        _backend.BackupDrives = [SameStick, Small];
        var vm = await AtReview(ClientMode.KeepSome);
        Assert.Null(vm.SelectedBackup);
        Assert.Contains("Nenhuma unidade", vm.BackupProblem);
        vm.Typed = "E:";
        Assert.False(vm.StartCommand.CanExecute(null));   // nowhere to keep the games

        vm.SelectedBackup = Small;
        Assert.Equal(Small.WhyNot, vm.BackupProblem);
        Assert.False(vm.StartCommand.CanExecute(null));   // does not fit

        // A drive that fits shows up: back to step 4 and forward again lists the drives anew.
        _backend.BackupDrives = [SameStick, Small, Dados];
        vm.BackCommand.Execute(null);
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Same(Dados, vm.SelectedBackup);
        Assert.Equal("", vm.Typed);                        // the confirmation is never carried over
        Assert.Equal(string.Format(Format.Culture, Strings.Format_Instruction, "E:"), vm.Instruction);
        Assert.False(vm.StartCommand.CanExecute(null));
        vm.Typed = "G:";
        Assert.False(vm.StartCommand.CanExecute(null));   // not the letter shown
        vm.Typed = "e";
        Assert.True(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Keep_some_start_asks_knows_all_when_the_disk_needs_it()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        _backend.Disk = new StickDisk(Disk(type: DriveType.Fixed), null);
        vm.BackCommand.Execute(null);
        await vm.NextCommand.ExecuteAsync(null);

        Assert.True(vm.NeedsKnowsAll);
        vm.Typed = "E:";
        Assert.False(vm.StartCommand.CanExecute(null));
        vm.KnowsAll = true;
        Assert.True(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Keep_some_without_the_stick_disk_cannot_start()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        _backend.Disk = new StickDisk(null, Strings.Client_StickDiskNotFound);
        vm.BackCommand.Execute(null);
        await vm.NextCommand.ExecuteAsync(null);

        Assert.Null(vm.StickDisk);
        Assert.Equal(Strings.Client_StickDiskNotFound, vm.StickDiskProblem);
        vm.Typed = "E:";
        Assert.False(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Add_only_starts_without_backup_or_letter()
    {
        _backend.Outcome = new JobOutcome.Finished(new JobReport([Ffx, Gow], ["God of War"], [new ItemFailure("God Hand", "Não coube.")], ["Final Fantasy X"], null));
        var vm = await AtReview(ClientMode.AddOnly);

        Assert.True(vm.StartCommand.CanExecute(null));
        await vm.StartCommand.ExecuteAsync(null);

        var start = Assert.Single(_backend.Starts);
        Assert.Equal(ClientMode.AddOnly, start.Plan.Mode);
        Assert.Null(start.BackupRoot);
        Assert.Null(start.Format);
        Assert.Empty(_backend.FormatSteps);
        Assert.Equal(ClientStep.Result, vm.Step);
        Assert.Contains(vm.ResultLines, l => l.Contains('2') && l.Contains("Jogos no pendrive"));
        Assert.Contains(vm.ResultLines, l => l.Contains("God of War"));
        Assert.Contains(vm.ResultLines, l => l.Contains("Final Fantasy X"));
        Assert.Equal("God Hand", Assert.Single(vm.Failures).Name);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Start_uses_the_shown_disk_and_chosen_profile()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        // The disk is found again on entering step 5: what is confirmed is what is on the screen now.
        var shown = Disk(number: 9);
        _backend.Disk = new StickDisk(shown, null);
        vm.BackCommand.Execute(null);
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Same(shown, vm.StickDisk);

        vm.SelectedProfile = ProfileId.Ps2Fat32;
        vm.Typed = "E:";
        _backend.CallsFormat = true;
        await vm.StartCommand.ExecuteAsync(null);

        var step = Assert.Single(_backend.FormatSteps);
        Assert.Same(shown, step.Disk);
        Assert.Equal(ProfileId.Ps2Fat32, step.Profile);
        var start = Assert.Single(_backend.Starts);
        Assert.Equal(ProfileId.Ps2Fat32, start.Plan.Profile);
        Assert.Equal(@"D:\", start.BackupRoot);
        Assert.NotNull(start.Format);
        Assert.Equal(1, _backend.Step.Calls);   // the step handed over reaches the backend's own step
        Assert.False(vm.IsFormatting);
    }

    [Fact]
    public async Task Profile_change_redoes_the_plan()
    {
        var big = Iso("SLUS_999.99", "Jogo Grande", 5 * Gib);
        var vm = await AtReview(ClientMode.KeepSome, games: [Ffx, big]);
        Assert.Equal(GameStorage.IsoDvd, vm.Plan!.Staying.Single(p => p.Game == big).Target);
        vm.Typed = "E:";

        vm.SelectedProfile = ProfileId.Ps2Fat32;

        Assert.Equal(ProfileId.Ps2Fat32, vm.Plan!.Profile);
        Assert.Equal(GameStorage.Ul, vm.Plan.Staying.Single(p => p.Game == big).Target);
        Assert.Contains(vm.ReviewBlocks.Single(b => b.Title == "O QUE SERÁ FEITO").Lines, l => l.Text == "Formatar E: como FAT32");
        Assert.Equal("", vm.Typed);   // another profile is another formatting: confirm again

        vm.SelectedProfile = ProfileId.Ps2ExFat;
        Assert.Contains(vm.ReviewBlocks.Single(b => b.Title == "O QUE SERÁ FEITO").Lines, l => l.Text == "Formatar E: como exFAT");

        vm.SelectedProfile = ProfileId.Ps3Fat32;   // not offered for a PS2 stick
        Assert.Equal(ProfileId.Ps2ExFat, vm.SelectedProfile);
    }

    [Fact]
    public async Task Cancel_is_off_while_formatting()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        vm.Typed = "E:";
        _backend.CallsFormat = true;
        _backend.Step.Gate = new TaskCompletionSource();
        var run = vm.StartCommand.ExecuteAsync(null);

        await Until(() => vm.IsFormatting);
        Assert.Equal(ClientStep.Running, vm.Step);
        Assert.False(vm.CancelCommand.CanExecute(null));
        _backend.Step.Gate.SetResult();
        await run;
        Assert.False(vm.IsFormatting);
    }

    [Fact]
    public async Task Cancel_works_while_copying_and_shows_progress()
    {
        var vm = await AtReview(ClientMode.AddOnly);
        _backend.ProgressToReport = new JobProgress(JobStage.AddingNew, "Gravando: God Hand (USA)", 40);
        _backend.JobGate = new TaskCompletionSource();
        var run = vm.StartCommand.ExecuteAsync(null);

        await Until(() => vm.StageText == "Gravando: God Hand (USA)");
        Assert.Equal(40, vm.Percent);
        Assert.True(vm.IsBusy);
        Assert.True(vm.CancelCommand.CanExecute(null));
        Assert.False(vm.StartCommand.CanExecute(null));
        vm.CancelCommand.Execute(null);
        await run;

        Assert.True(_backend.JobToken.IsCancellationRequested);
        Assert.False(vm.IsBusy);
        Assert.Equal(Strings.Client_JobCancelled, vm.JobMessage);
    }

    [Fact]
    public async Task Declined_format_waits_with_the_message_and_format_again()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        vm.Typed = "E:";
        var plan = vm.Plan!;
        _backend.Outcome = new JobOutcome.WaitingForFormat("A formatação não aconteceu e o pendrive não foi alterado.");
        _backend.Pending = new JobState("job-1", plan, JobStage.BackupVerified, Root, DateTime.UtcNow) { BackupFolder = @"D:\PS2 Kit - backups\x" };
        await vm.StartCommand.ExecuteAsync(null);

        Assert.Equal("A formatação não aconteceu e o pendrive não foi alterado.", vm.PendingText);
        Assert.Equal("", vm.Typed);
        Assert.False(vm.FormatAgainCommand.CanExecute(null));
        vm.Typed = "E:";
        Assert.True(vm.FormatAgainCommand.CanExecute(null));
        Assert.False(vm.StartCommand.CanExecute(null));   // a job is half done
    }

    [Fact]
    public async Task Client_failure_shows_all_four_parts()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        vm.Typed = "E:";
        var failure = new DiskFailure("A formatação parou.", "O backup está a salvo.", "Tente formatar de novo.", "Win32 0x80070005: Acesso negado.");
        _backend.Outcome = new JobOutcome.WaitingForFormat("A formatação parou. Clique em Formatar de novo.") { Failure = failure };
        _backend.Pending = new JobState("job-1", vm.Plan!, JobStage.Formatting, Root, DateTime.UtcNow) { BackupFolder = @"D:\PS2 Kit - backups\x" };

        await vm.StartCommand.ExecuteAsync(null);

        Assert.True(vm.HasJobError);
        // The text sits in the half-done card, and "Ver detalhes" is there with it (not in the banner above, which is empty).
        Assert.StartsWith("A formatação parou.", vm.PendingText);
        Assert.Null(vm.JobMessage);
        Assert.True(vm.ShowErrorLinkInPending);
        Assert.False(vm.ShowErrorLinkInBanner);
        Assert.Equal(new ErrorInfo(failure.What, failure.Safe, failure.Do, failure.Details), vm.JobError);
        Assert.Empty(_dialogs.Errors);   // nothing opens by itself: the banner offers "Ver detalhes"
        vm.ShowJobErrorCommand.Execute(null);
        var shown = Assert.Single(_dialogs.Errors);
        Assert.Equal("A formatação parou.", shown.What);
        Assert.Equal("O backup está a salvo.", shown.Safe);
        Assert.Equal("Tente formatar de novo.", shown.Do);
        Assert.Equal("Win32 0x80070005: Acesso negado.", shown.Details);
    }

    [Fact]
    public async Task A_client_format_failure_turns_the_taskbar_red_then_clears()
    {
        var taskbar = new FakeTaskbar();
        var vm = await AtReview(ClientMode.KeepSome, taskbar: taskbar);
        vm.Typed = "E:";
        var failure = new DiskFailure("A formatação parou.", "O backup está a salvo.", "Tente formatar de novo.", "detalhe");
        _backend.Outcome = new JobOutcome.WaitingForFormat("A formatação parou.") { Failure = failure };
        _backend.Pending = new JobState("job-1", vm.Plan!, JobStage.Formatting, Root, DateTime.UtcNow) { BackupFolder = Root };

        await vm.StartCommand.ExecuteAsync(null);

        Assert.Contains(taskbar.Calls, c => c.State == PS2Kit.App.Progress.TaskbarState.Error);
        await Waiting.Until(() => taskbar.Last == PS2Kit.App.Progress.TaskbarState.None, "the taskbar clearing after the red");
    }

    [Fact]
    public async Task Client_failure_that_touched_nothing_also_shows_all_four_parts()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        vm.Typed = "E:";
        var failure = new DiskFailure("O Windows não deixou formatar.", "Nada foi apagado.", "Tente de novo.", "detalhe") { Untouched = true };
        _backend.Outcome = new JobOutcome.WaitingForFormat("A formatação não aconteceu e o pendrive não foi alterado.") { Failure = failure };
        _backend.Pending = new JobState("job-1", vm.Plan!, JobStage.BackupVerified, Root, DateTime.UtcNow) { BackupFolder = @"D:\PS2 Kit - backups\x" };

        await vm.StartCommand.ExecuteAsync(null);

        Assert.True(vm.ShowErrorLinkInPending);
        vm.ShowJobErrorCommand.Execute(null);
        Assert.Equal("Nada foi apagado.", Assert.Single(_dialogs.Errors).Safe);
    }

    [Fact]
    public async Task Client_unexpected_failure_shows_what_to_do_not_the_raw_text_and_is_logged()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        vm.Typed = "E:";
        _backend.JobError = new IOException("There is not enough space on the disk. (marca-unica)", unchecked((int)0x80070070));

        await vm.StartCommand.ExecuteAsync(null);

        Assert.Equal($"{Strings.Client_JobFailed} {Strings.Error_DoDiskFull}", vm.JobMessage);
        Assert.DoesNotContain("not enough space", vm.JobMessage);
        vm.ShowJobErrorCommand.Execute(null);
        var shown = Assert.Single(_dialogs.Errors);
        Assert.Equal(Strings.Error_DoDiskFull, shown.Do);
        Assert.Contains("marca-unica", shown.Details);
        Assert.Contains("marca-unica", TestErrorLog.Read());
    }

    [Fact]
    public async Task Keep_some_without_library_games_reaches_review_and_can_start()
    {
        var vm = await AtReview(ClientMode.KeepSome, chooseGame: false);

        Assert.DoesNotContain(vm.ReviewBlocks, b => b.Title == "ENTRA");
        vm.Typed = "E:";
        Assert.True(vm.StartCommand.CanExecute(null));
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Empty(Assert.Single(_backend.Starts).Plan.Entering);
    }

    [Fact]
    public async Task Add_only_with_only_name_and_art_fixes_reaches_review()
    {
        var vm = await AtReview(ClientMode.AddOnly, fix: true, chooseGame: false);

        Assert.Contains(vm.ReviewBlocks.Single(b => b.Title == "O QUE SERÁ FEITO").Lines, l => l.Text.StartsWith("Arrumar"));
        Assert.True(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Add_only_with_nothing_to_do_stays_at_choose()
    {
        _backend.Reading = Reading([Ffx, Gow]);
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = [GodHand];
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());
        await vm.NextCommand.ExecuteAsync(null);
        vm.Mode = ClientMode.AddOnly;
        await vm.NextCommand.ExecuteAsync(null);

        Assert.Equal(ClientStep.Choose, vm.Step);
        Assert.False(vm.CanContinue);
        Assert.False(vm.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task Keep_some_without_a_library_folder_reaches_review()
    {
        var vm = await AtReview(ClientMode.KeepSome, chooseGame: false, libraryFolder: null);

        Assert.Empty(_backend.LibraryLoads);
        Assert.NotNull(vm.Plan);
        vm.Typed = "E:";
        Assert.True(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Same_letter_at_step_5_starts_over_and_reads_again()
    {
        var vm = await AtReview(ClientMode.KeepSome);
        vm.Typed = "E:";

        // Another stick may be at the same letter now: nothing of the old one stays.
        await vm.SetDriveAsync(ClientSample.Target() with { FreeBytes = 3 * Gib });

        Assert.Equal(ClientStep.Read, vm.Step);
        Assert.Equal(2, _backend.Reads.Count);
        Assert.Null(vm.Plan);
        Assert.Equal("", vm.Typed);
        Assert.False(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Same_letter_at_step_4_starts_over_and_reads_again()
    {
        var vm = await AtReview(ClientMode.AddOnly);
        vm.BackCommand.Execute(null);
        Assert.Equal(ClientStep.Choose, vm.Step);

        await vm.SetDriveAsync(ClientSample.Target() with { FreeBytes = 3 * Gib });

        Assert.Equal(ClientStep.Read, vm.Step);
        Assert.Equal(2, _backend.Reads.Count);
        Assert.Null(vm.Mode);
    }

    [Fact]
    public async Task Same_letter_after_the_job_keeps_the_result()
    {
        _backend.Outcome = new JobOutcome.Finished(new JobReport([Ffx], [], [], [], null));
        var vm = await AtReview(ClientMode.AddOnly);
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Result, vm.Step);

        await vm.SetDriveAsync(ClientSample.Target() with { FreeBytes = 3 * Gib });   // the list on top was refreshed

        Assert.Equal(ClientStep.Result, vm.Step);
        Assert.NotEmpty(vm.ResultLines);
        Assert.Single(_backend.Reads);
        Assert.Equal(3 * Gib, vm.Target!.FreeBytes);
    }

    [Fact]
    public async Task Choosing_a_drive_while_the_job_runs_changes_nothing()
    {
        var vm = await AtReview(ClientMode.AddOnly);
        _backend.JobGate = new TaskCompletionSource();
        var run = vm.StartCommand.ExecuteAsync(null);
        await Until(() => vm.IsRunning);

        await vm.SetDriveAsync(null);
        await vm.SetDriveAsync(ClientSample.Target(@"F:"));

        Assert.Equal(Root, vm.Target?.Root);
        Assert.Equal(ClientStep.Running, vm.Step);
        Assert.Single(_backend.Reads);
        _backend.JobGate.SetResult();
        await run;
        Assert.Equal(ClientStep.Result, vm.Step);
    }

    // ---- PS1 games in the result ----

    private const string Ps1Opl = "No OPL, abra Configurações e deixe 'Modo de início dos aplicativos' em Automático. Em Configurações de tela, ligue 'Artes'. Os jogos aparecem na aba Aplicativos.";
    private const string Ps1ExFatCopy = "Este pendrive está em exFAT: copie a pasta POPSTARTER da raiz do pendrive para o memory card pelo wLaunchELF. Só precisa fazer uma vez por memory card.";
    private const string Ps1Controls = "No jogo: Select + Start + L1 volta ao OPL. Para trocar de disco: Select + L2 + R2 + Triângulo abre a tampa, Select + L2 + R2 + direcional escolhe o disco e Select + L2 + R2 + Quadrado fecha a tampa.";

    private async Task<ClientViewModel> Finished(JobReport report)
    {
        _backend.Outcome = new JobOutcome.Finished(report);
        var vm = await AtReview(ClientMode.AddOnly);
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Result, vm.Step);
        return vm;
    }

    [Fact]
    public async Task ResultShowsPs1Help()
    {
        var vm = await Finished(new JobReport([Ffx], [], [], [], null) { Ps1Added = ["Crash Bandicoot", "Spyro the Dragon"] });

        Assert.Equal("Para jogar os jogos de PS1", Strings.Client_Ps1HelpTitle);
        Assert.Equal([Ps1Opl, Ps1Controls], vm.Ps1HelpLines.ToArray());
        Assert.Contains(vm.ResultLines, l => l.Contains("PS1") && l.Contains("Crash Bandicoot") && l.Contains("Spyro the Dragon"));
    }

    [Fact]
    public async Task ResultShowsExFatCopyOnlyWhenExFat()
    {
        var vm = await Finished(new JobReport([Ffx], [], [], [], null) { Ps1Added = ["Crash Bandicoot"], Ps1NeedsMemoryCardCopy = true });
        Assert.Equal([Ps1Opl, Ps1ExFatCopy, Ps1Controls], vm.Ps1HelpLines.ToArray());

        await vm.NewJobCommand.ExecuteAsync(null);
        Assert.Empty(vm.Ps1HelpLines);
    }

    [Fact]
    public async Task ResultWithoutPs1HasNoPs1Help()
    {
        var vm = await Finished(new JobReport([Ffx], [], [], [], null));

        Assert.Empty(vm.Ps1HelpLines);
        Assert.DoesNotContain(vm.ResultLines, l => l.Contains("PS1"));
    }

    [Fact]
    public async Task ResultGivesPs1AdviceForFragmentedPs1Games()
    {
        var vm = await Finished(new JobReport([Ffx, Gow], ["God of War", "Crash Bandicoot (PS1)"], [], [], null) { Ps1Added = ["Crash Bandicoot"] });

        var ps2 = Assert.Single(vm.ResultLines, l => l.StartsWith("Gravados em pedaços"));
        Assert.Equal(string.Format(Format.Culture, Strings.Client_ResultFragmented, "God of War"), ps2);
        var ps1 = Assert.Single(vm.ResultLines, l => l.Contains("Crash Bandicoot") && l.Contains("desfragmente"));
        Assert.Equal(string.Format(Format.Culture, Strings.Client_ResultPs1Fragmented, "Crash Bandicoot"), ps1);
        Assert.Contains("pode não abrir no PS2", ps1);
    }

    [Fact]
    public async Task ResultListsPs1WithoutCoverApart()
    {
        // The "Jogos" screen has no PS1 games: its advice must not reach a PS1 game without a cover.
        var vm = await Finished(new JobReport([Ffx, Gow], [], [], ["God of War", "Crash Bandicoot"], null) { Ps1Added = ["Crash Bandicoot"] });

        Assert.Contains(string.Format(Format.Culture, Strings.Client_ResultArtMissing, "God of War"), vm.ResultLines);
        Assert.Contains(string.Format(Format.Culture, Strings.Client_ResultPs1ArtMissing, "Crash Bandicoot"), vm.ResultLines);
        Assert.Contains("sem capa", Strings.Client_ResultPs1ArtMissing);
    }

    [Fact]
    public async Task ResultSaysWhereBorrowedCoversCameFrom()
    {
        var vm = await Finished(new JobReport([Ffx], [], [], [], null)
        {
            ArtBorrowed = [("Battle Stadium D.O.N (BR)", "capas de Battle Stadium D.O.N. (SLPS_256.75)")],
        });

        Assert.Contains(string.Format(Format.Culture, Strings.Client_ResultArtBorrowed,
            "Battle Stadium D.O.N (BR) (capas de Battle Stadium D.O.N. (SLPS_256.75))"), vm.ResultLines);
        Assert.Contains("dois cliques", Strings.Client_ResultArtBorrowed);
    }

    [Fact]
    public async Task ResultSaysWhichCoversWereMadeForTheMod()
    {
        var vm = await Finished(new JobReport([Ffx], [], [], [], null)
        {
            ArtMadeFor = [("Mario no PS2", "capas feitas para Mario no PS2, por Fulano")],
        });

        Assert.Contains(string.Format(Format.Culture, Strings.Client_ResultArtMadeFor,
            "Mario no PS2 (capas feitas para Mario no PS2, por Fulano)"), vm.ResultLines);
        Assert.DoesNotContain(vm.ResultLines, l => l.Contains("jogo original"));
        Assert.Contains("dois cliques", Strings.Client_ResultArtMadeFor);
    }

    [Fact]
    public async Task ResultWithOnlyPs1FragmentedHasNoPs2FragmentedLine()
    {
        var vm = await Finished(new JobReport([Ffx], ["Crash Bandicoot (PS1)"], [], [], null) { Ps1Added = ["Crash Bandicoot"] });

        Assert.DoesNotContain(vm.ResultLines, l => l.StartsWith("Gravados em pedaços"));
        Assert.Contains(vm.ResultLines, l => l == string.Format(Format.Culture, Strings.Client_ResultPs1Fragmented, "Crash Bandicoot"));
    }
}

/// <summary>The blocks of "Conferir e fazer", built from a plan made by the planner on a made-up reading: no disk is touched.</summary>
public sealed class ClientReviewBlocksTests
{
    private const long Gib = ClientSample.Gib;

    private static readonly InstalledGame Ffx = ClientSample.Iso("SLUS_203.12", "Final Fantasy X", 2 * Gib);
    private static readonly InstalledGame Gow = ClientSample.Iso("SCUS_973.99", "God of War", 3 * Gib);
    private static readonly InstalledGame Sotc = ClientSample.Iso("SCUS_974.45", "Shadow of the Colossus", 4 * Gib);
    private static readonly InstalledGame Gt = ClientSample.Ul("SCES_500.00", "Gran Turismo", Gib);
    private static readonly LibraryGame GowTwo =
        new(@"C:\acervo-de-teste\God of War II (BR).iso", "God of War II (BR)", 4 * Gib, DateTime.UtcNow, new GameCode("SCUS_974.81"), DiscMedia.DVD, null);

    private static ClientPlan Plan(ClientMode mode, StickReading reading, IEnumerable<InstalledGame>? kept = null, bool enter = true,
        ProfileId? profile = null, IEnumerable<string>? accepted = null, bool fillArt = false) =>
        ClientPlanner.Build(new ClientChoices(mode, reading)
        {
            Kept = (kept ?? reading.Games).Select(StickExam.KeyOf).ToHashSet(StringComparer.OrdinalIgnoreCase),
            NewGames = enter ? [GowTwo] : [],
            Profile = profile,
            AcceptedRenames = (accepted ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase),
            FillArt = fillArt,
        });

    private static ReviewBlock Block(IReadOnlyList<ReviewBlock> blocks, string title) => Assert.Single(blocks, b => b.Title == title);

    private static IReadOnlyList<ReviewBlock> Blocks(ClientPlan plan, bool fillArt = false) => ReviewBlocks.From(plan, "E:", fillArt);

    [Fact]
    public void AddOnly_Blocks()
    {
        var plan = Plan(ClientMode.AddOnly, ClientSample.Reading([Ffx, Gow]));

        var blocks = Blocks(plan);

        Assert.Equal(["ENTRA", "FICA", "ESPAÇO", "FORMATO DO NOME", "O QUE SERÁ FEITO"], blocks.Select(b => b.Title));
        var todo = Block(blocks, "O QUE SERÁ FEITO");
        Assert.DoesNotContain(todo.Lines, l => l.Text.Contains("Cópia de segurança") || l.Text.Contains("Formatar"));
        Assert.Contains(todo.Lines, l => l.Text == "Copiar 1 jogo novo");
    }

    [Fact]
    public void KeepSome_Blocks()
    {
        var a = ClientSample.Iso("SLES_500.01", "A", Gib);
        var b = ClientSample.Iso("SLES_500.02", "B", Gib);
        var c = ClientSample.Iso("SLES_500.03", "C", Gib);
        var plan = Plan(ClientMode.KeepSome, ClientSample.Reading([Ffx, Gow, Sotc, Gt, a, b, c]), kept: [Ffx, Gow, Gt, a, b, c]);

        var blocks = Blocks(plan, fillArt: true);

        var line = Assert.Single(Block(blocks, "SAI").Lines);
        Assert.Equal("apagado na formatação", line.Note);
        Assert.Contains("Shadow of the Colossus", line.Text);
        var todo = Block(blocks, "O QUE SERÁ FEITO").Lines.Select(l => l.Text).ToList();
        Assert.StartsWith("Cópia de segurança dos 6 jogos que ficam no PC (", todo[0]);
        Assert.Equal(["Formatar E: como exFAT", "Devolver os 6 jogos", "Copiar 1 jogo novo", "Pôr as artes que faltam"], todo.Skip(1));
    }

    [Fact]
    public void NamingBlock_ExFat()
    {
        var blocks = Blocks(Plan(ClientMode.AddOnly, ClientSample.Reading([Ffx])));

        var naming = Block(blocks, "FORMATO DO NOME");
        Assert.Contains("exFAT", naming.Summary);
        Assert.Contains("CÓDIGO.Nome.iso", naming.Summary);
        Assert.Contains(naming.Lines, l => l.Text.Contains(".God of War II (BR).iso"));
        Assert.Contains(naming.Lines, l => l.Text.Contains("todo OPL", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NamingBlock_Fat32()
    {
        var blocks = Blocks(Plan(ClientMode.AddOnly, ClientSample.Reading([Ffx], fs: TargetFileSystem.Fat32)));

        var naming = Block(blocks, "FORMATO DO NOME");
        Assert.Contains("CÓDIGO.Nome.iso", naming.Summary);
        Assert.Contains(naming.Lines, l => l.Text.Contains("todo OPL", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(naming.Lines, l => l.Text.Contains("OPL 1.2"));
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(5, false)]
    public void Fica_CollapsedOverFive(int staying, bool collapsed)
    {
        var games = Enumerable.Range(1, staying).Select(i => ClientSample.Iso($"SLES_500.{i:00}", $"Jogo {i}", Gib)).ToList();

        var fica = Block(Blocks(Plan(ClientMode.AddOnly, ClientSample.Reading(games))), "FICA");

        Assert.Equal(collapsed, fica.StartsCollapsed);
    }

    [Fact]
    public void Fica_UlLine()
    {
        var fica = Block(Blocks(Plan(ClientMode.AddOnly, ClientSample.Reading([Gt, Ffx]))), "FICA");

        Assert.Contains(fica.Lines, l => l.Text == "1 jogo continua partido (formato antigo)");
    }

    [Fact]
    public void Sai_KeepSome_ListsUnkeptFoldersAndStrays()
    {
        var exam = ClientSample.Exam(strays: [new StrayEntry("lixo.tmp", 1234, false, "x")],
            folders: [new OplFolder("VMC", 8 * 1024 * 1024, 2), new OplFolder("CHT", 1024 * 1024, 1)]);
        var reading = ClientSample.Reading([Ffx], exam);
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, reading)
        {
            Kept = new HashSet<string> { StickExam.KeyOf(Ffx) },
            KeptFolders = new HashSet<string> { "VMC" },
        });

        var sai = Block(ReviewBlocks.From(plan, "E:", false, exam.OplFolders), "SAI");

        Assert.Contains(sai.Lines, l => l.Text.Contains("CHT") && l.Note == "apagado na formatação");
        Assert.Contains(sai.Lines, l => l.Text.Contains("lixo.tmp") && l.Note == "apagado na formatação");
        Assert.DoesNotContain(sai.Lines, l => l.Text.Contains("VMC"));
    }

    [Fact]
    public void Sai_KeepSome_ListsLooseRootFilesTheFormattingErases()
    {
        // B-02: a loose .elf or .cfg at the root cannot be kept (nothing changed there), but it is no longer erased without a word.
        var exam = ClientSample.Exam(folders: [new OplFolder("APPS", 1024, 1)]) with
        {
            RootFiles = [new StrayEntry("BOOT.ELF", 2048, false, "x"), new StrayEntry("conf_apps.cfg", 100, false, "x")],
        };
        var reading = ClientSample.Reading([Ffx], exam);
        var kept = new HashSet<string> { StickExam.KeyOf(Ffx) };

        var withApps = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, reading) { Kept = kept, KeptFolders = new HashSet<string> { "APPS" } });
        var sai = Block(ReviewBlocks.From(withApps, "E:", false, exam.OplFolders, exam.RootFiles), "SAI");
        Assert.Contains(sai.Lines, l => l.Text == "− BOOT.ELF" && l.Note == "apagado na formatação");
        Assert.DoesNotContain(sai.Lines, l => l.Text.Contains("conf_apps.cfg"));   // it goes with the APPS folder, which stays

        var withoutApps = ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, reading) { Kept = kept, KeptFolders = new HashSet<string>() });
        sai = Block(ReviewBlocks.From(withoutApps, "E:", false, exam.OplFolders, exam.RootFiles), "SAI");
        Assert.Contains(sai.Lines, l => l.Text == "− BOOT.ELF");
        Assert.Contains(sai.Lines, l => l.Text == "− conf_apps.cfg" && l.Note == "apagado na formatação");

        // "Somente adicionar" formats nothing: they are not leaving.
        var addOnly = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, reading));
        Assert.DoesNotContain(ReviewBlocks.From(addOnly, "E:", false, exam.OplFolders, exam.RootFiles), b => b.Title == "SAI");
    }

    [Fact]
    public void Sai_AddOnly_ListsMarkedStraysAndDuplicateCopies()
    {
        var copyA = ClientSample.Iso("SCES_555.55", "Gran Turismo 4", Gib, "A.iso");
        var copyB = ClientSample.Iso("SCES_555.55", "Gran Turismo 4", Gib, "B.iso");
        var exam = ClientSample.Exam(duplicates: [new DuplicateGroup(new GameCode("SCES_555.55"), [copyA, copyB], true)],
            strays: [new StrayEntry("lixo.tmp", 1234, false, "x")]);
        var plan = ClientPlanner.Build(new ClientChoices(ClientMode.AddOnly, ClientSample.Reading([copyA, copyB], exam))
        {
            DuplicateKeep = new Dictionary<string, string> { ["SCES_555.55"] = StickExam.KeyOf(copyA) },
            DeletedStrays = new HashSet<string> { "lixo.tmp" },
        });

        var sai = Block(ReviewBlocks.From(plan, "E:", false, exam.OplFolders), "SAI");

        Assert.Contains(sai.Lines, l => l.Text.Contains("Gran Turismo 4") && l.Note == "cópia repetida");
        Assert.Contains(sai.Lines, l => l.Text.Contains("lixo.tmp") && l.Note == "marcado para apagar");
    }

    [Fact]
    public void Atencao_First()
    {
        var reading = ClientSample.Reading([Ffx], extents: new Dictionary<string, int> { [StickExam.KeyOf(Ffx)] = 100 });

        var blocks = Blocks(Plan(ClientMode.AddOnly, reading));

        Assert.Equal("ATENÇÃO", blocks[0].Title);
        Assert.Equal("ENTRA", blocks[1].Title);
    }
}
