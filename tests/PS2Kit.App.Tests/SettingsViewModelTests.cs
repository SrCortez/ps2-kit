using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Library;
using PS2Kit.Core.Settings;

namespace PS2Kit.App.Tests;

public sealed class SettingsViewModelTests
{
    private readonly FakeClientBackend _backend = new();
    private readonly FakeDialogs _dialogs = new();

    // E-19: every button of the library card says why it is off; the reason is empty exactly while the command can run.
    [Fact]
    public async Task The_buttons_of_the_library_say_why_they_are_off()
    {
        static Task InPlace(Action work) { work(); return Task.CompletedTask; }
        void Pairs(SettingsViewModel vm)
        {
            Assert.Equal(vm.ChooseLibraryCommand.CanExecute(null), vm.ChooseLibraryDisabledReason.Length == 0);
            Assert.Equal(vm.OrganizeLibraryCommand.CanExecute(null), vm.OrganizeDisabledReason.Length == 0);
            Assert.Equal(vm.UndoLibraryCommand.CanExecute(null), vm.UndoDisabledReason.Length == 0);
            Assert.Equal(vm.UndoZsoCommand.CanExecute(null), vm.UndoZsoDisabledReason.Length == 0);
        }

        var none = new SettingsViewModel(_backend, _dialogs, offScreen: InPlace);
        Pairs(none);
        Assert.Equal("", none.ChooseLibraryDisabledReason);
        Assert.Equal(Strings.Reason_NoLibrary, none.OrganizeDisabledReason);
        Assert.Equal(Strings.Reason_NoLibrary, none.UndoDisabledReason);
        Assert.Equal(Strings.Reason_NoLibrary, none.UndoZsoDisabledReason);

        _backend.Settings = new AppSettings(@"D:\Jogos");
        var vm = new SettingsViewModel(_backend, _dialogs, offScreen: InPlace);
        Pairs(vm);
        Assert.Equal("", vm.OrganizeDisabledReason);
        Assert.Equal(Strings.Reason_NoRenamesToUndo, vm.UndoDisabledReason);
        Assert.Equal(Strings.Reason_NoZsoToUndo, vm.UndoZsoDisabledReason);

        _backend.UndoCountValue = 2;
        _backend.ZsoUndoCountValue = 1;
        var raised = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        vm.PropertyChanged += (_, e) => raised.Enqueue(e.PropertyName);
        vm.Refresh();
        await vm.ZsoRefresh;
        Pairs(vm);
        Assert.Equal("", vm.UndoDisabledReason);
        Assert.Equal("", vm.UndoZsoDisabledReason);
        Assert.Contains(nameof(SettingsViewModel.UndoDisabledReason), raised);
        Assert.Contains(nameof(SettingsViewModel.UndoZsoDisabledReason), raised);

        // While a job runs, everything says to wait.
        _backend.PlanGate = new TaskCompletionSource();
        var running = vm.OrganizeLibraryCommand.ExecuteAsync(null);
        await Waiting.Until(() => _backend.PlanRequests.Count == 1);
        Pairs(vm);
        Assert.Equal(Strings.Reason_Busy, vm.ChooseLibraryDisabledReason);
        Assert.Equal(Strings.Reason_Busy, vm.OrganizeDisabledReason);
        Assert.Equal(Strings.Reason_Busy, vm.UndoDisabledReason);
        Assert.Equal(Strings.Reason_Busy, vm.UndoZsoDisabledReason);
        Assert.Equal(Strings.Reason_Busy, vm.DeleteZsoLeftoversDisabledReason);
        _backend.PlanGate.SetResult();
        await running;
        Pairs(vm);
    }

    [Fact]
    public void Choosing_library_folder_saves_it()
    {
        var vm = new SettingsViewModel(_backend, _dialogs);
        var raised = 0;
        vm.LibraryChanged += () => raised++;
        Assert.Null(vm.LibraryFolder);
        _dialogs.Folders.Enqueue(@"X:\Acervo");

        vm.ChooseLibraryCommand.Execute(null);

        Assert.Equal(@"X:\Acervo", vm.LibraryFolder);
        Assert.Equal([new AppSettings(@"X:\Acervo")], _backend.Saved);
        Assert.Equal(1, raised);
        Assert.Equal(@"X:\Acervo", new SettingsViewModel(_backend, _dialogs).LibraryFolder);
    }

