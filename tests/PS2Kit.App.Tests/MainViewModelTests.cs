using System.Xml.Linq;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Library;
using PS2Kit.Core.Settings;
using static PS2Kit.App.Tests.Fakes.ClientSample;

namespace PS2Kit.App.Tests;

/// <summary>
/// The window's rules: the shared drive box, what locks it, the start page and the names of the screens. Only fakes: no
/// disk of this PC is read.
/// </summary>
public sealed class MainViewModelTests
{
    private const long Gib = 1024L * 1024 * 1024;
    private const string InUse = "O pendrive está em uso em Atualizar pendrive. Termine o trabalho ou use Novo trabalho para trocar.";

    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeClientBackend _client = new();
    private readonly FakeGamesBackend _games = new();
    private readonly FakeAppsBackend _apps = new();
    private readonly FakeThemesBackend _themes = new();

    private static PS2Kit.Core.Library.LibraryGame Game(string path, string name) =>
        new(path, name, Gib, DateTime.UtcNow, new PS2Kit.Core.Games.GameCode("SLUS_203.12"), PS2Kit.Core.Games.DiscMedia.DVD, null);

    private MainViewModel Main(IShellService? shell = null)
    {
        _drives.Drives.Add(new DriveChoice(Root, "PS2", "exFAT", 10 * Gib, 32 * Gib, false));
        _drives.Targets[Root] = Target();
        _client.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]);
        _client.Disk = new StickDisk(new DiskChoice(FakeFormat.Disk(4, volumes: FakeFormat.Volume(Root)), _ => DriveType.Removable), null);
        _client.Settings = new AppSettings(@"C:\acervo-de-teste");
        _client.Library = [];
        _client.BackupDrives = [];
        return new MainViewModel(new DriveViewModel(_drives, _dialogs),
            new GamesViewModel(_games, new FakeArtService(), _drives, _dialogs), FakeFormat.Screen(_dialogs),
            new ClientViewModel(_client, new FakeArtService(), _dialogs), new SettingsViewModel(_client, _dialogs, shell, offScreen: work => { work(); return Task.CompletedTask; }),
            new AppsViewModel(_apps, _dialogs, () => false), new ThemesViewModel(_themes, _dialogs));
    }

    [Fact]
    public async Task Choosing_the_ps1_folder_reloads_the_library_of_step_3()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        await main.Client.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Choose, main.Client.Step);
        Assert.Empty(_client.Ps1Loads);
        Assert.False(main.Client.ShowFilter);

        _dialogs.Folders.Enqueue(@"C:\jogos-ps1-de-teste");
        main.Settings.ChoosePs1Command.Execute(null);

        Assert.Equal([@"C:\jogos-ps1-de-teste"], _client.Ps1Loads);
        Assert.True(main.Client.ShowFilter);
    }

    [Fact]
    public void Opening_settings_recounts_the_zso_of_the_library()
    {
        var main = Main();
        Assert.Equal("Não há jogos em ZSO no acervo.", main.Settings.ZsoCountText);
        _client.ZsoCount = 2;
        _client.ZsoLeftovers = [@"C:\acervo-de-teste\Jogo.iso.part"];

        main.IsSettingsPage = true;

        Assert.Equal("2 jogos em ZSO no acervo.", main.Settings.ZsoCountText);
        Assert.NotNull(main.Settings.ZsoLeftoversText);
    }

    [Fact]
    public async Task Organizing_locks_client_and_games()
    {
        var main = Main();
        _client.PlanGate = new TaskCompletionSource();
        Assert.False(main.Client.IsLocked);
        Assert.False(main.Games.IsLocked);

        var running = main.Settings.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.True(main.Settings.IsOrganizing);
        Assert.True(main.Client.IsLocked);
        Assert.True(main.Games.IsLocked);

        _client.PlanGate.SetResult();
        await running;

        Assert.False(main.Client.IsLocked);
        Assert.False(main.Games.IsLocked);
    }

    [Fact]
    public async Task Locks_WhenClientHoldsStick()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.Equal(ClientStep.Read, main.Client.Step);
        Assert.False(main.Client.HoldsStick);
        Assert.False(main.Drive.IsLocked);
        Assert.False(main.Games.IsLocked);
        Assert.Null(main.Drive.LockedText);

        await main.Client.NextCommand.ExecuteAsync(null);

        Assert.Equal(ClientStep.Choose, main.Client.Step);
        Assert.True(main.Client.HoldsStick);
        Assert.True(main.Drive.IsLocked);
        Assert.True(main.Games.IsLocked);
        Assert.Equal(InUse, main.Drive.LockedText);
        Assert.Equal(InUse, main.Games.LockNotice);

        main.Client.BackCommand.Execute(null);   // back to the first step: the stick is free again

        Assert.Equal(ClientStep.Read, main.Client.Step);
        Assert.False(main.Drive.IsLocked);
        Assert.False(main.Games.IsLocked);
        Assert.Null(main.Drive.LockedText);
    }

    [Fact]
    public async Task Panel_work_locks_the_drive_box()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.False(main.Drive.IsLocked);
        _games.FillGate = new TaskCompletionSource();

        var running = main.Games.FillArtCommand.ExecuteAsync(null);

        Assert.True(main.Games.IsPanelBusy);
        Assert.True(main.Drive.IsLocked);
        _games.FillGate.SetResult();
        await running;
        Assert.False(main.Drive.IsLocked);
    }

    [Fact]
    public async Task Apps_page_opens_and_reads()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        _apps.Reads.Clear();

        main.IsAppsPage = true;
        await main.AppsOpening;

        Assert.Same(main.Apps, main.CurrentPage);
        Assert.True(main.IsAppsPage);
        Assert.Equal([(Root, false, false)], _apps.Reads);
    }

    /// <summary>Found by opening the program: Jogos reads the new drive first and locks the other tabs, whose reading was dropped.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Choosing_a_drive_with_the_tab_open_fills_it(bool apps)
    {
        var main = Main();
        _apps.Snapshot = new AppsSnapshot([new StickApp("OPL", Path.Combine(Root, "APPS", "OPL"), "OPL.ELF", AppState.OwnApp, null, null, null, null, null)], [], null);
        if (apps) main.IsAppsPage = true;
        else main.IsThemesPage = true;
        await main.Drive.RefreshAsync();
        _apps.Reads.Clear();
        _games.OnScan = () => Thread.Sleep(200);   // a real stick is slower than the fake one
        var before = _themes.Reads;

        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        for (var i = 0; i < 200 && (apps ? _apps.Reads.Count : _themes.Reads - before) == 0; i++) await Task.Delay(10);

        if (apps) { Assert.Single(_apps.Reads); Assert.Single(main.Apps.OnStick); }
        else Assert.Equal(before + 1, _themes.Reads);
        Assert.False(main.Drive.IsLocked);
    }

    [Fact]
    public async Task Apps_busy_locks_the_other_tabs_and_the_drive()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.False(main.Drive.IsLocked);
        _apps.InstallGate = new TaskCompletionSource();

        var running = main.Apps.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(
            new AppRecipe("opl", AppKind.App, "OPL", "r", "g", "OPL", "OPL.ELF", null, "OPL.ELF", null, null, null, null, null, ["OPL.ELF"], null),
            false, null)));

        Assert.True(main.Apps.IsBusy);
        Assert.True(main.Drive.IsLocked);
        Assert.True(main.Games.IsLocked);
        Assert.True(main.Client.IsLocked);
        Assert.True(main.FormatPage.IsLocked);
        _apps.InstallGate.SetResult();
        await running;
        Assert.False(main.Drive.IsLocked);
        Assert.False(main.Games.IsLocked);
        Assert.False(main.Client.IsLocked);
        Assert.False(main.FormatPage.IsLocked);
    }

    [Fact]
    public async Task Games_busy_locks_apps()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.False(main.Apps.IsLocked);
        _games.FillGate = new TaskCompletionSource();

        var running = main.Games.FillArtCommand.ExecuteAsync(null);

        Assert.True(main.Apps.IsLocked);
        Assert.Equal(Strings.Games_WaitForPanel, main.Apps.LockedText);
        _games.FillGate.SetResult();
        await running;
        Assert.False(main.Apps.IsLocked);
    }

    [Fact]
    public async Task Organizing_locks_apps()
    {
        var main = Main();
        _client.PlanGate = new TaskCompletionSource();

        var running = main.Settings.OrganizeLibraryCommand.ExecuteAsync(null);   // organizing the library locks the others

        Assert.True(main.Apps.IsLocked);
        _client.PlanGate.SetResult();
        await running;
        Assert.False(main.Apps.IsLocked);
    }

    private async Task InstallAppAsync(MainViewModel main)
    {
        main.IsAppsPage = true;
        await main.AppsOpening;
        await main.Apps.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(
            new AppRecipe("opl", AppKind.App, "OPL", "r", "g", "OPL", "OPL.ELF", null, "OPL.ELF", null, null, null, null, null, ["OPL.ELF"], null),
            false, null)));
    }

    [Fact]
    public async Task Back_on_step_1_the_update_tab_reads_the_stick_again_after_another_tab_wrote_on_it()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.Single(_client.Reads);
        var before = main.Client.Summary;

        await InstallAppAsync(main);
        _client.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X"), Iso("SLUS_209.46", "Kingdom Hearts")]);
        main.IsClientPage = true;
        await main.ClientOpening;

        Assert.Equal(2, _client.Reads.Count);
        Assert.NotEqual(before, main.Client.Summary);
    }

    [Fact]
    public async Task Games_copied_by_the_games_tab_make_step_1_read_the_stick_again()
    {
        var main = await MainWithGameAsync();
        main.IsGamesPage = true;
        _games.ToPrepare.Add(Sample.Pending("Novo", "SLES_500.10"));
        await main.Games.AddPathsAsync([@"C:\isos"]);
        await main.Games.AddToDriveCommand.ExecuteAsync(null);
        var reads = _client.Reads.Count;

        main.IsClientPage = true;
        await main.ClientOpening;

        Assert.Equal(reads + 1, _client.Reads.Count);
    }

    [Fact]
    public async Task Back_on_step_1_without_writes_the_update_tab_does_not_read_again()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        main.IsGamesPage = true;
        main.IsClientPage = true;
        await main.ClientOpening;

        Assert.Single(_client.Reads);
    }

    [Fact]
    public async Task On_step_3_no_tab_can_write_on_the_stick_so_the_space_count_cannot_go_stale()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        await main.Client.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Choose, main.Client.Step);

        Assert.True(main.Games.IsLocked);
        Assert.True(main.Apps.IsLocked);
        Assert.True(main.Themes.IsLocked);
        Assert.True(main.Drive.IsLocked);

        main.IsGamesPage = true;
        main.IsClientPage = true;
        await main.ClientOpening;
        Assert.Equal(ClientStep.Choose, main.Client.Step);   // the choices stay
        Assert.Single(_client.Reads);
    }

    [Fact]
    public async Task Client_holding_the_stick_locks_apps_with_its_text()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.False(main.Apps.IsLocked);

        await main.Client.NextCommand.ExecuteAsync(null);

        Assert.True(main.Client.HoldsStick);
        Assert.True(main.Apps.IsLocked);
        Assert.Equal(InUse, main.Apps.LockNotice);
        main.Client.BackCommand.Execute(null);
        Assert.False(main.Apps.IsLocked);
        Assert.Null(main.Apps.LockedText);
    }

    [Fact]
    public async Task Closing_during_an_apps_write_asks_and_the_other_tabs_are_told()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        _apps.InstallGate = new TaskCompletionSource();
        Assert.True(main.AllowsClosing(_ => throw new InvalidOperationException("não devia perguntar"), _ => { }));

        var running = main.Apps.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(
            new AppRecipe("opl", AppKind.App, "OPL", "r", "g", "OPL", "OPL.ELF", null, "OPL.ELF", null, null, null, null, null, ["OPL.ELF"], null),
            false, null)));

        Assert.Equal(Strings.Main_AppsNotice, main.BusyNotice);   // the open page is the update screen.s
        main.IsAppsPage = true;
        Assert.Null(main.BusyNotice);
        List<string> asked = [];
        Assert.False(main.AllowsClosing(q => { asked.Add(q); return false; }, _ => { }));
        Assert.Equal([Strings.Main_CloseWhileAppsWork], asked);
        Assert.True(main.AllowsClosing(_ => true, _ => { }));

        _apps.InstallGate.SetResult();
        await running;
        Assert.True(main.AllowsClosing(_ => throw new InvalidOperationException("não devia perguntar"), _ => { }));
    }

    [Fact]
    public async Task Putting_a_theme_holds_the_stick_and_closing_asks()
    {
        var theme = new PS2Kit.Core.Themes.CatalogTheme("PS5", null, null, "", "", true, null, null, "ps5.zip", 1, new string('a', 64),
            new Uri("https://themelabps.pages.dev/a.zip"), null, null);
        _themes.List = [theme];
        _themes.DownloadGate = new TaskCompletionSource();
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.Equal(0, _themes.ListCalls);
        main.IsThemesPage = true;
        Assert.Single(main.Themes.FanThemes);

        var running = main.Themes.InstallCommand.ExecuteAsync(main.Themes.FanThemes[0]);

        Assert.True(main.Apps.IsLocked && main.Games.IsLocked && main.Client.IsLocked && main.FormatPage.IsLocked && main.Drive.IsLocked);
        Assert.False(main.Themes.IsLocked);
        Assert.Equal(Strings.Games_WaitForPanel, main.Apps.LockNotice);
        Assert.Null(main.BusyNotice);
        main.IsGamesPage = true;
        Assert.Equal(Strings.Main_ThemesNotice, main.BusyNotice);
        List<string> asked = [];
        Assert.False(main.AllowsClosing(q => { asked.Add(q); return false; }, _ => { }));
        Assert.Equal([Strings.Main_CloseWhileThemesWork], asked);

        _themes.DownloadGate.SetResult();
        await running;
        Assert.False(main.Apps.IsLocked || main.Games.IsLocked || main.Drive.IsLocked);
        Assert.Null(main.BusyNotice);
        Assert.Equal(["PS5 1080i"], _themes.Installs.Select(i => i.Name));
    }

    [Fact]
    public async Task Apps_working_locks_the_themes_tab()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        _apps.ReadGate = new TaskCompletionSource();
        main.IsAppsPage = true;
        Assert.True(main.Themes.IsLocked);
        Assert.Equal(Strings.Games_WaitForPanel, main.Themes.LockNotice);
        _apps.ReadGate.SetResult();
        await main.AppsOpening;
        Assert.False(main.Themes.IsLocked);
    }

    // E-14: what the window starts and does not wait for reports its failure at once.
    [Fact]
    public async Task A_task_nobody_waits_for_reports_its_failure_at_once()
    {
        var main = Main();
        List<Exception> reported = [];
        main.ReportUnexpected = reported.Add;

        await main.ObserveAsync(Task.FromException(new InvalidOperationException("marca-tarefa-solta")));
        Assert.Equal("marca-tarefa-solta", Assert.Single(reported).Message);

        await main.ObserveAsync(Task.FromCanceled(new CancellationToken(true)));
        await main.ObserveAsync(Task.CompletedTask);
        Assert.Single(reported);

        main.ReportUnexpected = null;   // nobody to tell: at least the record
        await main.ObserveAsync(Task.FromException(new InvalidOperationException("marca-tarefa-so-registro")));
        Assert.Contains("marca-tarefa-so-registro", TestErrorLog.Read());
    }

    // ---- E-02: closing in the middle of a job that writes

    private async Task<MainViewModel> MainWithGameAsync()
    {
        _games.OnDrive.Add(new PS2Kit.Core.Drive.InstalledGame(new PS2Kit.Core.Games.GameCode("SLUS_203.12"), "Alpha",
            PS2Kit.Core.Drive.GameStorage.IsoDvd, Path.Combine(Root, "DVD", "SLUS_203.12.Alpha.iso"), Gib, []));
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        Assert.Single(main.Games.Installed);
        return main;
    }

    private static readonly Func<string, bool> NoQuestion = _ => throw new InvalidOperationException("não devia perguntar");

    [Fact]
    public async Task Closing_during_a_conversion_on_the_stick_cancels_it_and_waits_for_the_cleanup()
    {
        var main = await MainWithGameAsync();
        var started = new TaskCompletionSource();
        _games.OnConvert = async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return null!;
        };
        _dialogs.Answers.Enqueue(true);
        Assert.Null(main.CloseStopQuestion);

        var run = main.Games.ConvertGamesAsync([main.Games.Installed[0]]);
        await started.Task;

        Assert.Equal(Strings.Main_CloseWhileConverting, main.CloseStopQuestion);
        Assert.True(main.AllowsClosing(NoQuestion, _ => { }));   // the question is the one above, asked by the window
        await main.StopForClosingAsync();

        Assert.False(main.Games.IsConverting);
        Assert.False(main.Games.IsPanelBusy);
        Assert.Null(main.CloseStopQuestion);
        await run;
        Assert.Empty(_dialogs.Errors);    // the program is closing: no summary window on the way out
        Assert.Empty(_dialogs.Reports);
        Assert.EndsWith(".iso", main.Games.Installed[0].Model.Path);
    }

    [Fact]
    public async Task Closing_during_a_copy_still_asks_the_copy_question()
    {
        var main = await MainWithGameAsync();
        _games.ToPrepare.Add(Sample.Pending("Novo", "SLES_500.10"));
        _games.AddGate = new TaskCompletionSource();
        await main.Games.AddPathsAsync([@"C:\isos"]);
        var run = main.Games.AddToDriveCommand.ExecuteAsync(null);
        await Waiting.Until(() => main.Games.IsAdding);

        Assert.Equal(Strings.Main_CloseWhileCopying, main.CloseStopQuestion);
        await main.StopForClosingAsync();
        Assert.False(main.Games.IsAdding);
        await run;
    }

    [Fact]
    public async Task Closing_while_the_covers_are_downloaded_asks_first()
    {
        var main = await MainWithGameAsync();
        _games.FillGate = new TaskCompletionSource();
        var run = main.Games.FillArtCommand.ExecuteAsync(null);
        await Waiting.Until(() => _games.Fills.Count == 1);
        Assert.True(main.Games.IsFilling);

        List<string> asked = [];
        Assert.False(main.AllowsClosing(q => { asked.Add(q); return false; }, _ => { }));
        Assert.Equal([Strings.Main_CloseWhileGamesWork], asked);
        Assert.True(main.AllowsClosing(_ => true, _ => { }));
        Assert.Null(main.CloseStopQuestion);

        _games.FillGate.SetResult();
        await run;
        Assert.True(main.AllowsClosing(NoQuestion, _ => { }));
    }

    [Fact]
    public async Task Closing_while_a_panel_action_writes_on_the_stick_asks_first()
    {
        var main = await MainWithGameAsync();
        main.Games.IsPanelBusy = true;   // rename, delete, leftovers, memory card: every one of them sets it while it writes
        List<string> asked = [];
        Assert.False(main.AllowsClosing(q => { asked.Add(q); return false; }, _ => { }));
        Assert.Equal([Strings.Main_CloseWhileGamesWork], asked);
        main.Games.IsPanelBusy = false;
        Assert.True(main.AllowsClosing(NoQuestion, _ => { }));
    }

    [Fact]
    public async Task Closing_while_the_library_is_organized_asks_first()
    {
        var main = Main();
        _client.PlanGate = new TaskCompletionSource();
        var run = main.Settings.OrganizeLibraryCommand.ExecuteAsync(null);
        await Waiting.Until(() => _client.PlanRequests.Count == 1);
        Assert.True(main.Settings.IsOrganizing);

        List<string> asked = [];
        Assert.False(main.AllowsClosing(q => { asked.Add(q); return false; }, _ => { }));
        Assert.Equal([Strings.Main_CloseWhileLibraryWork], asked);
        Assert.True(main.AllowsClosing(_ => true, _ => { }));
        Assert.Null(main.CloseStopQuestion);

        _client.PlanGate.SetResult();
        await run;
        Assert.True(main.AllowsClosing(NoQuestion, _ => { }));
    }

    [Fact]
    public async Task Closing_during_a_conversion_of_the_library_cancels_it_and_waits()
    {
        var main = Main();
        _client.ZsoCount = 1;
        _client.ZsoPlan = [new LibraryZso(@"C:\acervo-de-teste\Jogo.zso", "Jogo", Gib, Gib, null)];
        _client.ZsoGate = new TaskCompletionSource();
        _dialogs.OnLibraryZsos = _ => true;
        var run = main.Settings.ConvertZsoCommand.ExecuteAsync(null);
        await Waiting.Until(() => _client.ZsoConverts.Count == 1 && main.Settings.IsConvertingZso);

        Assert.Equal(Strings.Main_CloseWhileConverting, main.CloseStopQuestion);
        Assert.True(main.AllowsClosing(NoQuestion, _ => { }));
        await main.StopForClosingAsync();

        Assert.True(_client.ZsoToken.IsCancellationRequested);
        Assert.False(main.Settings.IsOrganizing);
        Assert.Null(main.CloseStopQuestion);
        await run;
        Assert.Empty(_dialogs.Reports);   // closing: no summary, no question about the Recycle Bin
        Assert.Empty(_dialogs.Errors);
        Assert.Empty(_dialogs.Questions);
    }

    [Fact]
    public async Task A_plain_apps_read_does_not_hold_the_window()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        _apps.ReadGate = new TaskCompletionSource();

        var reading = main.Apps.CheckNowCommand.ExecuteAsync(null);

        Assert.True(main.Apps.IsBusy);
        Assert.True(main.AllowsClosing(_ => throw new InvalidOperationException("não devia perguntar"), _ => { }));
        _apps.ReadGate.SetResult();
        await reading;
    }

    [Fact]
    public async Task Drive_change_reaches_apps()
    {
        var main = Main();
        Assert.Same(main.Drive, main.Apps.DriveBar);
        await main.Drive.RefreshAsync();

        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        Assert.Equal(Root, main.Apps.Target?.Root);
        await main.Drive.SelectAsync(null);
        Assert.Null(main.Apps.Target);
    }

    [Fact]
    public async Task Drive_changes_do_not_read_the_apps_until_the_tab_was_opened()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        Assert.Empty(_apps.Reads);          // nothing was read, so no other tab was locked or its banner flipped
        Assert.False(main.Apps.IsBusy);

        main.IsAppsPage = true;
        await main.AppsOpening;
        Assert.Single(_apps.Reads);
    }

    [Fact]
    public async Task SelectionShared()
    {
        var main = Main();
        Assert.Same(main.Drive, main.Games.DriveBar);
        Assert.Same(main.Drive, main.Client.DriveBar);
        await main.Drive.RefreshAsync();

        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        Assert.Equal(Root, main.Games.Target?.Root);
        Assert.Equal(Root, main.Client.Target?.Root);
        Assert.Contains(Root, main.CurrentDriveText);

        await main.Drive.SelectAsync(null);

        Assert.Null(main.Games.Target);
        Assert.Null(main.Client.Target);
    }

    [Fact]
    public async Task OpenInExplorer_NeedsSelection()
    {
        var main = Main();
        Assert.False(main.Drive.OpenInExplorerCommand.CanExecute(null));
        main.Drive.OpenInExplorerCommand.Execute(null);
        Assert.Empty(_dialogs.OpenedFolders);

        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        Assert.True(main.Drive.OpenInExplorerCommand.CanExecute(null));
        main.Drive.OpenInExplorerCommand.Execute(null);
        Assert.Equal([Root], _dialogs.OpenedFolders);
    }

    [Fact]
    public void StartPage_IsClient()
    {
        var main = Main();
        Assert.Same(main.Client, main.CurrentPage);
        Assert.True(main.IsClientPage);
    }

    [Fact]
    public void Strings_TabRenamed()
    {
        Assert.Equal("Atualizar pendrive", Strings.Nav_Client);
        Assert.Equal("Atualizar pendrive", Strings.Client_Title);
        var values = XDocument.Load(ResxPath()).Root!.Elements("data").Select(d => (string?)d.Element("value") ?? "").ToList();
        Assert.NotEmpty(values);
        Assert.DoesNotContain(values, v => v.Contains("cliente", StringComparison.OrdinalIgnoreCase));   // the texts speak to whoever uses the program
    }

    private static string ResxPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "src", "PS2Kit.App", "Strings.resx");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("Strings.resx não encontrado a partir da pasta dos testes.");
    }

    [Fact]
    public async Task Organizing_makes_the_client_read_the_library_again_with_the_new_paths()
    {
        var main = Main();
        _client.Library = [Game(@"C:cervo-de-teste\Final Fantasy X.iso", "Final Fantasy X")];
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        await main.Client.NextCommand.ExecuteAsync(null);   // step 3: the library is read and cached
        main.Client.BackCommand.Execute(null);              // the stick is free again, the cache stays
        Assert.Single(_client.LibraryLoads);

        var from = @"C:cervo-de-teste\Final Fantasy X.iso";
        var to = @"C:cervo-de-teste\SLUS_203.12.Final Fantasy X.iso";
        _client.LibraryPlan = new LibraryNamePlan([new LibraryRename(from, to, "", "teste")], []);
        _dialogs.OnLibraryNames = _ => true;
        _client.RenameReport = new LibraryRenameReport([new LibraryMove(from, to)], []);
        _client.Library = [Game(to, "SLUS_203.12.Final Fantasy X")];
        await main.Settings.OrganizeLibraryCommand.ExecuteAsync(null);

        await main.Client.NextCommand.ExecuteAsync(null);

        Assert.Equal(2, _client.LibraryLoads.Count);
        Assert.Equal("SLUS_203.12.Final Fantasy X", Assert.Single(main.Client.Results).Name);
    }

    [Fact]
    public async Task Organizing_is_refused_while_the_client_holds_the_stick()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        await main.Client.NextCommand.ExecuteAsync(null);
        Assert.True(main.Client.HoldsStick);

        await main.Settings.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.Empty(_client.PlanRequests);
        Assert.StartsWith("A tela Atualizar pendrive está no meio de um pendrive.", main.Settings.OrganizeMessage);
    }

    [Fact]
    public async Task Organizing_locks_the_format_screen()
    {
        var main = Main();
        _client.PlanGate = new TaskCompletionSource();
        Assert.False(main.FormatPage.IsLocked);

        var running = main.Settings.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.True(main.FormatPage.IsLocked);
        _client.PlanGate.SetResult();
        await running;
        Assert.False(main.FormatPage.IsLocked);
    }

    [Fact]
    public async Task Organizing_the_library_says_why_the_other_screens_wait()
    {
        var main = Main();
        _client.PlanGate = new TaskCompletionSource();
        var changed = new List<string?>();
        main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        var running = main.Settings.OrganizeLibraryCommand.ExecuteAsync(null);

        Assert.True(main.FormatPage.IsLocked);
        Assert.Equal(Strings.Games_WaitForLibrary, main.Games.LockNotice);
        Assert.Equal(Strings.Games_WaitForLibrary, main.Apps.LockNotice);
        Assert.Equal(Strings.Games_WaitForLibrary, main.FormatLockNotice);
        Assert.Equal(Strings.Main_LibraryNotice, main.BusyNotice);
        Assert.Contains(nameof(MainViewModel.BusyNotice), changed);
        Assert.Contains(nameof(MainViewModel.FormatLockNotice), changed);
        main.IsSettingsPage = true;
        Assert.Null(main.BusyNotice);   // the Configurações screen shows its own progress
        main.IsGamesPage = true;

        _client.PlanGate.SetResult();
        await running;

        Assert.Null(main.BusyNotice);
        Assert.Null(main.Games.LockNotice);
    }

    // ---- versão nova ----

    [Fact]
    public async Task New_version_shows_the_strip_and_its_button_opens_the_release_page()
    {
        var shell = new FakeShell();
        var main = Main(shell);
        var asked = new List<string>();
        main.FindNewerVersion = v => { asked.Add(v); return Task.FromResult<Version?>(new Version(9, 1, 0)); };
        Assert.Null(main.UpdateText);
        Assert.False(main.SeeUpdateCommand.CanExecute(null));

        await main.LookForUpdateAsync();

        Assert.Equal([AppInfo.Version], asked);
        Assert.Equal($"Há uma versão nova do PS2 Kit: 9.1.0. Você está usando a {AppInfo.Version}.", main.UpdateText);
        main.SeeUpdateCommand.Execute(null);
        Assert.Equal(["https://ps2kit.pages.dev/atualizar/"], shell.Pages);

        main.HideUpdateCommand.Execute(null);
        Assert.Null(main.UpdateText);
    }

    [Fact]
    public async Task No_new_version_shows_nothing()
    {
        var main = Main();
        main.FindNewerVersion = _ => Task.FromResult<Version?>(null);
        await main.LookForUpdateAsync();
        Assert.Null(main.UpdateText);
    }

    [Fact]
    public async Task With_the_box_off_nothing_is_asked_and_turning_it_off_hides_the_strip()
    {
        var main = Main();
        var asked = 0;
        main.FindNewerVersion = _ => { asked++; return Task.FromResult<Version?>(new Version(9, 1, 0)); };
        await main.LookForUpdateAsync();
        Assert.NotNull(main.UpdateText);

        main.Settings.CheckProgramUpdates = false;

        Assert.Null(main.UpdateText);
        Assert.False(_client.LoadSettings().CheckProgramUpdates);
        await main.LookForUpdateAsync();
        Assert.Equal(1, asked);
        Assert.Null(main.UpdateText);
    }

    [Fact]
    public void Update_strip_takes_no_room_until_there_is_a_version() => Ui.Run(async () =>
    {
        var main = Main();
        main.FindNewerVersion = _ => Task.FromResult<Version?>(new Version(9, 1, 0));
        var window = new MainWindow { DataContext = main };
        var strip = (System.Windows.Controls.Border)window.FindName("UpdateStrip")!;
        var content = (System.Windows.FrameworkElement)window.Content;
        window.Content = null;
        content.DataContext = main;
        Ui.Host(content, 984, 521);
        await Ui.Settle();
        Assert.False(strip.IsVisible);

        await main.LookForUpdateAsync();
        await Ui.Settle();

        Assert.True(strip.IsVisible);
        var buttons = Ui.All<System.Windows.Controls.Button>(strip).ToList();
        Assert.Equal([Strings.Update_Later, Strings.Update_See], buttons.Select(b => b.Content));
        Assert.All(buttons, b => Assert.True(b.IsEnabled));
        Assert.InRange(strip.ActualHeight, 20, 70);
    });

    private sealed class FakeShell : IShellService
    {
        public List<string> Pages { get; } = [];
        public void OpenFolder(string path) { }
        public void OpenPage(string url) => Pages.Add(url);
    }
}
