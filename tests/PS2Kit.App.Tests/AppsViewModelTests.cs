using PS2Kit.App.Progress;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>The "Apps" tab: list, install, update, remove, "App do computador" and the OPL kit. Fakes only: no disk, no internet, no windows.</summary>
public sealed class AppsViewModelTests
{
    // Never created: the fakes answer for the drive, so no real drive is touched.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-apps-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly string OtherRoot = Path.Combine(Path.GetTempPath(), "ps2kit-apps-tests-other-" + Guid.NewGuid().ToString("N"));
    private const long Free = 50L * 1024 * 1024 * 1024;

    private readonly FakeAppsBackend _backend = new();
    private readonly FakeDialogs _dialogs = new();

    private static DriveTarget Stick(string root) => new(root, TargetFileSystem.ExFat, Free);

    private static AppRecipe Recipe(string id, string title) =>
        new(id, AppKind.App, title, $"{title}: resumo", "github.com/exemplo", id.ToUpperInvariant(), "BOOT.ELF", null, "BOOT.ELF",
            null, null, null, null, null, ["BOOT.ELF"], null);

    private static StickApp App(string title, AppState state, string? folder = "APPS\\X", string? id = null,
        DateTimeOffset? installed = null, DateTimeOffset? news = null) =>
        new(title, folder is null ? null : Path.Combine(Root, folder), "BOOT.ELF", state, id, null, installed, null, news);

    private AppsViewModel Vm(bool checkOnOpen = true) => new(_backend, _dialogs, () => checkOnOpen);

    private async Task<AppsViewModel> WithDrive(bool checkOnOpen = true)
    {
        var vm = Vm(checkOnOpen);
        await vm.SetDriveAsync(Stick(Root));
        _backend.Reads.Clear();
        return vm;
    }

    [Fact]
    public async Task Opening_reads_with_the_setting()
    {
        var vm = await WithDrive(checkOnOpen: false);
        await vm.OpenedAsync();
        Assert.Equal([(Root, false, false)], _backend.Reads);

        var online = await WithDrive(checkOnOpen: true);
        _backend.Reads.Clear();
        await online.OpenedAsync();
        Assert.Equal([(Root, true, false)], _backend.Reads);
    }

    [Fact]
    public async Task Check_now_forces()
    {
        var vm = await WithDrive(checkOnOpen: false);
        await vm.CheckNowCommand.ExecuteAsync(null);
        Assert.Equal([(Root, true, true)], _backend.Reads);
    }