    [Fact]
    public void Cancelling_the_folder_dialog_changes_nothing()
    {
        _backend.Settings = new AppSettings(@"D:\Antiga");
        var vm = new SettingsViewModel(_backend, _dialogs);
        var raised = 0;
        vm.LibraryChanged += () => raised++;
        _dialogs.Folders.Enqueue(null);

        vm.ChooseLibraryCommand.Execute(null);

        Assert.Equal(@"D:\Antiga", vm.LibraryFolder);
        Assert.Empty(_backend.Saved);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ChoosePs1SavesAndRaises()
    {
        _backend.Settings = new AppSettings(@"X:\Acervo");
        var vm = new SettingsViewModel(_backend, _dialogs);
        var raised = 0;
        vm.Ps1Changed += () => raised++;
        Assert.Null(vm.Ps1Folder);
        _dialogs.Folders.Enqueue(@"X:\Acervo PS1");

        vm.ChoosePs1Command.Execute(null);

        Assert.Equal(@"X:\Acervo PS1", vm.Ps1Folder);
        Assert.Equal([new AppSettings(@"X:\Acervo", @"X:\Acervo PS1")], _backend.Saved);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void ClearPs1()
    {
        _backend.Settings = new AppSettings(@"X:\Acervo", @"X:\Acervo PS1");
        var vm = new SettingsViewModel(_backend, _dialogs);
        var raised = 0;
        vm.Ps1Changed += () => raised++;

        vm.ClearPs1Command.Execute(null);

        Assert.Null(vm.Ps1Folder);
        Assert.Equal([new AppSettings(@"X:\Acervo", null)], _backend.Saved);
        Assert.Equal(1, raised);
    }

    // ---- Organizar nomes do acervo ----

    private const string Folder = @"X:\Acervo";

    private SettingsViewModel WithFolder()
    {
        _backend.Settings = new AppSettings(Folder);
        return new SettingsViewModel(_backend, _dialogs);
    }

    private static LibraryRename Rename(string from, string to) =>
        new($@"X:\Acervo\{from}", $@"X:\Acervo\{to}", "", "Código na frente");

    private static LibraryMove Moved(string from, string to) => new($@"X:\Acervo\{from}", $@"X:\Acervo\{to}");

    [Fact]
    public async Task Organize_refuses_with_a_pending_job()
    {
        _backend.Pending = new JobState("job-1", ClientPlanner.Build(new ClientChoices(ClientMode.KeepSome, ClientSample.Reading([ClientSample.Iso("SLUS_203.12", "Final Fantasy X")]))
        { Kept = new HashSet<string>(), Profile = ProfileId.Ps2ExFat }), JobStage.BackingUp, ClientSample.Root, DateTime.UtcNow);
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Equal("Há um pendrive sendo atualizado. Termine ou descarte esse trabalho antes de organizar o acervo.", vm.OrganizeMessage);
        Assert.Empty(_backend.PlanRequests);
        Assert.False(vm.IsOrganizing);
    }

    [Fact]
    public async Task Organize_says_when_all_names_are_standard()
    {
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Equal("Os nomes do acervo já estão no padrão.", vm.OrganizeMessage);
        Assert.Empty(_dialogs.LibraryNameWindows);
        Assert.Empty(_dialogs.Reports);
    }

    [Fact]
    public async Task Organize_with_only_skipped_files_reports_them()
    {
        _backend.LibraryPlan = new LibraryNamePlan([], [new LibrarySkip(@"X:\Acervo\x.iso", "Não achei o código do jogo.")]);
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.LibraryNameWindows);
        var report = Assert.Single(_dialogs.Reports);
        Assert.Contains("x.iso: Não achei o código do jogo.", report.Lines);
    }

    [Fact]
    public async Task Organize_shows_an_unreadable_folder_as_a_message()
    {
        _backend.PlanError = new DirectoryNotFoundException("A pasta do acervo não existe mais.");
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Organize_FolderUnreadable, vm.OrganizeMessage);
        Assert.False(vm.IsOrganizing);
    }

