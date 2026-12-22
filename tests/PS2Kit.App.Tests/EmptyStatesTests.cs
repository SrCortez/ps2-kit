using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.Services;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Settings;
using static PS2Kit.App.Tests.Fakes.ClientSample;

namespace PS2Kit.App.Tests;

/// <summary>What an empty list says, why a button is off, and the shortcuts. Only fakes: no disk of this PC is read.</summary>
public sealed class EmptyStatesTests
{
    private static readonly string StickRoot = Path.Combine(Path.GetTempPath(), "ps2kit-empty-" + Guid.NewGuid().ToString("N"));
    private const long Free = 50L * 1024 * 1024 * 1024;

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private GamesViewModel NewGames() => new(_backend, new FakeArtService(), _drives, _dialogs);

    private async Task<GamesViewModel> GamesWithDrive()
    {
        var target = new DriveTarget(StickRoot, TargetFileSystem.ExFat, Free);
        _drives.Targets[StickRoot] = target;
        var vm = NewGames();
        await vm.SetDriveAsync(target);
        return vm;
    }

    // ---- Jogos ----

    [Fact]
    public void Games_without_a_drive_say_to_choose_one()
    {
        var vm = NewGames();

        Assert.Equal(Strings.Games_InstalledEmptyNoDrive, vm.InstalledEmptyText);
        Assert.Equal(Strings.Games_PendingEmpty, vm.PendingEmptyText);
        Assert.Equal("Escolha um pendrive primeiro.", vm.AddToDriveDisabledReason);
        Assert.Equal(Strings.Reason_NoDrive, vm.AddFilesDisabledReason);
        Assert.Equal(Strings.Reason_NoDrive, vm.RefreshDisabledReason);
        Assert.Equal(Strings.Reason_NoDrive, vm.RenameDisabledReason);
    }

    [Fact]
    public async Task Games_with_an_empty_drive_say_what_to_do()
    {
        var vm = await GamesWithDrive();

        Assert.Equal(Strings.Games_InstalledEmpty, vm.InstalledEmptyText);
        Assert.Equal(Strings.Reason_NothingToAdd, vm.AddToDriveDisabledReason);
        Assert.Equal("Escolha um jogo na lista.", vm.RenameDisabledReason);
        Assert.Equal(Strings.Reason_ChooseGame, vm.DeleteDisabledReason);
        Assert.Equal("", vm.AddFilesDisabledReason);
        Assert.Equal("", vm.RefreshDisabledReason);
    }

    [Fact]
    public async Task Games_with_rows_have_no_empty_text_and_the_reason_follows_the_kind_of_game()
    {
        _backend.OnDrive.Add(new InstalledGame(Sample.Code, "Final Fantasy X", GameStorage.IsoDvd, Path.Combine(StickRoot, "DVD", "a.iso"), 1_000, []));
        _backend.OnDrive.Add(new InstalledGame(new GameCode("SLES_545.55"), "PES 6", GameStorage.Ul, Path.Combine(StickRoot, "ul.cfg"), 1_000, []));
        _backend.OnDrive.Add(new InstalledGame(null, "Crash", GameStorage.Ps1, Path.Combine(StickRoot, "POPS", "Crash.VCD"), 500, []));
        var vm = await GamesWithDrive();

        Assert.Equal("", vm.InstalledEmptyText);
        Assert.Equal(Strings.Reason_ChooseGame, vm.HashDisabledReason);

        vm.Selected = vm.Installed.Single(g => g.Title == "Final Fantasy X");
        Assert.Equal("", vm.HashDisabledReason);
        Assert.Equal("", vm.ConvertDisabledReason);
        Assert.Equal("", vm.RenameDisabledReason);

        vm.Selected = vm.Installed.Single(g => g.Title == "PES 6");
        Assert.Equal("", vm.ConvertDisabledReason);   // a split game goes back to ISO

        vm.Selected = vm.Installed.Single(g => g.Title == "Crash");
        Assert.Equal(Strings.Reason_NotForPs1, vm.HashDisabledReason);
        Assert.Equal(Strings.Reason_NotForPs1, vm.ConvertDisabledReason);
        Assert.Equal("", vm.ConfigureDisabledReason);   // PS1 has its own window
        Assert.Equal(Strings.Reason_CheatsPs1, vm.CheatsDisabledReason);
    }