    [Fact]
    public async Task Rows_show_state_texts()
    {
        _backend.Snapshot = new AppsSnapshot(
        [
            App("OPL", AppState.UpToDate, id: "opl"),
            App("wLaunchELF", AppState.UpdateAvailable, id: "wlaunchelf",
                installed: new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), news: new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero)),
            App("Cheat Device", AppState.UnknownVersion, id: "cheatdevice"),
            App("Meu app", AppState.OwnApp),
            App("Velho", AppState.OnlyInConfApps, folder: null),
        ], [], null);
        var vm = await WithDrive();
        await vm.OpenedAsync();

        Assert.Equal(
            ["Atualizado", "Versão nova disponível (01/11/2026 → 03/12/2026)", "Não sei a versão", "App seu", "Só no conf_apps.cfg"],
            vm.OnStick.Select(r => r.StateText).ToArray());
        Assert.Equal([false, true, false, false, false], vm.OnStick.Select(r => r.CanUpdate).ToArray());
        Assert.Equal("X", vm.OnStick[0].FolderName);
    }

    [Fact]
    public async Task Update_text_without_dates_does_not_invent_them()
    {
        _backend.Snapshot = new AppsSnapshot([App("OPL", AppState.UpdateAvailable, id: "opl")], [], null);
        var vm = await WithDrive();
        await vm.OpenedAsync();
        Assert.Equal("Versão nova disponível", vm.OnStick[0].StateText);
    }

    [Fact]
    public async Task Catalog_rows_show_version_and_action()
    {
        _backend.Snapshot = new AppsSnapshot([],
        [
            new CatalogEntry(Recipe("opl", "Open PS2 Loader"), OnStick: true, Version: "04/12/2026"),
            new CatalogEntry(Recipe("wlaunchelf", "wLaunchELF"), OnStick: false, Version: null),
        ], null);
        var vm = await WithDrive();
        await vm.OpenedAsync();

        Assert.Equal("Reinstalar", vm.Catalog[0].ActionText);
        Assert.Equal("Versão 04/12/2026", vm.Catalog[0].VersionText);
        Assert.True(vm.Catalog[0].IsOpl);
        Assert.Equal("Instalar", vm.Catalog[1].ActionText);
        Assert.Null(vm.Catalog[1].VersionText);
        Assert.False(vm.Catalog[1].IsOpl);
    }

    [Fact]
    public async Task Catalog_line_shows_the_version_that_install_will_bring()
    {
        _backend.Snapshot = new AppsSnapshot([],
        [
            new CatalogEntry(Recipe("opl", "Open PS2 Loader"), true, "01/11/2026", "1.2.0 Beta 2271", new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero)),
            new CatalogEntry(Recipe("wlaunchelf", "wLaunchELF"), false, null, "03/12/2026", new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero)),
            new CatalogEntry(Recipe("cheatdevice", "Cheat Device"), true, "1.7.5", "1.7.5", null),
        ], null);
        var vm = await WithDrive();
        await vm.OpenedAsync();

        Assert.Equal("Versão 1.2.0 Beta 2271 (de 03/12/2026)", vm.Catalog[0].VersionText);
        Assert.Equal("Versão 03/12/2026", vm.Catalog[1].VersionText);   // the version text already is the date: not said twice
        Assert.Equal("Versão 1.7.5", vm.Catalog[2].VersionText);
    }

    [Fact]
    public async Task Drive_changes_do_not_read_until_the_tab_was_opened()
    {
        var vm = Vm();

        await vm.SetDriveAsync(Stick(Root));
        Assert.Empty(_backend.Reads);
        Assert.False(vm.IsBusy);
        Assert.True(vm.HasDrive);

        await vm.OpenedAsync();
        Assert.Equal([(Root, true, false)], _backend.Reads);

        await vm.SetDriveAsync(Stick(OtherRoot));   // from now on a new drive is read as before
        Assert.Equal((OtherRoot, false, false), _backend.Reads[^1]);
    }

    [Fact]
    public async Task Opening_the_tab_reads_even_after_drive_changes_were_skipped()
    {
        var vm = Vm(checkOnOpen: false);
        await vm.SetDriveAsync(Stick(Root));
        await vm.SetDriveAsync(Stick(OtherRoot));
        Assert.Empty(_backend.Reads);

        await vm.OpenedAsync();

        Assert.Equal([(OtherRoot, false, false)], _backend.Reads);
    }

    [Fact]
    public async Task Cheat_device_line_warns_about_exfat_only_on_an_exfat_stick()
    {
        _backend.Snapshot = new AppsSnapshot([],
        [
            new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null),
            new CatalogEntry(Recipe("cheatdevice", "Cheat Device"), false, null),
        ], null);
        var vm = Vm();
        await vm.SetDriveAsync(Stick(Root));   // exFAT
        await vm.OpenedAsync();

        Assert.Null(vm.Catalog[0].Note);
        Assert.False(vm.Catalog[0].HasNote);
        Assert.Equal("No pendrive em exFAT o Cheat Device pode não achar a base de cheats; use um pendrive em FAT32 para ele.", vm.Catalog[1].Note);
        Assert.True(vm.Catalog[1].HasNote);

        await vm.SetDriveAsync(new DriveTarget(OtherRoot, TargetFileSystem.Fat32, Free));
        Assert.Null(vm.Catalog[1].Note);
    }

    [Fact]
    public async Task Kit_result_on_an_exfat_stick_adds_the_wlaunchelf_warning()
    {
        var vm = await WithDrive();   // exFAT

        await vm.BuildKitCommand.ExecuteAsync(null);

        Assert.StartsWith("Kit do OPL gravado", vm.Status);
        Assert.EndsWith("o wLaunchELF que você usar para copiar precisa saber ler exFAT. Se não souber, use um pendrive em FAT32 para o kit.", vm.Status);
        Assert.False(vm.IsError);
    }

    [Fact]
    public async Task Kit_result_on_a_fat32_stick_has_no_exfat_warning()
    {
        var vm = Vm();
        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.Fat32, Free));

        await vm.BuildKitCommand.ExecuteAsync(null);

        Assert.DoesNotContain("exFAT", vm.Status);
    }

    [Fact]
    public async Task A_write_blocked_by_a_reading_after_a_window_says_to_wait()
    {
        var vm = await WithDrive();
        await vm.OpenedAsync();   // the tab is open, so drive changes are read
        _dialogs.Files.Enqueue(@"C:\t\snes.elf");
        Task? reading = null;
        _backend.ReadGate = new TaskCompletionSource();
        // A reading starts while the name window is open (the drive box rereads, for instance).
        _dialogs.OnRename = _ => { reading = vm.SetDriveAsync(Stick(Root)); return true; };

        await vm.InstallLocalCommand.ExecuteAsync(null);

        Assert.Equal(0, _backend.Writes);
        Assert.Equal("Espere terminar a leitura do pendrive e tente de novo.", vm.Status);
        Assert.False(vm.IsError);
        _backend.ReadGate.SetResult();
        await reading!;
    }

    [Fact]
    public async Task Without_a_drive_the_lists_are_empty_and_say_what_to_do()
    {
        _backend.Snapshot = new AppsSnapshot([App("OPL", AppState.UpToDate)], [new CatalogEntry(Recipe("opl", "OPL"), true, null)], null);
        var vm = await WithDrive();
        await vm.OpenedAsync();
        Assert.NotEmpty(vm.OnStick);

        await vm.SetDriveAsync(null);

        Assert.Empty(vm.OnStick);
        Assert.Empty(vm.Catalog);
        // One orientation per screen: the empty list says it, the status line does not repeat it.
        Assert.Null(vm.Status);
        Assert.Equal(Strings.Apps_StickEmptyNoDrive, vm.StickEmptyText);
        Assert.False(vm.CheckNowCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_notice_of_the_lookup_goes_to_the_status()
    {
        _backend.Snapshot = new AppsSnapshot([], [], "Sem internet agora: não deu para procurar versões novas.");
        var vm = await WithDrive();
        await vm.OpenedAsync();
        Assert.Equal("Sem internet agora: não deu para procurar versões novas.", vm.Status);
    }

    [Fact]
    public async Task Install_calls_backend_and_shows_text()
    {
        var vm = await WithDrive();
        var row = new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null));

        await vm.InstallCommand.ExecuteAsync(row);

        Assert.Equal([(Root, "opl", true)], _backend.Installs);
        Assert.Equal(_backend.InstallText, vm.Status);
        Assert.False(vm.IsError);
        Assert.False(vm.IsBusy);
        Assert.Equal([(Root, false, false)], _backend.Reads);   // reread from the cache, no new lookup
    }

    [Fact]
    public async Task Language_box_off_installs_without_language_and_other_apps_never_ask_for_it()
    {
        var vm = await WithDrive();
        vm.WithLanguage = false;
        await vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "OPL"), false, null)));
        Assert.Equal([(Root, "opl", false)], _backend.Installs);

        vm.WithLanguage = true;
        await vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("wlaunchelf", "wLaunchELF"), false, null)));
        Assert.False(_backend.Installs[1].WithLanguage);
    }

    [Fact]
    public async Task Install_with_stick_gone_writes_nothing()
    {
        var vm = await WithDrive();
        _dialogs.Files.Enqueue(@"C:\t\snes.elf");
        // Another drive is picked while the name window is open.
        _dialogs.OnRename = _ => { vm.SetDriveAsync(Stick(OtherRoot)).GetAwaiter().GetResult(); return true; };

        await vm.InstallLocalCommand.ExecuteAsync(null);

        Assert.Equal(0, _backend.Writes);
        Assert.Equal(StickGameEdits.StickMissingText, vm.Status);
        Assert.True(vm.IsError);
    }

    [Fact]
    public async Task Install_with_the_drive_pulled_writes_nothing()
    {
        var vm = await WithDrive();
        _dialogs.Files.Enqueue(@"C:\t\snes.elf");
        _dialogs.OnRename = _ => { vm.SetDriveAsync(null).GetAwaiter().GetResult(); return true; };

        await vm.InstallLocalCommand.ExecuteAsync(null);

        Assert.Equal(0, _backend.Writes);
        Assert.Equal(StickGameEdits.StickMissingText, vm.Status);
    }

    [Fact]
    public async Task Update_only_for_rows_with_a_new_version()
    {
        var vm = await WithDrive();
        var current = new StickAppRow(App("OPL", AppState.UpToDate, id: "opl"));
        var old = new StickAppRow(App("wLaunchELF", AppState.UpdateAvailable, id: "wlaunchelf"));

        await vm.UpdateCommand.ExecuteAsync(current);
        Assert.Equal(0, _backend.Writes);

        await vm.UpdateCommand.ExecuteAsync(old);
        Assert.Single(_backend.Installs);
        Assert.Equal("wlaunchelf", _backend.Installs[0].AppId);
    }

    [Fact]
    public async Task Remove_needs_danger_confirm()
    {
        var vm = await WithDrive();
        var row = new StickAppRow(App("Meu app", AppState.OwnApp, folder: "APPS\\MEUAPP"));

        await vm.RemoveCommand.ExecuteAsync(row);
        Assert.Empty(_backend.Removes);
        Assert.Equal(["Remover Meu app do pendrive? A pasta APPS\\MEUAPP será apagada. Isto não pode ser desfeito."], _dialogs.DangerQuestions);

        _dialogs.DangerAnswers.Enqueue(true);
        await vm.RemoveCommand.ExecuteAsync(row);
        Assert.Single(_backend.Removes);
        Assert.Equal("Remover", _dialogs.DangerConfirmTexts[^1]);
        Assert.False(vm.IsError);
    }

    [Fact]
    public async Task Remove_from_conf_apps_asks_with_its_own_words()
    {
        var vm = await WithDrive();
        await vm.RemoveCommand.ExecuteAsync(new StickAppRow(App("Velho", AppState.OnlyInConfApps, folder: null)));
        Assert.Equal(["Tirar Velho do conf_apps.cfg? Isto não pode ser desfeito."], _dialogs.DangerQuestions);
    }

    [Fact]
    public async Task Local_app_asks_file_then_name()
    {
        var vm = await WithDrive();

        await vm.InstallLocalCommand.ExecuteAsync(null);   // PickFile answers null
        Assert.Equal(0, _backend.Writes);
        Assert.Empty(_dialogs.Renames);
        Assert.Equal("Programa do PS2 (ELF)|*.elf", _dialogs.FilePicks[0].Filter);

        _dialogs.Files.Enqueue(@"C:\t\snes.elf");
        _dialogs.OnRename = rename => { Assert.Equal("snes", rename.Text); return true; };
        await vm.InstallLocalCommand.ExecuteAsync(null);

        Assert.Equal([(Root, @"C:\t\snes.elf", "snes")], _backend.Locals);
        Assert.Equal("Instalei o snes no pendrive.", vm.Status);
    }

    [Fact]
    public async Task Local_app_cancelled_name_writes_nothing()
    {
        var vm = await WithDrive();
        _dialogs.Files.Enqueue(@"C:\t\snes.elf");   // OnRename answers false by default
        await vm.InstallLocalCommand.ExecuteAsync(null);
        Assert.Equal(0, _backend.Writes);
    }

    [Fact]
    public async Task Kit_asks_before_replacing()
    {
        var vm = await WithDrive();
        _backend.KitPresent = true;

        await vm.BuildKitCommand.ExecuteAsync(null);   // answers No
        Assert.Empty(_backend.Kits);
        Assert.Equal(["Trocar o Kit do OPL que já está no pendrive?"], _dialogs.Questions);

        _dialogs.Answers.Enqueue(true);
        await vm.BuildKitCommand.ExecuteAsync(null);
        Assert.Equal([Root], _backend.Kits);
        Assert.Contains("KIT-OPL", vm.Status);
    }

    [Fact]
    public async Task Kit_without_an_old_one_does_not_ask()
    {
        var vm = await WithDrive();
        await vm.BuildKitCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.Questions);
        Assert.Equal([Root], _backend.Kits);
    }

    [Fact]
    public async Task Download_error_message_is_shown()
    {
        _backend.Error = new AppDownloadException("X");
        var vm = await WithDrive();

        await vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "OPL"), false, null)));

        Assert.Equal("X", vm.Status);
        Assert.True(vm.IsError);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Stick_edit_error_message_is_shown()
    {
        _backend.Error = new StickEditException("Y");
        var vm = await WithDrive();
        await vm.BuildKitCommand.ExecuteAsync(null);
        Assert.Equal("Y", vm.Status);
        Assert.True(vm.IsError);
    }

    [Fact]
    public async Task Disk_trouble_says_what_to_do()
    {
        _backend.Error = new IOException("disco");
        var vm = await WithDrive();

        await vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "OPL"), false, null)));

        Assert.Equal("Não consegui gravar no pendrive. Feche programas que possam estar usando o pendrive e tente de novo.", vm.Status);
        Assert.True(vm.IsError);
    }

    [Fact]
    public async Task Locked_window_turns_everything_off()
    {
        var vm = await WithDrive();
        vm.IsLocked = true;
        Assert.False(vm.CheckNowCommand.CanExecute(null));
        Assert.False(vm.BuildKitCommand.CanExecute(null));
        Assert.False(vm.InstallLocalCommand.CanExecute(null));
        Assert.NotNull(vm.LockNotice);
        vm.LockedText = "Espere o pendrive.";
        Assert.Equal("Espere o pendrive.", vm.LockNotice);
    }

    [Fact]
    public void Rename_for_app_suggests_file_name()
    {
        var vm = RenameViewModel.ForApp(@"C:\t\snes.elf");
        Assert.Equal("snes", vm.Text);
        Assert.Equal("snes.elf", vm.CurrentName);
        Assert.Equal("snes", vm.FinalName);
        Assert.Null(vm.LimitWarning);
        Assert.True(vm.CanAccept);
        Assert.Equal(GameStorage.IsoDvd, vm.Game.Storage);
        Assert.Null(vm.Game.Code);
    }

    [Fact]
    public void Rename_for_app_refuses_an_empty_name_and_cleans_line_breaks()
    {
        var vm = RenameViewModel.ForApp(@"C:\t\snes.elf");
        vm.Text = "  Meu\r\napp  ";
        Assert.Equal("Meuapp", vm.FinalName);

        vm.Text = "   ";
        Assert.Equal("", vm.FinalName);
        Assert.False(vm.CanAccept);
        Assert.Equal(AppNames.Check("   "), vm.LimitWarning);
    }

    [Fact]
    public async Task A_read_never_releases_busy_while_a_write_is_going()
    {
        var vm = await WithDrive();
        _backend.InstallGate = new TaskCompletionSource();
        var install = vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null)));
        Assert.True(vm.IsBusy);
        Assert.True(vm.IsWriting);

        await vm.SetDriveAsync(Stick(Root));   // a read of the very same stick, while the write goes on

        Assert.True(vm.IsBusy);
        _backend.InstallGate.SetResult();
        await install;
        Assert.False(vm.IsBusy);
        Assert.False(vm.IsWriting);
    }

    [Fact]
    public async Task Another_stick_chosen_during_a_write_is_read_when_it_ends()
    {
        var vm = await WithDrive();
        _backend.Snapshot = new AppsSnapshot([App("OPL", AppState.UpToDate, id: "opl")], [], null);
        _backend.InstallGate = new TaskCompletionSource();
        var install = vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null)));

        await vm.SetDriveAsync(Stick(OtherRoot));   // the skipped read: the new stick is cleared and waits
        Assert.Empty(vm.OnStick);
        _backend.InstallGate.SetResult();
        await install;

        Assert.Contains((OtherRoot, false, false), _backend.Reads);
        Assert.Single(vm.OnStick);
        Assert.False(vm.IsBusy);
        Assert.NotEqual(_backend.InstallText, vm.Status);   // the text was about the other stick
        Assert.False(vm.IsError);
    }

    [Fact]
    public async Task Opening_the_tab_during_a_write_neither_reads_nor_touches_the_status()
    {
        var vm = await WithDrive();
        _backend.InstallGate = new TaskCompletionSource();
        var install = vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null)));
        var status = vm.Status;
        Assert.Equal(Strings.Apps_Working, status);
        _backend.Reads.Clear();

        await vm.OpenedAsync();
        await vm.SetDriveAsync(Stick(Root));

        Assert.Empty(_backend.Reads);
        Assert.Equal(status, vm.Status);
        _backend.InstallGate.SetResult();
        await install;
        Assert.Equal([(Root, false, false)], _backend.Reads);   // the write's own reread
        Assert.Equal(_backend.InstallText, vm.Status);
    }

    [Fact]
    public async Task An_unexpected_error_in_a_write_is_explained_and_never_escapes()
    {
        var vm = await WithDrive();
        _backend.Error = new InvalidOperationException("boom");

        await vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null)));

        Assert.True(vm.IsError);
        Assert.Equal(Strings.Apps_Unexpected, vm.Status);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Apps_unexpected_error_is_logged_and_shown()
    {
        var vm = await WithDrive();
        _backend.Error = new InvalidOperationException("boom-apps-marca");

        await vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null)));

        var shown = Assert.Single(_dialogs.Errors);
        Assert.Equal(Strings.Apps_Unexpected, shown.What);
        Assert.Contains("boom-apps-marca", shown.Details);
        Assert.Contains("boom-apps-marca", TestErrorLog.Read());
        Assert.Equal(Strings.Apps_Unexpected, vm.Status);
        Assert.True(vm.HasStatusError);
    }

    [Fact]
    public async Task Apps_disk_full_says_what_to_do_and_offers_the_details()
    {
        var vm = await WithDrive();
        _backend.Error = new IOException("There is not enough space on the disk. (marca-apps)", unchecked((int)0x80070070));

        await vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null)));

        Assert.Equal($"{Strings.Apps_WriteFailed} {Strings.Error_DoDiskFull}", vm.Status);
        Assert.Empty(_dialogs.Errors);
        vm.ShowStatusErrorCommand.Execute(null);
        var shown = Assert.Single(_dialogs.Errors);
        Assert.Equal(Strings.Error_DoDiskFull, shown.Do);
        Assert.Contains("marca-apps", shown.Details);
    }

    [Fact]
    public async Task Details_of_a_write_failure_stay_when_the_reread_fails_too()
    {
        var vm = await WithDrive();
        _backend.Error = new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        _backend.ReadError = new IOException("gone");

        await vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null)));

        Assert.Contains(Strings.Apps_ReadFailed, vm.Status);
        Assert.True(vm.HasStatusError);
    }

    [Fact]
    public async Task Cancellation_in_a_write_is_not_swallowed()
    {
        var vm = await WithDrive();
        _backend.Error = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            vm.InstallCommand.ExecuteAsync(new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null))));
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task An_unexpected_error_in_a_read_says_it_could_not_read()
    {
        var vm = await WithDrive();
        _backend.ReadError = new InvalidOperationException("boom");

        await vm.OpenedAsync();

        Assert.True(vm.IsError);
        Assert.Equal(Strings.Apps_ReadFailed, vm.Status);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void Rename_for_app_does_not_pretend_to_rename()
    {
        var app = RenameViewModel.ForApp(@"C:\t\snes.elf");
        Assert.DoesNotContain("Nome atual", app.CurrentText);
        Assert.Contains("snes.elf", app.CurrentText);
        Assert.Equal("Instalar", app.OkText);

        var game = new RenameViewModel(app.Game, IsoNaming.New, "X");
        Assert.Equal("Renomear", game.OkText);
    }

    // ---- progress, cancel and the taskbar


    private async Task<(AppsViewModel Vm, FakeTaskbar Taskbar)> WithTaskbar()
    {
        var taskbar = new FakeTaskbar();
        var vm = new AppsViewModel(_backend, _dialogs, () => false, taskbar);
        await vm.SetDriveAsync(Stick(Root));
        _backend.Reads.Clear();
        return (vm, taskbar);
    }

    private static CatalogRow OplRow() => new(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null));

    [Fact]
    public async Task Install_shows_the_download_in_the_bar_and_on_the_taskbar()
    {
        var (vm, taskbar) = await WithTaskbar();
        _backend.InstallReports.AddRange([0.25, 0.5]);
        _backend.InstallGate = new TaskCompletionSource();

        var running = vm.InstallCommand.ExecuteAsync(OplRow());
        await Waiting.Until(() => vm.ProgressValue == 50);

        Assert.False(vm.IsProgressIndeterminate);
        Assert.Equal(Strings.Progress_AppsWorking, vm.ProgressTitle);
        Assert.Equal("Baixando… 50%", vm.ProgressDetail);
        Assert.NotNull(vm.ProgressCancel);
        Assert.Equal((TaskbarState.Normal, 0.5), taskbar.Calls[^1]);

        _backend.InstallGate.SetResult();
        await running;

        Assert.Equal(TaskbarState.None, taskbar.Last);
        Assert.Null(vm.ProgressCancel);
        Assert.False(vm.IsError);
    }

    [Fact]
    public async Task Install_starts_with_a_bar_that_only_moves()
    {
        var (vm, taskbar) = await WithTaskbar();
        _backend.InstallGate = new TaskCompletionSource();

        var running = vm.InstallCommand.ExecuteAsync(OplRow());
        await Waiting.Until(() => _backend.Installs.Count == 1);

        Assert.True(vm.IsProgressIndeterminate);
        Assert.Equal(TaskbarState.Indeterminate, taskbar.Last);

        _backend.InstallGate.SetResult();
        await running;
    }

    [Fact]
    public async Task Cancel_ends_quietly_with_a_short_status_and_no_error_window()
    {
        var (vm, taskbar) = await WithTaskbar();
        _backend.InstallGate = new TaskCompletionSource();

        var running = vm.InstallCommand.ExecuteAsync(OplRow());
        await Waiting.Until(() => _backend.Installs.Count == 1);
        Assert.True(vm.ProgressCancel!.CanExecute(null));
        vm.ProgressCancel.Execute(null);
        await running;

        Assert.Equal(Strings.Apps_Cancelled, vm.Status);
        Assert.False(vm.IsError);
        Assert.Empty(_dialogs.Errors);
        Assert.Null(vm.StatusError);
        Assert.False(vm.IsBusy);
        Assert.Equal(TaskbarState.None, taskbar.Last);
        Assert.DoesNotContain(taskbar.Calls, c => c.State == TaskbarState.Error);
    }

    [Fact]
    public async Task A_failure_turns_the_taskbar_red()
    {
        var (vm, taskbar) = await WithTaskbar();
        _backend.Error = new AppDownloadException("Sem internet.");

        await vm.InstallCommand.ExecuteAsync(OplRow());

        Assert.True(vm.IsError);
        Assert.Contains(taskbar.Calls, c => c.State == TaskbarState.Error);
    }

    [Fact]
    public async Task Reading_the_stick_has_a_moving_bar_that_says_what_it_does()
    {
        var (vm, _) = await WithTaskbar();
        _backend.ReadGate = new TaskCompletionSource();

        var reading = vm.OpenedAsync();
        await Waiting.Until(() => vm.IsBusy);

        Assert.True(vm.IsProgressIndeterminate);
        Assert.Equal(Strings.Client_Reading, vm.ProgressTitle);
        Assert.Null(vm.ProgressCancel);

        _backend.ReadGate.SetResult();
        await reading;
    }

    [Fact]
    public async Task A_failure_keeps_the_taskbar_red_until_the_three_seconds_are_over()
    {
        var taskbar = new FakeTaskbar();
        var wait = new TaskCompletionSource();
        var vm = new AppsViewModel(_backend, _dialogs, () => false, taskbar, _ => wait.Task);
        await vm.SetDriveAsync(Stick(Root));
        _backend.Error = new AppDownloadException("Sem internet.");

        await vm.InstallCommand.ExecuteAsync(OplRow());   // fails, then rereads the stick

        Assert.Equal(TaskbarState.Error, taskbar.Last);   // still red after the reread
        wait.SetResult();
        await Waiting.Until(() => taskbar.Last == TaskbarState.None, "the clearing after the error");
    }

    [Fact]
    public async Task Cancelar_stops_only_the_downloads_not_the_writing_on_the_stick()
    {
        var (vm, _) = await WithTaskbar();
        _backend.InstallReports.Add(0.95);   // the downloads are done, the stick is being written
        _backend.InstallGate = new TaskCompletionSource();

        var running = vm.InstallCommand.ExecuteAsync(OplRow());
        await Waiting.Until(() => vm.ProgressDetail == Strings.Progress_AppsWriting, "the writing text");

        Assert.Null(vm.ProgressCancel);
        Assert.False(vm.CancelWriteCommand.CanExecute(null));
        vm.CancelWriteCommand.Execute(null);   // even forced, it does nothing
        _backend.InstallGate.SetResult();
        await running;

        Assert.Equal(_backend.InstallText, vm.Status);
        Assert.False(vm.IsError);
    }

    [Fact]
    public async Task Jobs_with_no_download_have_no_cancel_and_say_what_they_do()
    {
        var (vm, _) = await WithTaskbar();
        _backend.LocalGate = new TaskCompletionSource();
        _dialogs.Files.Enqueue(@"C:\t\snes.elf");
        _dialogs.OnRename = _ => true;

        var running = vm.InstallLocalCommand.ExecuteAsync(null);
        await Waiting.Until(() => _backend.Locals.Count == 1, "the local install");

        Assert.Equal(Strings.Progress_AppsInstallingLocal, vm.ProgressTitle);
        Assert.Null(vm.ProgressCancel);
        _backend.LocalGate.SetResult();
        await running;
    }

    // ---- "versão testada" (the default) and "a mais nova"

    [Fact]
    public void Catalog_row_says_when_install_brings_the_tested_version()
    {
        var date = new DateTimeOffset(2026, 12, 3, 16, 8, 38, TimeSpan.Zero);
        var tested = new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null, "1.2.0 Beta 2271", date, Tested: true));
        var newest = new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null, "1.2.0 Beta 2280", date));
        var datedName = new CatalogRow(new CatalogEntry(Recipe("wlaunchelf", "wLaunchELF"), false, null, "03/12/2026", date, Tested: true));

        Assert.Equal("Versão 1.2.0 Beta 2271 (de 03/12/2026) · versão testada", tested.VersionText);
        var rebuilt = new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null, "1.2.0 Beta 2271", date, Tested: true, Rebuilt: true));
        Assert.Equal("Versão 1.2.0 Beta 2271 (de 03/12/2026) · mesma versão da testada, publicada de novo pela fonte", rebuilt.VersionText);
        Assert.Equal("Versão 1.2.0 Beta 2280 (de 03/12/2026)", newest.VersionText);
        Assert.Equal("Versão 03/12/2026 · versão testada", datedName.VersionText);
    }

    [Fact]
    public async Task A_version_newer_than_the_tested_one_has_its_own_text_and_no_update()
    {
        var newer = new StickApp("Open PS2 Loader", Path.Combine(Root, "APPS", "OPL"), "OPNPS2LD.ELF", AppState.NewerThanTested, "opl",
            "1.2.0 Beta 2280", null, "1.2.0 Beta 2271", null);
        var unnamed = newer with { NewVersion = null };
        _backend.Snapshot = new AppsSnapshot([newer], [], null);
        var vm = await WithDrive();
        await vm.OpenedAsync();
        var row = Assert.Single(vm.OnStick);

        Assert.Equal("Mais nova que a versão testada (1.2.0 Beta 2271). Fica como está; Reinstalar, na lista abaixo, volta para a testada.", row.StateText);
        Assert.Equal("Mais nova que a versão testada. Fica como está; Reinstalar, na lista abaixo, volta para a testada.", new StickAppRow(unnamed).StateText);
        Assert.False(row.CanUpdate);

        vm.SelectedStick = row;
        Assert.Equal(Strings.Reason_NewerThanTested, vm.UpdateDisabledReason);
        await vm.UpdateCommand.ExecuteAsync(row);
        Assert.Equal(0, _backend.Writes);   // "Atualizar" never puts an older version in its place
    }

    // ---- the tested version is gone from its source: ask, and install the newest only on "yes"

    private static TestedGoneException Gone(params (string Title, string Version)[] apps) =>
        new("texto do Core", apps.Select(a => new TestedGoneApp(a.Title, a.Version)).ToList());


    [Fact]
    public async Task A_tested_version_gone_from_the_source_asks_and_yes_installs_the_newest_for_that_time()
    {
        _backend.TestedGone = Gone(("Open PS2 Loader", "1.2.0 Beta 2271"));
        _dialogs.Answers.Enqueue(true);
        var vm = await WithDrive();

        await vm.InstallCommand.ExecuteAsync(OplRow());

        Assert.Equal(
            "A versão testada do Open PS2 Loader (1.2.0 Beta 2271) não está mais disponível na fonte: o projeto publicou uma versão mais nova "
            + "no lugar. Quer instalar a mais nova? Ela ainda não foi testada com o PS2 Kit.",
            Assert.Single(_dialogs.Questions));
        Assert.Equal([(Root, "opl", true)], _backend.Installs);
        Assert.Equal(2, _backend.Attempts);          // the refused one and the allowed one
        Assert.Equal(1, _backend.NewestAllowed);
        Assert.Equal(_backend.InstallText, vm.Status);
        Assert.False(vm.IsError);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Answering_no_writes_nothing_and_says_the_stick_is_as_it_was()
    {
        _backend.TestedGone = Gone(("Open PS2 Loader", "1.2.0 Beta 2271"));
        _dialogs.Answers.Enqueue(false);
        var vm = await WithDrive();

        await vm.InstallCommand.ExecuteAsync(OplRow());

        Assert.Single(_dialogs.Questions);
        Assert.Equal(0, _backend.Writes);
        Assert.Equal(1, _backend.Attempts);
        Assert.Equal(0, _backend.NewestAllowed);
        Assert.Equal(Strings.Apps_TestedGoneDeclined, vm.Status);
        Assert.StartsWith("Não instalei nada: o pendrive continua como estava.", vm.Status);
        Assert.False(vm.IsError);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task An_install_that_goes_well_asks_nothing()
    {
        var vm = await WithDrive();

        await vm.InstallCommand.ExecuteAsync(OplRow());

        Assert.Empty(_dialogs.Questions);
        Assert.Equal(1, _backend.Attempts);
        Assert.Equal(0, _backend.NewestAllowed);
    }

    [Fact]
    public async Task Network_trouble_is_an_error_and_never_offers_the_newest()
    {
        _backend.Error = new AppDownloadException("Não consegui baixar o Open PS2 Loader. Confira a internet deste computador e tente de novo.");
        var vm = await WithDrive();

        await vm.InstallCommand.ExecuteAsync(OplRow());

        Assert.Empty(_dialogs.Questions);
        Assert.Equal(1, _backend.Attempts);
        Assert.Equal(0, _backend.Writes);
        Assert.True(vm.IsError);
        Assert.Contains("Confira a internet", vm.Status);
    }

    [Fact]
    public async Task Update_asks_the_same_question()
    {
        _backend.TestedGone = Gone(("wLaunchELF", "03/12/2026"));
        _dialogs.Answers.Enqueue(true);
        var vm = await WithDrive();

        await vm.UpdateCommand.ExecuteAsync(new StickAppRow(App("wLaunchELF", AppState.UpdateAvailable, id: "wlaunchelf")));

        Assert.Contains("A versão testada do wLaunchELF (03/12/2026) não está mais disponível", Assert.Single(_dialogs.Questions));
        Assert.Equal("wlaunchelf", Assert.Single(_backend.Installs).AppId);
        Assert.Equal(1, _backend.NewestAllowed);
    }

    [Fact]
    public async Task The_kit_asks_once_naming_every_app()
    {
        _backend.TestedGone = Gone(("Open PS2 Loader", "1.2.0 Beta 2271"), ("wLaunchELF", "03/12/2026"));
        _dialogs.Answers.Enqueue(true);
        var vm = await WithDrive();

        await vm.BuildKitCommand.ExecuteAsync(null);

        Assert.Equal(
            "As versões testadas destes apps não estão mais disponíveis na fonte, porque os projetos publicaram versões mais novas no lugar: "
            + "Open PS2 Loader (1.2.0 Beta 2271), wLaunchELF (03/12/2026). Quer instalar as mais novas? Elas ainda não foram testadas com o PS2 Kit.",
            Assert.Single(_dialogs.Questions));
        Assert.Single(_backend.Kits);
        Assert.Equal(1, _backend.NewestAllowed);
    }

    [Fact]
    public async Task The_kit_refused_by_the_user_is_not_written()
    {
        _backend.TestedGone = Gone(("Open PS2 Loader", "1.2.0 Beta 2271"));
        _dialogs.Answers.Enqueue(false);
        var vm = await WithDrive();

        await vm.BuildKitCommand.ExecuteAsync(null);

        Assert.Empty(_backend.Kits);
        Assert.StartsWith(Strings.Apps_TestedGoneDeclined, vm.Status);
        Assert.False(vm.IsError);
    }

    [Fact]
    public void Lines_of_both_lists_tell_a_screen_reader_what_they_are()
    {
        // Seen with the program open: the reader said "PS2Kit.App.ViewModels.StickAppRow" for every line.
        var onStick = new StickAppRow(App("OPL", AppState.UpToDate, id: "opl"));
        Assert.Equal($"OPL, {Strings.Apps_StateUpToDate}", onStick.ToString());

        var toInstall = new CatalogRow(new CatalogEntry(Recipe("opl", "Open PS2 Loader"), false, null));
        Assert.StartsWith("Open PS2 Loader", toInstall.ToString());
        Assert.DoesNotContain("ViewModels", toInstall.ToString());
    }

    // ---- notes of the new apps and the folder an app leaves in the root

    [Theory]
    [InlineData(TargetFileSystem.ExFat)]
    [InlineData(TargetFileSystem.Fat32)]
    public async Task Nhddl_row_says_what_it_does_not_show(TargetFileSystem fs)
    {
        _backend.Snapshot = new AppsSnapshot([], [new CatalogEntry(Recipe("nhddl", "NHDDL"), false, null)], null);
        var vm = Vm();
        await vm.SetDriveAsync(new DriveTarget(Root, fs, Free));
        await vm.OpenedAsync();

        Assert.Equal("O NHDDL mostra só jogos em .iso inteiro. Jogos em partes e em ZSO não aparecem nele; para esses, use o OPL.", vm.Catalog[0].Note);
        Assert.True(vm.Catalog[0].HasNote);
    }

    [Fact]
    public async Task Cheat_device_note_stays_only_on_exfat()
    {
        _backend.Snapshot = new AppsSnapshot([], [new CatalogEntry(Recipe("cheatdevice", "Cheat Device"), false, null),
            new CatalogEntry(Recipe("wlaunchelf-isr", "wLaunchELF ISR"), false, null)], null);
        var vm = Vm();
        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.Fat32, Free));
        await vm.OpenedAsync();
        Assert.Null(vm.Catalog[0].Note);
        Assert.Null(vm.Catalog[1].Note);
    }

    private static StickAppRow Nhddl() => new(App("NHDDL", AppState.UpToDate, folder: "APPS\\NHDDL", id: "nhddl"));

    private static LeftoverFound Found(bool canDelete) => new("nhddl", Path.Combine(Root, "nhddl"), canDelete);

    [Fact]
    public async Task Remove_offers_the_folder_left_in_the_root()
    {
        var vm = await WithDrive();
        _backend.Leftover = Found(true);
        _dialogs.DangerAnswers.Enqueue(true);
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.RemoveCommand.ExecuteAsync(Nhddl());

        Assert.Single(_backend.Removes);
        Assert.Equal([(Root, "nhddl")], _backend.LeftoversRemoved);
        Assert.Equal(2, _dialogs.DangerQuestions.Count);
        Assert.Equal("O NHDDL também criou a pasta nhddl no pendrive, com as configurações dele. Apagar essa pasta também? Isto não pode ser desfeito.",
            _dialogs.DangerQuestions[1]);
        Assert.Equal("Apagar a pasta", _dialogs.DangerConfirmTexts[1]);
        Assert.Equal("Removi NHDDL do pendrive, junto com a pasta nhddl.", vm.Status);
        Assert.False(vm.IsError);
    }

    [Fact]
    public async Task The_folder_is_asked_about_only_after_the_app_is_gone()
    {
        var vm = await WithDrive();
        _backend.Leftover = Found(true);
        _dialogs.DangerAnswers.Enqueue(false);   // the app itself is kept

        await vm.RemoveCommand.ExecuteAsync(Nhddl());

        Assert.Empty(_backend.Removes);
        Assert.Empty(_backend.LeftoverLookups);
        Assert.Single(_dialogs.DangerQuestions);
    }

    [Fact]
    public async Task Refusing_the_folder_keeps_it_and_says_so()
    {
        var vm = await WithDrive();
        _backend.Leftover = Found(true);
        _dialogs.DangerAnswers.Enqueue(true);
        _dialogs.DangerAnswers.Enqueue(false);

        await vm.RemoveCommand.ExecuteAsync(Nhddl());

        Assert.Single(_backend.Removes);
        Assert.Empty(_backend.LeftoversRemoved);
        Assert.Equal("Removi NHDDL do pendrive. A pasta nhddl continua lá.", vm.Status);
        Assert.False(vm.IsError);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_deleted_is_only_mentioned()
    {
        var vm = await WithDrive();
        _backend.Leftover = Found(false);
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.RemoveCommand.ExecuteAsync(Nhddl());

        Assert.Single(_dialogs.DangerQuestions);
        Assert.Empty(_backend.LeftoversRemoved);
        Assert.Equal("Removi NHDDL do pendrive. A pasta nhddl continua lá.", vm.Status);
    }

    [Fact]
    public async Task Without_a_folder_left_the_removal_is_as_before()
    {
        var vm = await WithDrive();
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.RemoveCommand.ExecuteAsync(Nhddl());

        Assert.Single(_dialogs.DangerQuestions);
        Assert.Equal([(Root, "nhddl")], _backend.LeftoverLookups);
        Assert.Equal("Removi NHDDL do pendrive.", vm.Status);
    }

    [Fact]
    public async Task When_the_folder_fails_the_app_is_still_removed()
    {
        var vm = await WithDrive();
        _backend.Leftover = Found(true);
        _backend.LeftoverError = new StickEditException("Não consegui apagar a pasta que o app deixou no pendrive.");
        _dialogs.DangerAnswers.Enqueue(true);
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.RemoveCommand.ExecuteAsync(Nhddl());

        Assert.Single(_backend.Removes);
        Assert.Equal("Removi NHDDL, mas não consegui apagar a pasta nhddl. Feche as janelas abertas nela e apague pelo Windows.", vm.Status);
        Assert.True(vm.IsError);
    }

    [Fact]
    public async Task When_the_app_fails_the_folder_is_not_looked_at()
    {
        var vm = await WithDrive();
        _backend.Leftover = Found(true);
        _backend.Error = new StickEditException("Não consegui apagar o app do pendrive.");
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.RemoveCommand.ExecuteAsync(Nhddl());

        Assert.Empty(_backend.LeftoverLookups);
        Assert.Single(_dialogs.DangerQuestions);
        Assert.True(vm.IsError);
    }

    [Fact]
    public async Task Own_apps_never_ask_about_a_folder()
    {
        var vm = await WithDrive();
        _backend.Leftover = Found(true);
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.RemoveCommand.ExecuteAsync(new StickAppRow(App("Meu app", AppState.OwnApp, folder: "APPS\\MEUAPP")));

        Assert.Empty(_backend.LeftoverLookups);
        Assert.Single(_dialogs.DangerQuestions);
    }
}