    [Fact]
    public async Task Organize_renames_only_the_checked_rows()
    {
        var first = Rename("a.iso", "SLUS_1.A.iso");
        var second = Rename("b.iso", "SLUS_2.B.iso");
        _backend.LibraryPlan = new LibraryNamePlan([first, second], []);
        _dialogs.OnLibraryNames = window => { window.Rows[1].Checked = false; return true; };
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        var call = Assert.Single(_backend.RenameCalls);
        Assert.Equal(Folder, call.Folder);
        Assert.Equal([first], call.Chosen);
    }

    [Fact]
    public async Task Organize_cancelled_renames_nothing()
    {
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso")], []);
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.LibraryNameWindows);
        Assert.Empty(_backend.RenameCalls);
        Assert.Empty(_dialogs.Reports);
        Assert.False(vm.IsOrganizing);
    }

    [Fact]
    public async Task Organize_warns_when_the_undo_of_another_folder_would_be_replaced()
    {
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso")], []);
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);
        Assert.Null(_dialogs.LibraryNameWindows[0].Warning);

        _backend.OtherUndo = true;
        await vm.OrganizeLibraryCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Organize_WarningOther, _dialogs.LibraryNameWindows[1].Warning);

        _backend.UndoCountValue = 1;
        _backend.OtherUndo = false;
        await vm.OrganizeLibraryCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Organize_Warning, _dialogs.LibraryNameWindows[2].Warning);
    }

    [Fact]
    public async Task Organize_reports_and_raises_LibraryRenamed()
    {
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso"), Rename("b.iso", "SLUS_2.B.iso")], []);
        _dialogs.OnLibraryNames = _ => true;
        _backend.RenameReport = new LibraryRenameReport([Moved("a.iso", "SLUS_1.A.iso")], ["b.iso: o arquivo está aberto."]);
        var vm = WithFolder();
        var raised = 0;
        vm.LibraryRenamed += () => raised++;
        _backend.UndoCountValue = 1;

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        var error = Assert.Single(_dialogs.Errors);
        Assert.Equal(Strings.Names_SomeFailed, error.What);
        Assert.Equal("1 jogo renomeado.", error.Safe);
        Assert.Equal("b.iso: o arquivo está aberto.", error.Details);
        Assert.Equal(1, raised);
        Assert.Equal(1, vm.UndoCount);
    }

    [Fact]
    public async Task Organize_says_when_no_game_was_renamed_and_does_not_raise()
    {
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso")], []);
        _dialogs.OnLibraryNames = _ => true;
        _backend.RenameReport = new LibraryRenameReport([], ["a.iso: o arquivo sumiu da pasta."]);
        var vm = WithFolder();
        var raised = 0;
        vm.LibraryRenamed += () => raised++;

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Equal("Nenhum jogo foi renomeado.", _dialogs.Errors[0].Safe);
        Assert.Equal("a.iso: o arquivo sumiu da pasta.", _dialogs.Errors[0].Details);
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task Organize_report_cuts_long_failure_lists()
    {
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso")], []);
        _dialogs.OnLibraryNames = _ => true;
        _backend.RenameReport = new LibraryRenameReport([Moved("a.iso", "SLUS_1.A.iso")],
            Enumerable.Range(1, 20).Select(i => $"jogo{i}: falhou.").ToList());
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        var error = _dialogs.Errors[0];
        var lines = error.Details.Split(Environment.NewLine);
        Assert.Equal(16, lines.Length);
        Assert.Equal("1 jogo renomeado.", error.Safe);
        Assert.Equal("jogo15: falhou.", lines[14]);
        Assert.Equal("e mais 5 jogos", lines[15]);
    }

    [Fact]
    public async Task Organize_clears_the_previous_message()
    {
        var vm = WithFolder();
        await vm.OrganizeLibraryCommand.ExecuteAsync(null);
        Assert.NotNull(vm.OrganizeMessage);
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso")], []);

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Null(vm.OrganizeMessage);
    }

    [Fact]
    public async Task Undo_asks_then_reports()
    {
        _backend.UndoCountValue = 2;
        _backend.UndoReport = new LibraryRenameReport([Moved("SLUS_1.A.iso", "a.iso"), Moved("SLUS_2.B.iso", "b.iso")], []);
        _dialogs.Answers.Enqueue(true);
        var vm = WithFolder();
        var raised = 0;
        vm.LibraryRenamed += () => raised++;
        _backend.UndoCountValue = 0;

        await vm.UndoLibraryCommand.ExecuteAsync(null);

        Assert.Equal(["Voltar os nomes de 2 jogos para como estavam antes da última organização?"], _dialogs.Questions);
        Assert.Equal([Folder], _backend.UndoCalls);
        var report = Assert.Single(_dialogs.Reports);
        Assert.Equal("Desfazer a organização", report.Title);
        Assert.Equal(["2 jogos voltaram ao nome antigo."], report.Lines);
        Assert.Equal(1, raised);
        Assert.Equal(0, vm.UndoCount);
    }

    [Fact]
    public async Task Undo_declined_changes_nothing()
    {
        _backend.UndoCountValue = 2;
        var vm = WithFolder();

        await vm.UndoLibraryCommand.ExecuteAsync(null);

        Assert.Empty(_backend.UndoCalls);
        Assert.Empty(_dialogs.Reports);
    }

    [Fact]
    public void Commands_are_off_without_a_library_folder()
    {
        _backend.UndoCountValue = 3;
        var vm = new SettingsViewModel(_backend, _dialogs);

        Assert.False(vm.OrganizeLibraryCommand.CanExecute(null));
        Assert.False(vm.UndoLibraryCommand.CanExecute(null));
    }

    [Fact]
    public void Undo_is_off_when_there_is_nothing_to_undo()
    {
        _backend.UndoCountValue = 0;
        var vm = WithFolder();

        Assert.True(vm.OrganizeLibraryCommand.CanExecute(null));
        Assert.False(vm.UndoLibraryCommand.CanExecute(null));

        _backend.UndoCountValue = 4;
        vm = WithFolder();
        Assert.True(vm.UndoLibraryCommand.CanExecute(null));
        Assert.Equal(4, vm.UndoCount);
    }

    [Fact]
    public async Task Commands_are_off_while_organizing()
    {
        _backend.PlanGate = new TaskCompletionSource();
        _backend.UndoCountValue = 1;
        var vm = WithFolder();

        var running = vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.True(vm.IsOrganizing);
        Assert.False(vm.OrganizeLibraryCommand.CanExecute(null));
        Assert.False(vm.UndoLibraryCommand.CanExecute(null));
        Assert.False(vm.ChooseLibraryCommand.CanExecute(null));

        _backend.PlanGate.SetResult();
        await running;
        Assert.False(vm.IsOrganizing);
        Assert.True(vm.ChooseLibraryCommand.CanExecute(null));
    }

    [Fact]
    public async Task Window_warns_when_a_previous_undo_exists()
    {
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso")],
            [new LibrarySkip(@"X:\Acervo\x.iso", "Não achei o código do jogo.")]);
        _backend.UndoCountValue = 3;
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        var window = Assert.Single(_dialogs.LibraryNameWindows);
        Assert.Equal("Organizar de novo substitui o \"Desfazer\" da vez anterior.", window.Warning);
        Assert.Equal(["x.iso: Não achei o código do jogo."], window.SkippedLines);
        Assert.Equal("Ficam como estão:", window.SkippedTitle);
    }

    [Fact]
    public async Task Window_has_no_warning_without_a_previous_undo()
    {
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso")], []);
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        var window = Assert.Single(_dialogs.LibraryNameWindows);
        Assert.Null(window.Warning);
        Assert.Empty(window.SkippedLines);
        var row = Assert.Single(window.Rows);
        Assert.True(row.Checked);
        Assert.Equal("a.iso", row.CurrentName);
        Assert.Equal("SLUS_1.A.iso", row.ProposedName);
    }

    private const string ClientBusyText = "A tela Atualizar pendrive está no meio de um pendrive. Termine o trabalho ou clique em \"Novo trabalho\" lá antes de organizar o acervo.";

    [Fact]
    public async Task Organize_and_undo_refuse_while_the_client_screen_is_busy()
    {
        _backend.LibraryPlan = new LibraryNamePlan([Rename("a.iso", "SLUS_1.A.iso")], []);
        _backend.UndoCountValue = 1;
        var vm = WithFolder();
        vm.ClientBusy = () => true;

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Equal(ClientBusyText, vm.OrganizeMessage);
        Assert.Empty(_backend.PlanRequests);
        Assert.False(vm.IsOrganizing);

        _dialogs.Answers.Enqueue(true);
        await vm.UndoLibraryCommand.ExecuteAsync(null);

        Assert.Equal(ClientBusyText, vm.OrganizeMessage);
        Assert.Empty(_backend.UndoCalls);
        Assert.Empty(_dialogs.Questions);
    }

    [Fact]
    public async Task Organize_shows_a_generic_line_when_the_folder_cannot_be_accessed()
    {
        _backend.PlanError = new UnauthorizedAccessException("Access to the path is denied.");
        var vm = WithFolder();

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.StartsWith(Strings.Organize_FolderUnreadable, vm.OrganizeMessage);
        Assert.DoesNotContain("Access to the path", vm.OrganizeMessage);
        Assert.False(vm.IsOrganizing);
    }

    [Fact]
    public void Settings_box_saves_check_app_updates()
    {
        var vm = new SettingsViewModel(_backend, _dialogs);
        Assert.True(vm.CheckAppUpdates);

        vm.CheckAppUpdates = false;

        Assert.Equal([new AppSettings(null, null, false)], _backend.Saved);
        Assert.False(new SettingsViewModel(_backend, _dialogs).CheckAppUpdates);
        vm.CheckAppUpdates = true;
        Assert.True(_backend.LoadSettings().CheckAppUpdates);
    }

    [Fact]
    public void Check_what_was_written_box_starts_on_saves_at_once_and_says_why_it_matters()
    {
        _backend.Settings = new AppSettings(@"D:\Jogos", null, false);
        var vm = new SettingsViewModel(_backend, _dialogs);
        Assert.True(vm.VerifyWrites);

        var raised = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        vm.PropertyChanged += (_, e) => raised.Enqueue(e.PropertyName);
        vm.VerifyWrites = false;

        Assert.Contains(nameof(SettingsViewModel.VerifyWrites), raised);
        Assert.Equal(new AppSettings(@"D:\Jogos", null, false) { SkipWriteCheck = true }, _backend.LoadSettings());
        Assert.False(new SettingsViewModel(_backend, _dialogs).VerifyWrites);

        vm.VerifyWrites = true;
        Assert.False(_backend.LoadSettings().SkipWriteCheck);

        Assert.Contains("recomendado", Strings.Settings_VerifyWrites);
        Assert.Contains("trava no PS2", Strings.Settings_VerifyWritesHint);
    }

    [Fact]
    public void Newest_apps_box_starts_off_and_saves_at_once_keeping_the_other_settings()
    {
        _backend.Settings = new AppSettings(@"D:\Jogos", null, false);
        var vm = new SettingsViewModel(_backend, _dialogs);
        Assert.False(vm.NewestApps);

        // The count of ZSO files is read in the background and raises its own changes from another thread: a plain list
        // lost an item now and then (seen on the build server).
        var raised = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        vm.PropertyChanged += (_, e) => raised.Enqueue(e.PropertyName);
        vm.NewestApps = true;

        Assert.Contains(nameof(SettingsViewModel.NewestApps), raised);
        Assert.Equal(new AppSettings(@"D:\Jogos", null, false, true), _backend.LoadSettings());
        Assert.True(new SettingsViewModel(_backend, _dialogs).NewestApps);

        vm.NewestApps = false;
        Assert.False(_backend.LoadSettings().NewestApps);
    }

    [Fact]
    public void The_messages_of_the_apps_name_the_box_as_the_screen_shows_it()
    {
        // The Core sends the user to this box by name; the label of the screen must begin with it.
        Assert.StartsWith(PS2Kit.Core.Apps.AppDownloader.NewestOptionName, Strings.Settings_NewestApps);
        Assert.Contains("ainda não testada", Strings.Settings_NewestApps);
    }
}