    [Fact]
    public async Task Add_to_drive_says_why_when_nothing_in_the_list_can_be_added()
    {
        _backend.ToPrepare.Add(Sample.Broken());
        var vm = await GamesWithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        Assert.Equal("", vm.PendingEmptyText);
        Assert.Equal(Strings.Reason_NothingReady, vm.AddToDriveDisabledReason);

        vm.Pending.Clear();
        _backend.ToPrepare.Clear();
        _backend.ToPrepare.Add(Sample.Pending());
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Equal("", vm.AddToDriveDisabledReason);
        Assert.True(vm.AddToDriveCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_busy_screen_says_to_wait_and_the_reason_is_raised_when_it_changes()
    {
        var vm = await GamesWithDrive();
        var raised = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.IsLocked = true;

        Assert.Equal("Espere a operação em andamento terminar.", vm.AddFilesDisabledReason);
        Assert.Contains(nameof(GamesViewModel.AddFilesDisabledReason), raised);
        Assert.Contains(nameof(GamesViewModel.AddToDriveDisabledReason), raised);
        Assert.Contains(nameof(GamesViewModel.RefreshDisabledReason), raised);
    }

    [Fact]
    public async Task Every_reason_of_Games_agrees_with_the_command_it_explains()
    {
        _backend.OnDrive.Add(new InstalledGame(Sample.Code, "Final Fantasy X", GameStorage.IsoDvd, Path.Combine(StickRoot, "DVD", "a.iso"), 1_000, []));
        _backend.OnDrive.Add(new InstalledGame(null, "Crash", GameStorage.Ps1, Path.Combine(StickRoot, "POPS", "Crash.VCD"), 500, []));
        _backend.ToPrepare.Add(Sample.Pending());

        void Agree(GamesViewModel vm)
        {
            (ICommand Command, string Reason)[] pairs =
            [
                (vm.AddToDriveCommand, vm.AddToDriveDisabledReason), (vm.AddFilesCommand, vm.AddFilesDisabledReason),
                (vm.AddFolderCommand, vm.AddFolderDisabledReason), (vm.ReadFromDiscCommand, vm.ReadFromDiscDisabledReason),
                (vm.RefreshCommand, vm.RefreshDisabledReason), (vm.FillArtCommand, vm.FillArtDisabledReason),
                (vm.ImportArtFolderCommand, vm.ImportArtFolderDisabledReason), (vm.FixNamesCommand, vm.FixNamesDisabledReason),
                (vm.LeftoversCommand, vm.LeftoversDisabledReason), (vm.ExportListCommand, vm.ExportListDisabledReason),
                (vm.RenameCommand, vm.RenameDisabledReason), (vm.DeleteCommand, vm.DeleteDisabledReason),
                (vm.HashCommand, vm.HashDisabledReason), (vm.ConvertCommand, vm.ConvertDisabledReason),
                (vm.ConvertManyCommand, vm.ConvertManyDisabledReason),
                (vm.ConfigureCommand, vm.ConfigureDisabledReason), (vm.CheatsCommand, vm.CheatsDisabledReason),
            ];
            foreach (var (command, reason) in pairs)
                Assert.True(command.CanExecute(null) == (reason.Length == 0), $"{command.GetType().Name} {reason}");
        }

        Agree(NewGames());                                  // no drive
        var vm = await GamesWithDrive();
        Agree(vm);                                          // drive, no selection
        await vm.AddPathsAsync([@"C:\isos"]);
        foreach (var game in vm.Installed)
        {
            vm.Selected = game;
            Agree(vm);                                      // a PS2 game, a PS1 game
        }
        vm.IsLocked = true;
        Agree(vm);                                          // busy
    }

    // ---- Apps ----

    [Fact]
    public async Task Apps_say_to_choose_a_drive_then_that_the_stick_has_none_and_why_buttons_are_off()
    {
        var vm = new AppsViewModel(new FakeAppsBackend(), _dialogs, () => false);

        Assert.Equal(Strings.Apps_StickEmptyNoDrive, vm.StickEmptyText);
        Assert.Equal("Escolha um pendrive primeiro.", vm.InstallLocalDisabledReason);
        Assert.Equal(Strings.Reason_NoDrive, vm.UpdateDisabledReason);

        await vm.SetDriveAsync(new DriveTarget(StickRoot, TargetFileSystem.ExFat, Free));
        await vm.OpenedAsync();

        Assert.Equal(Strings.Apps_StickEmpty, vm.StickEmptyText);
        Assert.Equal("", vm.InstallLocalDisabledReason);
        Assert.Equal("Escolha um app na lista.", vm.UpdateDisabledReason);
        Assert.Equal(Strings.Reason_ChooseApp, vm.RemoveDisabledReason);
    }

    [Fact]
    public async Task Apps_update_says_when_the_chosen_app_has_no_newer_version()
    {
        var recipe = new AppRecipe("opl", AppKind.App, "Open PS2 Loader", "Abre os jogos.", "github.com/exemplo", "OPL", "OPNPS2LD.ELF",
            null, "OPNPS2LD.ELF", null, null, null, null, null, ["OPNPS2LD.ELF"], null);
        var backend = new FakeAppsBackend
        {
            Snapshot = new AppsSnapshot(
                [new StickApp("Open PS2 Loader", Path.Combine(StickRoot, "APPS", "OPL"), "OPNPS2LD.ELF", AppState.UpToDate, "opl", "1.2", null, null, null)],
                [new CatalogEntry(recipe, true, "04/12/2026")], null),
        };
        var vm = new AppsViewModel(backend, _dialogs, () => false);
        await vm.SetDriveAsync(new DriveTarget(StickRoot, TargetFileSystem.ExFat, Free));
        await vm.OpenedAsync();

        Assert.Equal("", vm.StickEmptyText);
        vm.SelectedStick = vm.OnStick.Single();
        Assert.Equal(Strings.Reason_NoUpdate, vm.UpdateDisabledReason);
        Assert.Equal("", vm.RemoveDisabledReason);
    }

    [Theory]
    [InlineData(false, false, true, "Opções de gravação: jogo inteiro · só o nome")]
    [InlineData(false, false, false, "Opções de gravação: jogo inteiro · nome com o código")]
    [InlineData(true, false, false, "Opções de gravação: em partes de 1 GB")]
    [InlineData(true, false, true, "Opções de gravação: em partes de 1 GB")]
    [InlineData(false, true, true, "Opções de gravação: compactado (ZSO) · só o nome")]
    public void The_options_header_shows_what_will_be_written(bool oldOpl, bool zso, bool newNames, string expected)
    {
        var vm = NewGames();
        var raised = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.OldOpl = oldOpl;
        vm.Zso = zso;
        vm.NewNames = newNames;

        Assert.Equal(expected, vm.OptionsSummary);
        if (oldOpl || zso || newNames) Assert.Contains(nameof(GamesViewModel.OptionsSummary), raised);
    }

    [Fact]
    public async Task Apps_reasons_agree_with_their_commands()
    {
        var recipe = new AppRecipe("opl", AppKind.App, "Open PS2 Loader", "Abre os jogos.", "github.com/exemplo", "OPL", "OPNPS2LD.ELF",
            null, "OPNPS2LD.ELF", null, null, null, null, null, ["OPNPS2LD.ELF"], null);
        var backend = new FakeAppsBackend
        {
            Snapshot = new AppsSnapshot(
                [new StickApp("Open PS2 Loader", Path.Combine(StickRoot, "APPS", "OPL"), "OPNPS2LD.ELF", AppState.UpdateAvailable, "opl", "1.1", null, null, null)],
                [new CatalogEntry(recipe, true, "04/12/2026")], null),
        };
        var vm = new AppsViewModel(backend, _dialogs, () => false);

        void Agree()
        {
            var row = vm.SelectedStick;
            (ICommand Command, object? Parameter, string Reason)[] pairs =
            [
                (vm.CheckNowCommand, null, vm.CheckNowDisabledReason), (vm.InstallLocalCommand, null, vm.InstallLocalDisabledReason),
                (vm.BuildKitCommand, null, vm.BuildKitDisabledReason), (vm.InstallCommand, null, vm.InstallDisabledReason),
                (vm.RereadCommand, null, vm.CheckNowDisabledReason),
            ];
            foreach (var (command, parameter, reason) in pairs)
                Assert.True(command.CanExecute(parameter) == (reason.Length == 0), $"{command.GetType().Name} {reason}");
            // Atualizar and Remover also need a chosen app (the screen's own triggers); the drive part must agree.
            Assert.Equal(vm.UpdateCommand.CanExecute(row), vm.UpdateDisabledReason.Length == 0 || (row is null || !row.CanUpdate) && vm.UpdateCommand.CanExecute(row));
            if (vm.RemoveDisabledReason == Strings.Reason_NoDrive || vm.RemoveDisabledReason == Strings.Reason_Busy)
                Assert.False(vm.RemoveCommand.CanExecute(row));
            else if (row is not null) Assert.True(vm.RemoveCommand.CanExecute(row));
        }

        Agree();                                                    // no drive
        await vm.SetDriveAsync(new DriveTarget(StickRoot, TargetFileSystem.ExFat, Free));
        await vm.OpenedAsync();
        Agree();                                                    // drive, nothing chosen
        vm.SelectedStick = vm.OnStick.Single();
        Agree();                                                    // an app with a newer version
        Assert.Equal("", vm.UpdateDisabledReason);
        vm.IsLocked = true;
        Agree();                                                    // busy
        Assert.Equal(Strings.Reason_Busy, vm.UpdateDisabledReason);
    }

    // ---- Atualizar pendrive ----

    private ClientViewModel NewClient() => new(new FakeClientBackend(), new FakeArtService(), _dialogs);

    [Fact]
    public void Client_without_a_drive_says_to_choose_one_and_the_lists_say_they_are_empty()
    {
        var vm = NewClient();

        Assert.Equal("Escolha um pendrive primeiro.", vm.NextDisabledReason);
        Assert.NotEqual("", vm.StartDisabledReason);
        Assert.Equal(Strings.Client_ResultsEmptyNoLibrary, vm.ResultsEmptyText);
        Assert.Equal(Strings.Client_KeepEmpty, vm.KeepEmptyText);
    }

    [Fact]
    public void Client_search_with_no_hit_says_so()
    {
        var vm = NewClient();
        var raised = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Query = "xyz";

        Assert.Contains(nameof(ClientViewModel.ResultsEmptyText), raised);
    }

    [Fact]
    public async Task Client_next_and_start_reasons_agree_with_their_commands()
    {
        var backend = new FakeClientBackend
        {
            Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]),
            Settings = new AppSettings(@"C:\acervo-de-teste"),
            Library = [],
            BackupDrives = [],
        };
        var vm = new ClientViewModel(backend, new FakeArtService(), _dialogs);
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.NotEqual("", vm.NextDisabledReason);

        await vm.SetDriveAsync(Target());
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.Equal("", vm.NextDisabledReason);

        await vm.NextCommand.ExecuteAsync(null);   // step 3
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.Equal(Strings.Reason_ClientChooseMode, vm.NextDisabledReason);
        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.NotEqual("", vm.StartDisabledReason);
    }

