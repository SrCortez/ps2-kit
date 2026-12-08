using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Library;
using PS2Kit.Core.Settings;

namespace PS2Kit.App.Tests;

/// <summary>"Converter ZSO para ISO" in Configurações: the locks, the window, the summary, the Recycle Bin, undo and leftovers.</summary>
public sealed class SettingsZsoTests
{
    private const string Folder = @"X:\Acervo";
    private const long Mb = 1024L * 1024;

    private readonly FakeClientBackend _backend = new();
    private readonly FakeDialogs _dialogs = new();

    /// <summary>Reads the folder in place: the fake backend answers at once, so each test sees the result without waiting.</summary>
    private static Task InPlace(Action work)
    {
        work();
        return Task.CompletedTask;
    }

    private SettingsViewModel WithFolder()
    {
        _backend.Settings = new AppSettings(Folder);
        return new SettingsViewModel(_backend, _dialogs, offScreen: InPlace);
    }

    private static LibraryZso Zso(string name, long zsoMb = 303, long isoMb = 518, string? problem = null) =>
        new($@"{Folder}\{name}.zso", name, zsoMb * Mb, isoMb * Mb, problem);

    private static ZsoConversion Done(LibraryZso z) => new(z.ZsoPath, Path.ChangeExtension(z.ZsoPath, ".iso"));

    [Fact]
    public void Count_text_follows_the_library()
    {
        Assert.Null(new SettingsViewModel(_backend, _dialogs).ZsoCountText);

        var none = WithFolder();
        Assert.Equal("Não há jogos em ZSO no acervo.", none.ZsoCountText);
        Assert.False(none.ConvertZsoCommand.CanExecute(null));

        _backend.ZsoCount = 1;
        Assert.Equal("1 jogo em ZSO no acervo.", WithFolder().ZsoCountText);

        _backend.ZsoCount = 2;
        var two = WithFolder();
        Assert.Equal("2 jogos em ZSO no acervo.", two.ZsoCountText);
        Assert.True(two.ConvertZsoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Convert_is_refused_while_the_client_job_is_pending()
    {
        _backend.ZsoCount = 1;
        _backend.ZsoPlan = [Zso("Jogo")];
        _backend.Pending = new JobState("job-1", ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, ClientSample.Reading([ClientSample.Iso("SLUS_203.12", "Final Fantasy X")]))
        { Kept = new HashSet<string>(), Profile = ProfileId.Ps2ExFat }), JobStage.BackingUp, ClientSample.Root, DateTime.UtcNow);
        var vm = WithFolder();

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Zso_PendingJob, vm.OrganizeMessage);
        Assert.Empty(_backend.ZsoPlanRequests);
        Assert.Empty(_backend.ZsoConverts);
        Assert.False(vm.IsOrganizing);
    }

    [Fact]
    public async Task Convert_is_refused_while_the_client_screen_is_busy()
    {
        _backend.ZsoCount = 1;
        var vm = WithFolder();
        vm.ClientBusy = () => true;

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Zso_ClientBusy, vm.OrganizeMessage);
        Assert.Empty(_backend.ZsoPlanRequests);
    }

    [Fact]
    public async Task Convert_runs_chosen_rows_then_asks_about_the_recycle_bin()
    {
        var first = Zso("Primeiro");
        var second = Zso("Segundo");
        _backend.ZsoCount = 2;
        _backend.ZsoPlan = [first, second];
        _backend.ZsoReport = new ZsoConvertReport([Done(first)], [], false);
        _dialogs.OnLibraryZsos = window => { window.Rows[1].Checked = false; return true; };
        _dialogs.Answers.Enqueue(true);
        var vm = WithFolder();
        var raised = 0;
        vm.LibraryRenamed += () => raised++;
        _backend.ZsoCount = 1;
        _backend.ZsoUndoCountValue = 1;

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        var call = Assert.Single(_backend.ZsoConverts);
        Assert.Equal(Folder, call.Folder);
        Assert.Equal([first], call.Chosen);
        var report = Assert.Single(_dialogs.Reports);
        Assert.Contains("1 jogo convertido e conferido.", report.Lines);
        Assert.Equal(["Mandar os .zso convertidos para a Lixeira?"], _dialogs.Questions);
        Assert.Equal([Done(first)], Assert.Single(_backend.ZsoRecycles));
        Assert.Equal(1, raised);
        Assert.Equal("1 jogo em ZSO no acervo.", vm.ZsoCountText);
        Assert.Equal(1, vm.ZsoUndoCount);
        Assert.False(vm.IsOrganizing);
        Assert.False(vm.IsConvertingZso);
    }

    [Fact]
    public async Task Saying_no_keeps_the_zso()
    {
        var game = Zso("Jogo");
        _backend.ZsoCount = 1;
        _backend.ZsoPlan = [game];
        _backend.ZsoReport = new ZsoConvertReport([Done(game)], [], false);
        _dialogs.OnLibraryZsos = _ => true;
        _dialogs.Answers.Enqueue(false);
        var vm = WithFolder();

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.Questions);
        Assert.Empty(_backend.ZsoRecycles);
    }

    [Fact]
    public async Task Nothing_converted_does_not_ask_nor_raise()
    {
        _backend.ZsoCount = 1;
        _backend.ZsoPlan = [Zso("Jogo")];
        _dialogs.OnLibraryZsos = _ => true;
        var vm = WithFolder();
        var raised = 0;
        vm.LibraryRenamed += () => raised++;

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Questions);
        Assert.Equal(0, raised);
        Assert.Contains("Nenhum jogo foi convertido.", Assert.Single(_dialogs.Reports).Lines);
    }

    [Fact]
    public async Task The_window_warns_when_the_undo_of_another_folder_would_be_replaced()
    {
        _backend.ZsoCount = 1;
        _backend.ZsoPlan = [Zso("Jogo")];
        _backend.ZsoUndoCountValue = 0;
        _backend.ZsoOtherUndo = true;
        var vm = WithFolder();

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Zso_WarningOther, Assert.Single(_dialogs.LibraryZsoWindows).Warning);
    }

    [Fact]
    public async Task Cancelling_the_window_converts_nothing()
    {
        _backend.ZsoCount = 1;
        _backend.ZsoPlan = [Zso("Jogo")];
        _backend.ZsoUndoCountValue = 1;
        var vm = WithFolder();

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        var window = Assert.Single(_dialogs.LibraryZsoWindows);
        Assert.NotNull(window.Warning);
        Assert.Empty(_backend.ZsoConverts);
        Assert.False(vm.IsOrganizing);
    }

    [Fact]
    public async Task Failures_show_the_error_window()
    {
        var game = Zso("Jogo");
        _backend.ZsoCount = 2;
        _backend.ZsoPlan = [game, Zso("Outro")];
        _backend.ZsoReport = new ZsoConvertReport([Done(game)], ["Outro: Falta espaço."], false);
        _dialogs.OnLibraryZsos = _ => true;
        var vm = WithFolder();

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        var error = Assert.Single(_dialogs.Errors);
        Assert.Equal(Strings.Zso_SomeFailed, error.What);
        Assert.Equal("1 jogo convertido e conferido.", error.Safe);
        Assert.Equal("Outro: Falta espaço.", error.Details);
        Assert.Empty(_dialogs.Reports);
        Assert.Single(_dialogs.Questions);
    }

    [Fact]
    public async Task Recycle_failures_show_the_error_window()
    {
        var game = Zso("Jogo");
        _backend.ZsoCount = 1;
        _backend.ZsoPlan = [game];
        _backend.ZsoReport = new ZsoConvertReport([Done(game)], [], false);
        _backend.ZsoRecycleFailures = ["Jogo: não consegui mandar o .zso para a Lixeira."];
        _dialogs.OnLibraryZsos = _ => true;
        _dialogs.Answers.Enqueue(true);
        var vm = WithFolder();

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        var error = Assert.Single(_dialogs.Errors);
        Assert.Equal(Strings.Zso_RecycleFailed, error.What);
        Assert.Equal("Os .zso que não foram para a Lixeira continuam no acervo.", error.Safe);
        Assert.Equal("Jogo: não consegui mandar o .zso para a Lixeira.", error.Details);
    }

    [Fact]
    public async Task Cancel_stops_the_conversion()
    {
        _backend.ZsoCount = 2;
        _backend.ZsoPlan = [Zso("Primeiro"), Zso("Segundo")];
        _backend.ZsoGate = new TaskCompletionSource();
        _backend.ZsoProgressToReport = new ZsoConvertProgress(1, 2, "Primeiro", new CopyProgress(259 * Mb, 518 * Mb, 0, "Descomprimindo o jogo"));
        _dialogs.OnLibraryZsos = _ => true;
        var vm = WithFolder();
        Assert.False(vm.CancelZsoCommand.CanExecute(null));

        var run = vm.ConvertZsoCommand.ExecuteAsync(null);
        await Waiting.Until(() => _backend.ZsoConverts.Count == 1 && vm.ZsoProgressTitle is not null);

        Assert.True(vm.IsConvertingZso);
        Assert.True(vm.IsOrganizing);
        Assert.Equal("Convertendo 1 de 2: Primeiro", vm.ZsoProgressTitle);
        Assert.Equal("Descomprimindo o jogo", vm.ZsoProgressDetail);
        Assert.Equal(50, vm.ZsoProgressValue, 1);
        Assert.True(vm.CancelZsoCommand.CanExecute(null));

        vm.CancelZsoCommand.Execute(null);
        await run;

        Assert.True(_backend.ZsoToken.IsCancellationRequested);
        Assert.False(vm.IsConvertingZso);
        Assert.False(vm.IsOrganizing);
        Assert.False(vm.CancelZsoCommand.CanExecute(null));
        Assert.Contains(Strings.Zso_Cancelled, Assert.Single(_dialogs.Reports).Lines);
    }

    [Fact]
    public void Leftovers_show_and_can_be_deleted()
    {
        Assert.Null(WithFolder().ZsoLeftoversText);

        _backend.ZsoLeftovers = [$@"{Folder}\Jogo.iso.part"];
        var vm = WithFolder();
        Assert.Equal("Ficaram sobras de uma conversão interrompida.", vm.ZsoLeftoversText);
        Assert.True(vm.DeleteZsoLeftoversCommand.CanExecute(null));

        vm.DeleteZsoLeftoversCommand.Execute(null);

        Assert.Equal(1, _backend.ZsoLeftoverDeletes);
        Assert.Null(vm.ZsoLeftoversText);
        Assert.Equal(Strings.Zso_LeftoversDeleted, vm.OrganizeMessage);
    }

    [Fact]
    public void Deleting_leftovers_is_refused_while_the_client_screen_is_busy()
    {
        _backend.ZsoLeftovers = [$@"{Folder}\Jogo.iso.part"];
        var vm = WithFolder();
        vm.ClientBusy = () => true;

        vm.DeleteZsoLeftoversCommand.Execute(null);

        Assert.Equal(0, _backend.ZsoLeftoverDeletes);
        Assert.Equal(Strings.Zso_ClientBusy, vm.OrganizeMessage);
        Assert.NotNull(vm.ZsoLeftoversText);
        Assert.False(vm.IsOrganizing);
    }

    [Fact]
    public async Task Deleting_leftovers_locks_the_other_library_actions_while_it_runs()
    {
        _backend.ZsoCount = 1;
        _backend.ZsoLeftovers = [$@"{Folder}\Jogo.iso.part"];
        var gate = new TaskCompletionSource();
        var first = true;
        _backend.Settings = new AppSettings(Folder);
        // The first off-screen work is the reading of the folder when the screen opens; the deletion waits at the gate.
        var vm = new SettingsViewModel(_backend, _dialogs, offScreen: async work =>
        {
            if (first) { first = false; work(); return; }
            if (!gate.Task.IsCompleted) await gate.Task;
            work();
        });
        Assert.True(vm.ConvertZsoCommand.CanExecute(null));

        var running = vm.DeleteZsoLeftoversCommand.ExecuteAsync(null);

        Assert.True(vm.IsOrganizing);
        Assert.False(vm.ConvertZsoCommand.CanExecute(null));
        Assert.False(vm.OrganizeLibraryCommand.CanExecute(null));
        gate.SetResult();
        await running;
        Assert.False(vm.IsOrganizing);
        Assert.Equal(1, _backend.ZsoLeftoverDeletes);
        Assert.Equal(Strings.Zso_LeftoversDeleted, vm.OrganizeMessage);
    }

    [Fact]
    public void Leftovers_that_stay_say_what_to_do()
    {
        _backend.ZsoLeftovers = [$@"{Folder}\Jogo.iso.part"];
        _backend.ZsoLeftoversStay = true;
        var vm = WithFolder();

        vm.DeleteZsoLeftoversCommand.Execute(null);

        Assert.Equal(Strings.Zso_LeftoversKept, vm.OrganizeMessage);
        Assert.NotNull(vm.ZsoLeftoversText);
    }

    [Fact]
    public async Task Undo_asks_first_and_reports()
    {
        _backend.ZsoUndoCountValue = 2;
        var vm = WithFolder();
        var raised = 0;
        vm.LibraryRenamed += () => raised++;
        Assert.True(vm.UndoZsoCommand.CanExecute(null));

        await vm.UndoZsoCommand.ExecuteAsync(null);   // "Não"

        Assert.Equal(["Mandar para a Lixeira as 2 ISOs criadas na última conversão? Os .zso continuam no acervo."], _dialogs.Questions);
        Assert.Empty(_backend.ZsoUndoCalls);

        _dialogs.Answers.Enqueue(true);
        _backend.ZsoUndo = new ZsoUndoReport(2, []);
        _backend.ZsoUndoCountValue = 0;
        await vm.UndoZsoCommand.ExecuteAsync(null);

        Assert.Equal([Folder], _backend.ZsoUndoCalls);
        Assert.Contains("2 ISOs foram para a Lixeira.", Assert.Single(_dialogs.Reports).Lines);
        Assert.Equal(1, raised);
        Assert.Equal(0, vm.ZsoUndoCount);
        Assert.False(vm.UndoZsoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Undo_failures_show_the_error_window()
    {
        _backend.ZsoUndoCountValue = 1;
        _dialogs.Answers.Enqueue(true);
        _backend.ZsoUndo = new ZsoUndoReport(0, ["Jogo: a ISO ficou porque mudou depois da conversão."]);
        var vm = WithFolder();
        var raised = 0;
        vm.LibraryRenamed += () => raised++;

        await vm.UndoZsoCommand.ExecuteAsync(null);

        Assert.Equal(["Mandar para a Lixeira a ISO criada na última conversão? O .zso continua no acervo."], _dialogs.Questions);
        var error = Assert.Single(_dialogs.Errors);
        Assert.Equal(Strings.Zso_UndoSomeFailed, error.What);
        Assert.Equal("Nenhuma ISO foi para a Lixeira.", error.Safe);
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task Undo_is_refused_while_the_client_job_is_pending()
    {
        _backend.ZsoUndoCountValue = 1;
        _backend.Pending = new JobState("job-1", ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, ClientSample.Reading([ClientSample.Iso("SLUS_203.12", "Final Fantasy X")]))
        { Kept = new HashSet<string>(), Profile = ProfileId.Ps2ExFat }), JobStage.BackingUp, ClientSample.Root, DateTime.UtcNow);
        var vm = WithFolder();

        await vm.UndoZsoCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Zso_PendingJob, vm.OrganizeMessage);
        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_backend.ZsoUndoCalls);
    }

    [Fact]
    public async Task A_missing_folder_is_a_message()
    {
        _backend.ZsoCount = 1;
        _backend.ZsoPlanError = new DirectoryNotFoundException("A pasta do acervo não existe mais.");
        var vm = WithFolder();

        await vm.ConvertZsoCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Organize_FolderUnreadable, vm.OrganizeMessage);
        Assert.False(vm.IsOrganizing);
    }

    [Fact]
    public void Choosing_another_folder_recounts()
    {
        var vm = WithFolder();
        Assert.Equal("Não há jogos em ZSO no acervo.", vm.ZsoCountText);
        _backend.ZsoCount = 3;
        _backend.ZsoUndoCountValue = 2;
        _backend.ZsoLeftovers = [@"E:\Outra\x.iso.part"];
        _dialogs.Folders.Enqueue(@"E:\Outra");

        vm.ChooseLibraryCommand.Execute(null);

        Assert.Equal("3 jogos em ZSO no acervo.", vm.ZsoCountText);
        Assert.Equal(2, vm.ZsoUndoCount);
        Assert.NotNull(vm.ZsoLeftoversText);
    }

    [Fact]
    public void Refresh_recounts_when_not_busy()
    {
        var vm = WithFolder();
        _backend.ZsoCount = 2;
        _backend.ZsoUndoCountValue = 1;
        _backend.UndoCountValue = 3;
        _backend.ZsoLeftovers = [$@"{Folder}\Jogo.iso.part"];

        vm.Refresh();

        Assert.Equal("2 jogos em ZSO no acervo.", vm.ZsoCountText);
        Assert.Equal(1, vm.ZsoUndoCount);
        Assert.Equal(3, vm.UndoCount);
        Assert.NotNull(vm.ZsoLeftoversText);
    }

    [Fact]
    public async Task Refresh_waits_while_organizing()
    {
        _backend.PlanGate = new TaskCompletionSource();
        var vm = WithFolder();
        var running = vm.OrganizeLibraryCommand.ExecuteAsync(null);
        Assert.True(vm.IsOrganizing);
        _backend.ZsoCount = 2;

        vm.Refresh();

        Assert.Equal("Não há jogos em ZSO no acervo.", vm.ZsoCountText);
        _backend.PlanGate.SetResult();
        await running;
    }

    [Fact]
    public void Free_space_counts_the_margin_of_each_game()
    {
        // 2 x (500 MB + 16 MB) = 1032 MB: does not fit in 1020 MB although the ISOs alone (1000 MB) would.
        var window = new LibraryZsoViewModel([Zso("A", isoMb: 500), Zso("B", isoMb: 500)], 1020 * Mb, replacesUndo: false);

        Assert.False(window.CanConfirm);
        window.Rows[1].Checked = false;
        Assert.True(window.CanConfirm);
    }

    [Theory]
    [InlineData(@"\\servidor\jogos\Jogo.zso", true)]
    [InlineData(@"Z:\Jogos\Jogo.zso", true)]
    [InlineData(@"D:\Jogos\Jogo.zso", false)]
    public void Recycle_bin_refuses_drives_without_one(string path, bool refused)
    {
        var why = PS2Kit.App.Services.RecycleBin.WhyNot(path,
            root => root.StartsWith("Z", StringComparison.OrdinalIgnoreCase) ? DriveType.Network : DriveType.Fixed);

        Assert.Equal(refused ? Strings.Zso_NoRecycleBin : null, why);
    }

    [Fact]
    public void Recycle_bin_tells_a_refusal_of_the_user_from_a_failure_of_windows()
    {
        // Gone to the Recycle Bin.
        Assert.Null(PS2Kit.App.Services.RecycleBin.Outcome(0, aborted: false, stillThere: false));
        // Windows asked "excluir permanentemente?" and the user answered Não (with or without the "cancelled" code).
        Assert.Equal("Você não confirmou; o arquivo continua na pasta.",
            PS2Kit.App.Services.RecycleBin.Outcome(0, aborted: true, stillThere: true));
        Assert.Equal(Strings.Zso_RecycleDeclined, PS2Kit.App.Services.RecycleBin.Outcome(1223, aborted: false, stillThere: true));
        // Windows failed, or the file is still there with no refusal.
        Assert.Equal(Strings.Zso_NotRecycled, PS2Kit.App.Services.RecycleBin.Outcome(5, aborted: false, stillThere: true));
        Assert.Equal(Strings.Zso_NotRecycled, PS2Kit.App.Services.RecycleBin.Outcome(0, aborted: false, stillThere: true));
        Assert.Equal(Strings.Zso_NotRecycled, PS2Kit.App.Services.RecycleBin.Outcome(5, aborted: true, stillThere: true));
    }

    // ---- The choice window ----

    [Fact]
    public void Rows_with_a_problem_start_unchecked_and_locked()
    {
        var window = new LibraryZsoViewModel([Zso("Bom"), Zso("Ruim", problem: "Já existe Ruim.iso nesta pasta.")], 10_000 * Mb, replacesUndo: false);

        Assert.True(window.Rows[0].Checked);
        Assert.True(window.Rows[0].CanConvert);
        Assert.Null(window.Rows[0].Problem);
        Assert.Equal("303 MB → ISO de 518 MB", window.Rows[0].SizeText);
        Assert.Equal("Bom", window.Rows[0].Name);
        Assert.False(window.Rows[1].Checked);
        Assert.False(window.Rows[1].CanConvert);
        Assert.Equal("Já existe Ruim.iso nesta pasta.", window.Rows[1].Problem);

        window.Rows[1].Checked = true;
        Assert.False(window.Rows[1].Checked);
        Assert.Equal(["Bom"], window.Chosen.Select(z => z.Name));
        Assert.Null(window.Warning);
        Assert.Equal("Os arquivos .zso continuam no acervo.", window.KeepText);
    }

    [Fact]
    public void Space_text_and_confirm_follow_the_checked_rows()
    {
        var window = new LibraryZsoViewModel([Zso("A", isoMb: 600), Zso("B", isoMb: 600)], 1000 * Mb, replacesUndo: true);
        var changed = new List<string?>();
        window.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal(Strings.Zso_Warning, window.Warning);
        Assert.Equal("Precisa de 1,2 GB livres no disco do acervo (tem 1000 MB).", window.SpaceText);
        Assert.False(window.CanConfirm);

        window.Rows[1].Checked = false;

        Assert.Equal("Precisa de 616 MB livres no disco do acervo (tem 1000 MB).", window.SpaceText);
        Assert.True(window.CanConfirm);
        Assert.Contains(nameof(LibraryZsoViewModel.SpaceText), changed);
        Assert.Contains(nameof(LibraryZsoViewModel.CanConfirm), changed);

        window.Rows[0].Checked = false;
        Assert.False(window.CanConfirm);
        Assert.Empty(window.Chosen);
    }

    [Fact]
    public void Unknown_free_space_does_not_block()
    {
        var window = new LibraryZsoViewModel([Zso("A", isoMb: 600)], -1, replacesUndo: false);

        Assert.Equal("Precisa de 616 MB livres no disco do acervo.", window.SpaceText);
        Assert.True(window.CanConfirm);
    }

    // ---- Correções da revisão final ----

    [Fact]
    public void Counting_runs_off_the_screen_thread_and_a_late_count_is_ignored() => Ui.Run(async () =>
    {
        // On the real screen thread: a test thread from the pool could itself pick up the count once it is free.
        _backend.Settings = new AppSettings(Folder);
        using var gate = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        int calls = 0;
        var screen = Environment.CurrentManagedThreadId;
        var threads = new List<int>();
        _backend.ZsoCounter = () =>
        {
            lock (threads) threads.Add(Environment.CurrentManagedThreadId);
            if (Interlocked.Increment(ref calls) == 1) { entered.Set(); gate.Wait(TimeSpan.FromSeconds(10)); return 5; }
            return 2;
        };
        var vm = new SettingsViewModel(_backend, _dialogs);   // the first count waits at the gate
        var first = vm.ZsoRefresh;
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));   // the constructor's count is the one at the gate
        Assert.False(first.IsCompleted);
        Assert.Equal(0, vm.ZsoCount);

        vm.Refresh();
        await vm.ZsoRefresh;
        Assert.Equal(2, vm.ZsoCount);

        gate.Set();
        await first;
        Assert.Equal(2, vm.ZsoCount);   // the older count came last and was ignored
        Assert.DoesNotContain(screen, threads);
    });

    [Fact]
    public void The_bar_follows_the_whole_round()
    {
        var copy = new CopyProgress(10 * Mb, 50 * Mb, 0, "Conferindo o jogo");

        Assert.Equal((210 * Mb, 300 * Mb), SettingsViewModel.ZsoBar(new ZsoConvertProgress(2, 2, "B", copy, 210 * Mb, 300 * Mb)));
        Assert.Equal((10 * Mb, 50 * Mb), SettingsViewModel.ZsoBar(new ZsoConvertProgress(2, 2, "B", copy)));
    }

    [Fact]
    public async Task Progress_shows_the_round_not_the_stage()
    {
        _backend.ZsoCount = 2;
        _backend.ZsoPlan = [Zso("Primeiro"), Zso("Segundo")];
        _backend.ZsoGate = new TaskCompletionSource();
        _backend.ZsoProgressToReport = new ZsoConvertProgress(2, 2, "Segundo",
            new CopyProgress(259 * Mb, 518 * Mb, 0, "Conferindo o jogo"), 3 * 518 * Mb + 259 * Mb, 4 * 518 * Mb);
        _dialogs.OnLibraryZsos = _ => true;
        var vm = WithFolder();

        var run = vm.ConvertZsoCommand.ExecuteAsync(null);
        // The title and the value are set one after the other: waiting only for the title read the value too early now and then.
        await Waiting.Until(() => vm.ZsoProgressTitle is not null && vm.ZsoProgressValue > 0);

        Assert.Equal(87.5, vm.ZsoProgressValue, 1);
        _backend.ZsoGate.SetResult();
        await run;
    }
}