    // ---- shortcuts ----

    private MainViewModel Main()
    {
        _drives.Drives.Add(new DriveChoice(Root, "PS2", "exFAT", 10 * Gib, 32 * Gib, false));
        _drives.Targets[Root] = Target();
        var client = new FakeClientBackend { Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]), Settings = new AppSettings(@"C:\acervo-de-teste"), Library = [], BackupDrives = [] };
        return new MainViewModel(new DriveViewModel(_drives, _dialogs), new GamesViewModel(_backend, new FakeArtService(), _drives, _dialogs),
            FakeFormat.Screen(_dialogs), new ClientViewModel(client, new FakeArtService(), _dialogs), new SettingsViewModel(client, _dialogs),
            new AppsViewModel(new FakeAppsBackend(), _dialogs, () => false), Ui.Themes());
    }

    [Fact]
    public async Task F5_refreshes_the_screen_in_front_and_Ctrl_O_adds_games_only_in_Jogos()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        main.CurrentPage = main.Games;
        _dialogs.IsoFiles.Enqueue([]);
        Assert.True(main.RefreshCurrent.CanExecute(null));
        Assert.True(main.AddFilesCurrent.CanExecute(null));
        main.AddFilesCurrent.Execute(null);
        Assert.Empty(_dialogs.IsoFiles);   // "Escolher ISOs" asked for the files

        main.CurrentPage = main.Settings;
        Assert.False(main.RefreshCurrent.CanExecute(null));
        Assert.False(main.AddFilesCurrent.CanExecute(null));
        main.CurrentPage = main.FormatPage;
        Assert.False(main.AddFilesCurrent.CanExecute(null));
    }

    [Fact]
    public async Task F5_does_nothing_while_the_screen_is_busy()
    {
        var main = Main();
        await main.Drive.RefreshAsync();
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        main.CurrentPage = main.Games;
        main.Games.IsLocked = true;

        Assert.False(main.RefreshCurrent.CanExecute(null));
        Assert.False(main.AddFilesCurrent.CanExecute(null));
    }

    [Fact]
    public void The_window_binds_F5_and_Ctrl_O_and_no_key_deletes_a_game()
    {
        var xaml = File.ReadAllText(Path.Combine(AppSource(), "MainWindow.xaml"));
        Assert.Contains("Key=\"F5\"", xaml);
        Assert.Contains("Key=\"O\" Modifiers=\"Control\"", xaml);
        Assert.DoesNotContain("Key=\"Delete\"", xaml);
        Assert.DoesNotContain("Key=\"Del\"", xaml);
    }

    private static string AppSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("PS2Kit.sln não encontrado."), "src", "PS2Kit.App");
    }

    // ---- the tooltip on a disabled button (real controls) ----

    [Fact]
    public void A_reason_shows_as_tooltip_even_on_a_disabled_button_and_the_description_comes_back() => Ui.Run(async () =>
    {
        var button = new Button { Content = "Teste", IsEnabled = false, ToolTip = "Descrição do botão" };
        Ui.Host(button);
        await Ui.Settle();

        DisabledReason.SetText(button, "Escolha um pendrive primeiro.");
        Assert.Equal("Escolha um pendrive primeiro.", button.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(button));

        DisabledReason.SetText(button, "");
        Assert.Equal("Descrição do botão", button.ToolTip);

        var plain = new Button { Content = "Sem descrição", IsEnabled = false };
        DisabledReason.SetText(plain, "Espere a operação em andamento terminar.");
        Assert.Equal("Espere a operação em andamento terminar.", plain.ToolTip);
        DisabledReason.SetText(plain, "");
        Assert.Null(plain.ToolTip);

        // A bound description (the button "Converter ISO ↔ ZSO…" / "Voltar para ISO…") comes back still bound.
        var source = new System.Collections.ObjectModel.ObservableCollection<string> { "Descrição ligada" };
        var bound = new Button { Content = "Ligado", IsEnabled = false, DataContext = source };
        System.Windows.Data.BindingOperations.SetBinding(bound, FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("[0]"));
        Ui.Host(bound);
        await Ui.Settle();
        DisabledReason.SetText(bound, "Escolha um jogo na lista.");
        Assert.Equal("Escolha um jogo na lista.", bound.ToolTip);
        DisabledReason.SetText(bound, "");
        Assert.Equal("Descrição ligada", bound.ToolTip);
        source[0] = "Outra descrição";
        await Ui.Settle();
        Assert.Equal("Outra descrição", bound.ToolTip);
    });

    [Fact]
    public void The_Games_screen_puts_the_reasons_on_its_buttons_and_the_empty_text_over_its_lists() => Ui.Run(async () =>
    {
        var vm = NewGames();
        var view = new GamesView { DataContext = vm };
        Ui.Host(view);
        await Ui.Settle();

        var add = (Button)view.FindName("AddToDriveButton")!;
        Assert.False(add.IsEnabled);
        Assert.Equal(Strings.Reason_NoDrive, add.ToolTip);
        Assert.Contains(Ui.All<TextBlock>(view), t => t.IsVisible && t.Text == Strings.Games_InstalledEmptyNoDrive);
        Assert.Contains(Ui.All<TextBlock>(view), t => t.IsVisible && t.Text == Strings.Games_PendingEmpty);

        vm.IsLocked = true;
        await Ui.Settle();
        Assert.Equal(Strings.Reason_NoDrive, add.ToolTip);
    });

    [Fact]
    public void The_main_buttons_have_access_keys()
    {
        Assert.Contains('_', Strings.Client_Next);
        Assert.DoesNotContain('_', Strings.Client_Start);   // the red button has no access key
        var games = File.ReadAllText(Path.Combine(AppSource(), "Views", "GamesView.xaml"));
        Assert.Contains("Strings.Games_AddToDriveButton", games);
        Assert.Contains('_', Strings.Games_AddToDriveButton);
        Assert.Contains('_', Strings.Games_AddFilesButton);
    }
}
