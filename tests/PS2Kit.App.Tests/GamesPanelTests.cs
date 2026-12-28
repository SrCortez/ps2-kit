using System.Net.Http;
using System.Windows.Controls;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>The "No pendrive" panel: PS1 rows, cover and disc columns, the filter, the selection and its details.</summary>
public sealed class GamesPanelTests
{
    // Never created: the fakes answer for the drive, so no real drive is touched.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-panel-tests-" + Guid.NewGuid().ToString("N"));
    private const long Free = 50L * 1024 * 1024 * 1024;

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeArtService _ps1Art = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private async Task<GamesViewModel> WithDrive()
    {
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs, _ps1Art);
        await vm.SetDriveAsync(target);
        return vm;
    }

    private static InstalledGame Ps2(string title, string code = "SLUS_203.12", params string[] art) =>
        new(new GameCode(code), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", title + ".iso"), 1_000, art);

    private static InstalledGame Ps1(string stem, string? code = "SCUS_944.26", params string[] art) =>
        new(code is null ? null : new GameCode(code), stem, GameStorage.Ps1, Path.Combine(Root, "POPS", stem + ".VCD"), 500, art);

    [Fact]
    public void Ps1_game_shows_type_ps1_and_no_disc_column()
    {
        var row = new InstalledGameViewModel(Ps1("Crash", art: ["COV"]));

        Assert.Equal("PS1", row.StorageText);
        Assert.Equal("—", row.DiscText);
        Assert.Equal("Sim", row.CoverText);
        Assert.True(row.IsPs1);
        Assert.Equal("XX.Crash.ELF", row.ArtKey);
    }

    [Fact]
    public void Cover_and_disc_columns_follow_the_art()
    {
        var row = new InstalledGameViewModel(Ps2("Final Fantasy X", art: ["COV"]));

        Assert.True(row.HasCover);
        Assert.False(row.HasDisc);
        Assert.Equal("Sim", row.CoverText);
        Assert.Equal("Não", row.DiscText);
        Assert.Equal("SLUS_203.12", row.ArtKey);
        Assert.False(row.IsPs1);

        var withDisc = new InstalledGameViewModel(Ps2("Tekken 5", "SLUS_210.59", "ico"));
        Assert.Equal("Não", withDisc.CoverText);
        Assert.Equal("Sim", withDisc.DiscText);
    }

    [Fact]
    public async Task Filter_shows_only_games_without_cover()
    {
        _backend.OnDrive.Add(Ps2("Final Fantasy X", "SLUS_203.12", "COV"));
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59"));
        _backend.OnDrive.Add(Ps1("Crash"));
        var vm = await WithDrive();

        Assert.Equal(["Crash", "Final Fantasy X", "Tekken 5"], vm.Shown.Select(g => g.Title));

        vm.Filter = GameFilter.NoCover;
        Assert.Equal(["Crash", "Tekken 5"], vm.Shown.Select(g => g.Title));
        Assert.Null(vm.FilterEmptyText);

        vm.Filter = GameFilter.All;
        Assert.Equal(3, vm.Shown.Count);
    }

    [Fact]
    public async Task Filter_with_every_cover_shows_the_notice()
    {
        _backend.OnDrive.Add(Ps2("Final Fantasy X", "SLUS_203.12", "COV"));
        var vm = await WithDrive();
        Assert.Null(vm.FilterEmptyText);

        vm.Filter = GameFilter.NoCover;

        Assert.Empty(vm.Shown);
        Assert.Equal("Nenhum jogo neste filtro.", vm.FilterEmptyText);
    }

    [Fact]
    public async Task Filter_on_an_empty_drive_shows_no_notice()
    {
        var vm = await WithDrive();
        vm.Filter = GameFilter.NoCover;
        Assert.Null(vm.FilterEmptyText);
    }

    [Fact]
    public async Task Filter_stays_on_after_a_rescan()
    {
        _backend.OnDrive.Add(Ps2("Final Fantasy X", "SLUS_203.12", "COV"));
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59"));
        var vm = await WithDrive();
        vm.Filter = GameFilter.NoCover;

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(["Tekken 5"], vm.Shown.Select(g => g.Title));
    }

    [Fact]
    public async Task Selection_survives_a_rescan()
    {
        _backend.OnDrive.Add(Ps2("Final Fantasy X", "SLUS_203.12"));
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59"));
        _backend.OnDrive.Add(Ps1("Crash"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single(g => g.Title == "Tekken 5");
        var before = vm.Selected;

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.NotNull(vm.Selected);
        Assert.NotSame(before, vm.Selected);
        Assert.Equal(before.Model.Path, vm.Selected!.Model.Path);
        Assert.Contains(vm.Selected, vm.Shown);

        vm.Selected = vm.Shown.Single(g => g.IsPs1);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Crash", vm.Selected?.Title);
    }

    [Fact]
    public async Task Selection_of_a_ul_game_survives_a_rescan_by_its_code()
    {
        _backend.OnDrive.Add(new InstalledGame(new GameCode("SLES_545.55"), "PES 6", GameStorage.Ul, Path.Combine(Root, "ul.cfg"), 1, []));
        _backend.OnDrive.Add(new InstalledGame(new GameCode("SLES_111.11"), "Outro", GameStorage.Ul, Path.Combine(Root, "ul.cfg"), 1, []));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single(g => g.Title == "PES 6");

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("PES 6", vm.Selected?.Title);
    }

    [Fact]
    public async Task Selected_game_shows_cover_and_disc_from_the_drive()
    {
        _backend.OnDrive.Add(Ps2("Final Fantasy X", "SLUS_203.12", "COV", "ICO"));
        _art.OnDrive[ArtType.COV] = @"E:\ART\SLUS_203.12_COV.jpg";
        _art.OnDrive[ArtType.ICO] = @"E:\ART\SLUS_203.12_ICO.png";
        var vm = await WithDrive();
        Assert.Null(vm.SelectedCoverPath);

        vm.Selected = vm.Shown[0];

        Assert.Equal(@"E:\ART\SLUS_203.12_COV.jpg", vm.SelectedCoverPath);
        Assert.Equal(@"E:\ART\SLUS_203.12_ICO.png", vm.SelectedDiscPath);

        vm.Selected = null;
        Assert.Null(vm.SelectedCoverPath);
        Assert.Null(vm.SelectedDiscPath);
    }

    [Fact]
    public async Task Selected_ps1_game_shows_the_cover_of_the_ps1_service()
    {
        _backend.OnDrive.Add(Ps1("Crash", art: ["COV"]));
        _art.OnDrive[ArtType.COV] = @"E:\ART\wrong.jpg";
        _ps1Art.OnDrive[ArtType.COV] = @"E:\ART\XX.Crash.ELF_COV.jpg";
        var vm = await WithDrive();

        vm.Selected = vm.Shown[0];

        Assert.Equal(@"E:\ART\XX.Crash.ELF_COV.jpg", vm.SelectedCoverPath);
        Assert.Null(vm.SelectedDiscPath);
    }

    [Fact]
    public async Task Ps1_art_opens_with_the_ps1_service_and_key()
    {
        _backend.OnDrive.Add(Ps1("Crash"));
        _ps1Art.WithSingle(ArtType.COV);
        _art.WithSingle(ArtType.COV);
        var vm = await WithDrive();

        vm.OpenArtCommand.Execute(vm.Shown[0]);
        var picker = Assert.Single(_dialogs.OpenedPickers);
        await picker.LoadAsync();
        await picker.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["XX.Crash.ELF"], _ps1Art.InstallKeys);
        Assert.Empty(_art.InstallKeys);
    }

    [Fact]
    public async Task Ps1_art_without_code_does_not_open_the_picker()
    {
        _backend.OnDrive.Add(Ps1("Sem Codigo", code: null));
        var vm = await WithDrive();

        vm.OpenArtCommand.Execute(vm.Shown[0]);

        Assert.Empty(_dialogs.OpenedPickers);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Ps2_art_warns_when_another_copy_shares_the_code()
    {
        _backend.OnDrive.Add(Ps2("Final Fantasy X", "SLUS_203.12"));
        _backend.OnDrive.Add(Ps2("Final Fantasy X (copia)", "SLUS_203.12"));
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59"));
        var vm = await WithDrive();

        vm.OpenArtCommand.Execute(vm.Shown.Single(g => g.Title == "Final Fantasy X"));
        vm.OpenArtCommand.Execute(vm.Shown.Single(g => g.Title == "Tekken 5"));

        Assert.NotNull(_dialogs.OpenedPickers[0].SharedNotice);
        Assert.Null(_dialogs.OpenedPickers[1].SharedNotice);
    }

    [Fact]
    public async Task Duplicate_warning_ignores_ps1_games()
    {
        _backend.OnDrive.Add(Ps2("Final Fantasy X", "SLUS_203.12"));
        _backend.OnDrive.Add(Ps1("Crash", "SLUS_203.12"));
        _backend.OnDrive.Add(Ps1("Crash 2", "SCUS_944.26"));
        _backend.OnDrive.Add(Ps1("Crash 3", "SCUS_944.26"));
        var vm = await WithDrive();

        Assert.Null(vm.DuplicatesOnDrive);
    }

    [Fact]
    public void Screen_lists_the_shown_games_and_details_the_selected_one() => Ui.Run(async () =>
    {
        _backend.OnDrive.Add(Ps2("Final Fantasy X", "SLUS_203.12", "COV"));
        _backend.OnDrive.Add(Ps1("Crash"));
        var vm = await WithDrive();
        var view = new GamesView { DataContext = vm };
        Ui.Host(view);
        await Ui.Settle();

        var grid = Ui.All<DataGrid>(view).Single(g => ReferenceEquals(g.ItemsSource, vm.Shown));
        Assert.Equal(["Nome", "Código", "Tipo", "Tamanho", "Capa", "Disco", "Config", "Cheats"], grid.Columns.Select(c => c.Header));
        Assert.DoesNotContain(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, "Trocar artes…"));

        grid.SelectedItem = vm.Shown.Single(g => g.IsPs1);
        await Ui.Settle();
        Assert.Equal("Crash", vm.Selected?.Title);
        Assert.Contains(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, "Trocar artes…"));
        Assert.Contains(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, "Configurar…") && b.IsEnabled);   // its own window
        Assert.Contains(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, "Cheats…") && !b.IsEnabled);

        Assert.Contains(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, "Exportar lista…"));
        Assert.Contains(Ui.All<TextBlock>(view), t => t.IsVisible && t.Text == vm.StatsLine && vm.StatsLine is not null);
        Ui.All<ComboBox>(view).Single(c => c.ItemsSource is not null && c.Items.Count == 5).SelectedValue = GameFilter.NoCover;
        vm.Selected = null;
        _backend.OnDrive.RemoveAt(1);
        await vm.RefreshCommand.ExecuteAsync(null);
        await Ui.Settle();
        Assert.Contains(Ui.All<TextBlock>(view), t => t.IsVisible && t.Text == "Nenhum jogo neste filtro.");
    });

    [Fact]
    public async Task Panel_busy_turns_the_drive_commands_off_and_holds_the_drive()
    {
        var vm = await WithDrive();
        Assert.True(vm.IsIdle);
        Assert.True(vm.RefreshCommand.CanExecute(null));

        vm.IsPanelBusy = true;

        Assert.False(vm.IsIdle);
        Assert.True(vm.IsUsingDrive);
        Assert.False(vm.RefreshCommand.CanExecute(null));
        Assert.False(vm.ImportArtFolderCommand.CanExecute(null));

        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Equal("Espere terminar o que está sendo feito no pendrive para fazer isso.", vm.StatusMessage);
    }

    private static InstalledGame Ul(string title, string code = "SLUS_215.03") =>
        new(new GameCode(code), title, GameStorage.Ul, Path.Combine(Root, "ul.cfg"), 1_000, []);

    [Fact]
    public async Task Rename_suggests_the_title_from_the_base()
    {
        _backend.OnDrive.Add(Ps2("God Hand Old", "SLUS_215.03"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal("GOD HAND", _dialogs.Renames.Single().Text);
    }

    [Fact]
    public async Task Rename_suggests_the_current_title_when_offline()
    {
        _backend.OnDrive.Add(Ps2("God Hand Old", "SLUS_215.03"));
        _backend.TitlesError = new HttpRequestException();
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal("God Hand Old", _dialogs.Renames.Single().Text);
    }

    [Fact]
    public void Final_name_has_the_code()
    {
        var iso = Ps2("old", "SLUS_215.03");
        Assert.Equal("SLUS_215.03.GOD HAND.iso", new RenameViewModel(iso, GameNaming.Default, "GOD HAND").FinalName);
        Assert.Equal("GOD HAND", new RenameViewModel(Ul("old"), IsoNaming.Old, "GOD HAND").FinalName);
    }

    [Fact]
    public void Rename_accepts_only_a_real_change_and_a_case_change_counts()
    {
        var vm = new RenameViewModel(Ps2("God Hand", "SLUS_215.03"), IsoNaming.New, "God Hand");
        Assert.Equal("God Hand.iso", vm.CurrentName);
        Assert.False(vm.CanAccept);

        vm.Text = "GOD HAND";
        Assert.True(vm.CanAccept);

        vm.Text = "  ?? ";
        Assert.False(vm.CanAccept);
    }

    [Fact]
    public void Long_names_warn_while_typing()
    {
        var iso = new RenameViewModel(Ps2("x"), IsoNaming.New, "short");
        Assert.Null(iso.LimitWarning);
        iso.Text = new string('a', 70);
        Assert.Equal(Strings.Rename_TooLongIso, iso.LimitWarning);

        var ul = new RenameViewModel(Ul("x"), IsoNaming.New, "short");
        ul.Text = new string('a', 33);
        Assert.Equal(Strings.Rename_TooLongUl, ul.LimitWarning);
        ul.Text = new string('a', 32);
        Assert.Null(ul.LimitWarning);
    }

    [Fact]
    public async Task Rename_sends_the_final_name_and_reselects()
    {
        var game = Ps2("God Hand Old", "SLUS_215.03");
        _backend.OnDrive.Add(game);
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single(g => g.Title == "God Hand Old");
        _dialogs.OnRename = _ => true;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal((game, "SLUS_215.03.GOD HAND.iso"), _backend.Renames.Single());
        Assert.EndsWith("SLUS_215.03.GOD HAND.iso", vm.Selected?.Model.Path);
        Assert.False(vm.StatusIsError);
        Assert.Equal(Strings.Games_Renamed, vm.StatusMessage);
    }

    [Fact]
    public async Task Rename_cancelled_changes_nothing()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Empty(_backend.Renames);
    }

    [Fact]
    public async Task Rename_refusal_shows_its_message()
    {
        _backend.OnDrive.Add(Ps2("God Hand Old", "SLUS_215.03"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        _backend.RenameError = new StickEditException("Já existe um jogo com este nome no pendrive. Escolha outro nome.");
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnRename = _ => true;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal("Já existe um jogo com este nome no pendrive. Escolha outro nome.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    // E-07: the exception behind a fixed text is not thrown away: it goes to erros.log, and a known cause adds its advice.
    [Fact]
    public async Task Rename_failure_is_recorded_and_a_full_stick_says_so()
    {
        _backend.OnDrive.Add(Ps2("God Hand Old", "SLUS_215.03"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        _backend.RenameError = new IOException("marca-renomear-cheio", unchecked((int)0x80070070));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnRename = _ => true;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal($"{Strings.Games_RenameFailed} {Strings.Error_DoDiskFull}", vm.StatusMessage);
        Assert.DoesNotContain("marca-renomear-cheio", vm.StatusMessage);
        Assert.Contains("marca-renomear-cheio", TestErrorLog.Read());
    }

    [Fact]
    public async Task Rename_io_error_says_what_to_do()
    {
        _backend.OnDrive.Add(Ps2("God Hand Old", "SLUS_215.03"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        _backend.RenameError = new IOException("locked");
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnRename = _ => true;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Games_RenameFailed, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Rename_failure_rereads_the_list_and_keeps_the_error()
    {
        _backend.OnDrive.Add(Ps2("God Hand Old", "SLUS_215.03"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        _backend.RenameError = new IOException("locked");
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnRename = _ => true;
        var scans = 0;
        _backend.OnScan = () => scans++;

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal(1, scans);
        Assert.Equal(Strings.Games_RenameFailed, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Rename_holds_the_panel_while_it_writes()
    {
        _backend.OnDrive.Add(Ps2("God Hand Old", "SLUS_215.03"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnRename = _ => true;
        bool? busy = null;
        _backend.RenameErrorFor = _ => { busy = vm.IsPanelBusy; return null; };

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.True(busy);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Rename_success_keeps_the_error_of_a_failed_reread()
    {
        _backend.OnDrive.Add(Ps2("God Hand Old", "SLUS_215.03"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnRename = _ => true;
        _backend.OnScan = () => throw new IOException("gone");

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.True(vm.StatusIsError);
        Assert.Contains(Strings.Games_ScanFailed, vm.StatusMessage);
    }

    [Fact]
    public async Task Rename_without_a_code_says_so_and_opens_nothing()
    {
        _backend.OnDrive.Add(new InstalledGame(null, "Mystery", GameStorage.IsoDvd, Path.Combine(Root, "DVD", "Mystery.iso"), 1_000, []));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Renames);
        Assert.Equal(Strings.Games_RenameNoCode, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Rename_is_off_while_the_queue_copies()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.AddGate = new TaskCompletionSource();
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        Assert.True(vm.RenameCommand.CanExecute(null));
        await vm.AddPathsAsync([@"C:\isos"]);

        var queue = vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.True(vm.IsAdding);
        Assert.False(vm.RenameCommand.CanExecute(null));
        await vm.CancelAddingAndWaitAsync();
        await queue;
    }

    [Fact]
    public async Task Rename_is_off_without_a_selection_and_on_for_ps1()
    {
        _backend.OnDrive.Add(Ps1("Crash"));
        var vm = await WithDrive();
        Assert.False(vm.RenameCommand.CanExecute(null));

        vm.Selected = vm.Shown.Single();

        Assert.True(vm.RenameCommand.CanExecute(null));
    }

    [Fact]
    public async Task Rename_ps1_writes_the_title()
    {
        var game = Ps1("Crash");
        _backend.OnDrive.Add(game);
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnRename = r => { r.Text = "Crash Bandicoot"; return true; };

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal((game, "Crash Bandicoot"), _backend.Ps1Renames.Single());
        Assert.Empty(_backend.Renames);
        Assert.Equal("Crash", _dialogs.Renames.Single().CurrentName);
        Assert.Equal(Strings.Games_Renamed, vm.StatusMessage);
        Assert.False(vm.StatusIsError);
        Assert.Equal("Crash Bandicoot", vm.Selected?.Title);
    }

    [Fact]
    public async Task Rename_ps1_without_apps_folder_says_what_to_do()
    {
        _backend.OnDrive.Add(Ps1("Crash"));
        _backend.RenamePs1Error = new StickEditException(Strings.Games_RenamePs1NoApps);
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnRename = r => { r.Text = "Crash Bandicoot"; return true; };

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal("Este jogo de PS1 não tem a pasta em APPS. Ponha o jogo de novo pelo Atualizar pendrive.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public void Rename_ps1_window_checks_the_title()
    {
        var vm = RenameViewModel.ForPs1(Ps1("Crash"));
        Assert.Equal("Crash", vm.Text);
        Assert.False(vm.CanAccept); // unchanged
        vm.Text = "  ";
        Assert.False(vm.CanAccept);
        Assert.Equal("Digite um nome.", vm.LimitWarning);
        vm.Text = new string('a', 70);
        Assert.False(vm.CanAccept);
        Assert.NotNull(vm.LimitWarning);
        vm.Text = "Crash Bandicoot";
        Assert.True(vm.CanAccept);
        Assert.Null(vm.LimitWarning);
        Assert.Equal("Crash Bandicoot", vm.FinalName);
    }

    [Fact]
    public async Task Filter_no_disc_hides_ps1_and_games_with_disc()
    {
        _backend.OnDrive.Add(Ps2("A", "SLUS_000.01", "ICO"));
        _backend.OnDrive.Add(Ps2("B", "SLUS_000.02", "COV"));
        _backend.OnDrive.Add(Ps1("Crash"));
        var vm = await WithDrive();

        vm.Filter = GameFilter.NoDisc;

        Assert.Equal(["B"], vm.Shown.Select(g => g.Title));
    }

    [Fact]
    public async Task Filter_no_cover_or_disc()
    {
        _backend.OnDrive.Add(Ps2("A", "SLUS_000.01", "ICO", "COV"));
        _backend.OnDrive.Add(Ps2("B", "SLUS_000.02", "COV"));
        _backend.OnDrive.Add(Ps2("C", "SLUS_000.03", "ICO"));
        _backend.OnDrive.Add(Ps1("Crash", art: ["COV"]));
        var vm = await WithDrive();

        vm.Filter = GameFilter.NoCoverOrDisc;

        Assert.Equal(["B", "C"], vm.Shown.Select(g => g.Title));
    }

    [Fact]
    public async Task Filter_with_cover()
    {
        _backend.OnDrive.Add(Ps2("A", "SLUS_000.01", "COV"));
        _backend.OnDrive.Add(Ps2("B", "SLUS_000.02"));
        var vm = await WithDrive();

        vm.Filter = GameFilter.WithCover;

        Assert.Equal(["A"], vm.Shown.Select(g => g.Title));
    }

    [Fact]
    public async Task Empty_filter_shows_the_text()
    {
        _backend.OnDrive.Add(Ps2("A", "SLUS_000.01", "COV"));
        var vm = await WithDrive();
        Assert.Null(vm.FilterEmptyText);

        vm.Filter = GameFilter.NoCover;

        Assert.Equal("Nenhum jogo neste filtro.", vm.FilterEmptyText);
        Assert.Equal(["Todos", "Sem capa", "Sem disco", "Sem capa ou sem disco", "Com capa"], vm.FilterChoices.Select(c => c.Text));
    }

    [Fact]
    public async Task Stats_line_follows_the_list()
    {
        var vm = await WithDrive();
        Assert.Null(vm.StatsLine);

        _backend.OnDrive.Add(Ps2("A", "SLUS_000.01"));
        _backend.OnDrive.Add(Ps1("Crash"));
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(StickStats.Line(_backend.OnDrive), vm.StatsLine);
        Assert.StartsWith("PS2: 1 jogo", vm.StatsLine);
    }

    [Fact]
    public async Task Export_saves_to_the_chosen_file()
    {
        _backend.OnDrive.Add(Ps2("A", "SLUS_000.01", "COV"));
        _backend.OnDrive.Add(Ps2("B", "SLUS_000.02"));
        var vm = await WithDrive();
        vm.Filter = GameFilter.NoCover; // the file still has every game
        var file = Path.Combine(Root, "lista.csv");
        _dialogs.SaveFiles.Enqueue(file);

        vm.ExportListCommand.Execute(null);

        var saved = _backend.SavedLists.Single();
        Assert.Equal(file, saved.Path);
        Assert.Equal(["A", "B"], saved.Games.Select(g => g.Title));
        Assert.Equal(("Exportar lista de jogos", "Jogos do pendrive.csv", "Planilha CSV|*.csv"), _dialogs.SavePicks.Single());
        Assert.Equal($"Lista salva em {file}.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public async Task Export_cancelled_does_nothing()
    {
        _backend.OnDrive.Add(Ps2("A", "SLUS_000.01"));
        var vm = await WithDrive();
        var before = vm.StatusMessage;

        vm.ExportListCommand.Execute(null);

        Assert.Empty(_backend.SavedLists);
        Assert.Equal(before, vm.StatusMessage);
    }

    [Fact]
    public async Task Export_write_error_says_what_to_do()
    {
        _backend.OnDrive.Add(Ps2("A", "SLUS_000.01"));
        _backend.SaveListError = new IOException("locked");
        var vm = await WithDrive();
        _dialogs.SaveFiles.Enqueue(Path.Combine(Root, "lista.csv"));

        vm.ExportListCommand.Execute(null);

        Assert.Equal("Não consegui salvar a lista. Escolha outra pasta e tente de novo.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Delete_asks_with_name_files_and_art()
    {
        _backend.OnDrive.Add(Ps2("God Hand", "SLUS_215.03", "COV"));
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single(g => g.Title == "God Hand");
        _backend.PlanFor = g => new DeletePlan(g, [g.Path], [], [Path.Combine(Root, "ART", "SLUS_215.03_COV.jpg")], null);

        await vm.DeleteCommand.ExecuteAsync(null);

        var question = _dialogs.DangerQuestions.Single();
        Assert.StartsWith("Apagar God Hand?", question);
        Assert.Contains(Strings.Delete_WhatGoes, question);
        Assert.Contains(@"DVD\God Hand.iso", question);
        Assert.Contains("As artes deste jogo também saem.", question);
        Assert.DoesNotContain("fica, com o cartão", question);
        Assert.Equal("Apagar", _dialogs.DangerConfirmTexts.Single());
        Assert.Equal(2, _backend.Plans.Single().All.Count);
    }

    [Fact]
    public async Task Delete_says_that_settings_cheats_and_card_stay()
    {
        _backend.OnDrive.Add(Ps2("God Hand", "SLUS_215.03"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _backend.PlanFor = g => new DeletePlan(g, [g.Path], [], [], null, ExtrasKept: true);

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.EndsWith(Strings.Delete_ExtrasKept, _dialogs.DangerQuestions.Single());
    }

    [Fact]
    public async Task Delete_lists_five_files_and_counts_the_rest()
    {
        _backend.OnDrive.Add(Ps2("Big"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        var parts = Enumerable.Range(1, 8).Select(n => Path.Combine(Root, "DVD", $"part{n}")).ToList();
        _backend.PlanFor = g => new DeletePlan(g, parts, [], [], null);

        await vm.DeleteCommand.ExecuteAsync(null);

        var question = _dialogs.DangerQuestions.Single();
        Assert.Contains(@"DVD\part5", question);
        Assert.DoesNotContain(@"DVD\part6", question);
        Assert.Contains("e mais 3 arquivos", question);
    }

    [Fact]
    public async Task Delete_of_ps1_says_the_saves_stay()
    {
        _backend.OnDrive.Add(Ps1("Crash"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _backend.PlanFor = g => new DeletePlan(g, [g.Path], [], [], Path.Combine(Root, "POPS", "Crash"));

        await vm.DeleteCommand.ExecuteAsync(null);

        var question = _dialogs.DangerQuestions.Single();
        Assert.Contains(@"A pasta POPS\Crash fica, com o cartão de memória, os saves e a configuração do jogo (CHEATS.TXT), que volta a valer se ele for copiado de novo.", question);
        Assert.Contains(@"POPS\Crash.VCD", question);
    }

    [Fact]
    public async Task Cancel_deletes_nothing()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.DangerAnswers.Enqueue(false);

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Empty(_backend.Deletes);
        Assert.Single(vm.Installed);
    }

    [Fact]
    public async Task Delete_removes_the_game_and_rereads_the_list()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single(g => g.Title == "God Hand");
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal("God Hand", _backend.Deletes.Single().Game.Title);
        Assert.Equal(["Tekken 5"], vm.Installed.Select(g => g.Title));
        Assert.Null(vm.Selected);
        Assert.Equal(Strings.Games_Deleted, vm.StatusMessage);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public async Task Delete_failure_is_shown_and_list_is_reread()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        _backend.DeleteFailures.Add(@"Não consegui apagar DVD\God Hand.iso.");
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.DangerAnswers.Enqueue(true);
        var scans = 0;
        _backend.OnScan = () => scans++;

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.True(vm.StatusIsError);
        Assert.Contains(@"Não consegui apagar DVD\God Hand.iso.", vm.StatusMessage);
        Assert.Contains("Alguns arquivos não saíram do pendrive", vm.StatusMessage);
        Assert.Equal(1, scans);
        Assert.Null(vm.Selected);
    }

    [Fact]
    public async Task Delete_holds_the_panel_while_it_writes()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.DangerAnswers.Enqueue(true);
        bool? busy = null;
        _backend.OnDelete = () => busy = vm.IsPanelBusy;

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.True(busy);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Delete_does_not_say_deleted_when_the_reread_fails()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.DangerAnswers.Enqueue(true);
        _backend.OnScan = () => throw new IOException("gone");

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.True(vm.StatusIsError);
        Assert.Contains(Strings.Games_ScanFailed, vm.StatusMessage);
    }

    [Fact]
    public async Task Delete_with_the_stick_pulled_shows_only_that()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        _backend.DeleteFailures.Add(StickGameEdits.StickMissingText);
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.True(vm.StatusIsError);
        Assert.Equal(StickGameEdits.StickMissingText, vm.StatusMessage);
    }

    [Fact]
    public async Task Delete_plan_io_error_says_what_to_do_and_rereads()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _backend.PlanFor = _ => throw new IOException("locked");
        var scans = 0;
        _backend.OnScan = () => scans++;

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.DangerQuestions);
        Assert.True(vm.StatusIsError);
        Assert.Contains("Feche o que estiver usando o pendrive e tente de novo.", vm.StatusMessage);
        Assert.Equal(1, scans);
    }

    [Fact]
    public async Task Delete_is_off_while_the_queue_copies_and_without_a_selection()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.AddGate = new TaskCompletionSource();
        var vm = await WithDrive();
        Assert.False(vm.DeleteCommand.CanExecute(null));
        vm.Selected = vm.Shown.Single();
        Assert.True(vm.DeleteCommand.CanExecute(null));
        await vm.AddPathsAsync([@"C:\isos"]);

        var queue = vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.True(vm.IsAdding);
        Assert.False(vm.DeleteCommand.CanExecute(null));
        await vm.CancelAddingAndWaitAsync();
        await queue;
    }

    [Fact]
    public async Task Fill_reports_covers_and_games_left_without()
    {
        _backend.OnDrive.Add(Ps2("Jogo X"));
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59"));
        _backend.FillReport = new(2, [("Jogo X", "não achei o código do jogo")]);
        var vm = await WithDrive();

        await vm.FillArtCommand.ExecuteAsync(null);

        Assert.Equal("Capas postas em 2 jogos.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
        Assert.Equal(2, _backend.Fills.Single().Games.Count);
        var report = _dialogs.Reports.Single();
        Assert.Equal("Jogos que ficaram sem capa", report.Title);
        Assert.Equal(["Jogo X: não achei o código do jogo"], report.Lines);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Fill_says_where_borrowed_covers_came_from()
    {
        _backend.OnDrive.Add(Ps2("Battle Stadium D.O.N (BR)", "MALL_026.04"));
        _backend.FillReport = new(1, []) { Borrowed = [("Battle Stadium D.O.N (BR)", "capas de Battle Stadium D.O.N. (SLPS_256.75)")] };
        var vm = await WithDrive();

        await vm.FillArtCommand.ExecuteAsync(null);

        Assert.Equal("Capa posta em 1 jogo.", vm.StatusMessage);
        var report = _dialogs.Reports.Single();
        Assert.Equal(Strings.Fill_BorrowedTitle, report.Title);
        Assert.Equal([Strings.Fill_BorrowedHint, "Battle Stadium D.O.N (BR): capas de Battle Stadium D.O.N. (SLPS_256.75)"], report.Lines);
        Assert.Contains("dois cliques", Strings.Fill_BorrowedHint);   // says what to do when the cover is wrong
    }

    [Fact]
    public async Task Fill_says_which_covers_were_made_for_the_mod()
    {
        _backend.OnDrive.Add(Ps2("Mario no PS2", "SLUS_999.99"));
        _backend.FillReport = new(1, []) { MadeFor = [("Mario no PS2", "capas feitas para Mario no PS2, por Fulano")] };
        var vm = await WithDrive();

        await vm.FillArtCommand.ExecuteAsync(null);

        var report = _dialogs.Reports.Single();
        Assert.Equal(Strings.Fill_MadeForTitle, report.Title);
        Assert.Equal([Strings.Fill_MadeForHint, "Mario no PS2: capas feitas para Mario no PS2, por Fulano"], report.Lines);
        Assert.Contains("dois cliques", Strings.Fill_MadeForHint);
    }

    [Fact]
    public async Task Fill_without_leftovers_shows_no_report()
    {
        _backend.OnDrive.Add(Ps2("Jogo X"));
        _backend.FillReport = new(1, []);
        var vm = await WithDrive();

        await vm.FillArtCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Reports);
        Assert.Equal("Capa posta em 1 jogo.", vm.StatusMessage);
    }

    [Fact]
    public async Task Fill_report_names_at_most_fifteen_games()
    {
        _backend.OnDrive.Add(Ps2("Jogo X"));
        _backend.FillReport = new(0, Enumerable.Range(1, 20).Select(n => ($"Jogo {n}", "sem internet")).ToList());
        var vm = await WithDrive();

        await vm.FillArtCommand.ExecuteAsync(null);

        var lines = _dialogs.Reports.Single().Lines;
        Assert.Equal(16, lines.Count);
        Assert.Equal("Jogo 15: sem internet", lines[14]);
        Assert.Equal("e mais 5 jogos", lines[15]);
    }

    [Fact]
    public async Task Fill_can_be_cancelled()
    {
        _backend.OnDrive.Add(Ps2("Jogo X"));
        _backend.FillGate = new TaskCompletionSource();
        var vm = await WithDrive();

        var running = vm.FillArtCommand.ExecuteAsync(null);
        Assert.True(vm.IsPanelBusy);
        vm.FillArtCancelCommand.Execute(null);
        await running;

        Assert.Equal(Strings.Fill_Cancelled, vm.StatusMessage);
        Assert.False(vm.IsPanelBusy);
        Assert.Empty(_dialogs.Reports);
    }

    [Fact]
    public async Task Fill_failure_says_what_to_do_and_rereads()
    {
        _backend.OnDrive.Add(Ps2("Jogo X"));
        _backend.FillError = new HttpRequestException("offline");
        var vm = await WithDrive();
        var scans = 0;
        _backend.OnScan = () => scans++;

        await vm.FillArtCommand.ExecuteAsync(null);

        Assert.True(vm.StatusIsError);
        Assert.Equal(Strings.Fill_Failed, vm.StatusMessage);
        Assert.Equal(1, scans);
        Assert.False(vm.IsPanelBusy);
        Assert.Empty(_dialogs.Errors);   // no internet is expected: a line, not the error window
        Assert.Contains("offline", TestErrorLog.Read());
    }

    // E-07: "Baixar capas" used to swallow anything, a bug of ours included, with no record and no details.
    [Fact]
    public async Task Fill_failure_that_nobody_expected_opens_the_error_window_and_is_recorded()
    {
        _backend.OnDrive.Add(Ps2("Jogo X"));
        _backend.FillError = new NullReferenceException("marca-capas-defeito");
        var vm = await WithDrive();

        await vm.FillArtCommand.ExecuteAsync(null);

        Assert.True(vm.StatusIsError);
        Assert.Equal(Strings.Fill_Failed, vm.StatusMessage);
        Assert.Contains("marca-capas-defeito", Assert.Single(_dialogs.Errors).Details);
        Assert.Contains("marca-capas-defeito", TestErrorLog.Read());
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Panel_work_locks_the_queue_and_the_wizard()
    {
        _backend.OnDrive.Add(Ps2("Jogo X"));
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.FillGate = new TaskCompletionSource();
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.True(vm.AddToDriveCommand.CanExecute(null));

        var running = vm.FillArtCommand.ExecuteAsync(null);

        Assert.False(vm.IsIdle);
        Assert.True(vm.IsUsingDrive);
        Assert.False(vm.AddToDriveCommand.CanExecute(null));
        Assert.False(vm.FillArtCommand.CanExecute(null));
        _backend.FillGate.SetResult();
        await running;
        Assert.True(vm.IsIdle);
    }

    private static InstalledGame NoCodeInName(string code, string title) =>
        new(new GameCode(code), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", title + ".iso"), 1_000, []);

    [Fact]
    public async Task Fix_names_shows_the_preview_with_every_box_checked()
    {
        _backend.OnDrive.Add(NoCodeInName("SLUS_215.03", "GOD HAND"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        var vm = await WithDrive();

        await vm.FixNamesCommand.ExecuteAsync(null);

        var window = _dialogs.NameFixWindows.Single();
        var row = window.Rows.Single();
        Assert.Equal("SLUS_215.03.GOD HAND.iso", row.ProposedName);
        Assert.True(row.Checked);
        Assert.Single(window.Chosen);
    }

    [Fact]
    public async Task Fix_names_renames_the_chosen_and_reports_the_count()
    {
        var game = NoCodeInName("SLUS_215.03", "GOD HAND");
        _backend.OnDrive.Add(game);
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        var vm = await WithDrive();
        _dialogs.OnNameFixes = _ => true;

        await vm.FixNamesCommand.ExecuteAsync(null);

        Assert.Equal((game, "SLUS_215.03.GOD HAND.iso"), _backend.Renames.Single());
        Assert.False(vm.StatusIsError);
        Assert.Equal(string.Format(Format.Culture, Strings.Names_Done, 1), vm.StatusMessage);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Unchecked_rows_are_not_renamed()
    {
        _backend.OnDrive.Add(NoCodeInName("SLUS_215.03", "GOD HAND"));
        _backend.OnDrive.Add(NoCodeInName("SLUS_210.59", "TEKKEN 5"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        _backend.Titles["SLUS_210.59"] = "TEKKEN 5";
        var vm = await WithDrive();
        _dialogs.OnNameFixes = w =>
        {
            w.Rows.Single(r => r.ProposedName == "SLUS_210.59.TEKKEN 5.iso").Checked = false;
            return true;
        };

        await vm.FixNamesCommand.ExecuteAsync(null);

        Assert.Equal("SLUS_215.03.GOD HAND.iso", _backend.Renames.Single().FinalName);
        Assert.Equal(string.Format(Format.Culture, Strings.Names_Done, 1), vm.StatusMessage);
    }

    [Fact]
    public async Task Fix_names_cancelled_changes_nothing()
    {
        _backend.OnDrive.Add(NoCodeInName("SLUS_215.03", "GOD HAND"));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        var vm = await WithDrive();

        await vm.FixNamesCommand.ExecuteAsync(null);

        Assert.Empty(_backend.Renames);
    }

    [Fact]
    public async Task Fix_names_offline_changes_nothing()
    {
        _backend.OnDrive.Add(NoCodeInName("SLUS_215.03", "GOD HAND"));
        _backend.TitlesError = new HttpRequestException();
        var vm = await WithDrive();

        await vm.FixNamesCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Names_Offline, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.Empty(_dialogs.NameFixWindows);
        Assert.Empty(_backend.Renames);
    }

    [Fact]
    public async Task Fix_names_with_nothing_to_fix_shows_no_dialog()
    {
        _backend.OnDrive.Add(new InstalledGame(new GameCode("SLUS_215.03"), "GOD HAND", GameStorage.IsoDvd, Path.Combine(Root, "DVD", "SLUS_215.03.GOD HAND.iso"), 1_000, []));
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        var vm = await WithDrive();

        await vm.FixNamesCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Names_NothingToFix, vm.StatusMessage);
        Assert.Empty(_dialogs.NameFixWindows);
    }

    [Fact]
    public async Task Fix_names_goes_on_after_a_failure_and_reports_it()
    {
        var bad = NoCodeInName("SLUS_215.03", "GOD HAND");
        var good = NoCodeInName("SLUS_210.59", "TEKKEN 5");
        _backend.OnDrive.Add(bad);
        _backend.OnDrive.Add(good);
        _backend.Titles["SLUS_215.03"] = "GOD HAND";
        _backend.Titles["SLUS_210.59"] = "TEKKEN 5";
        _backend.RenameErrorFor = g => g == bad ? new StickEditException("Já existe um arquivo com esse nome.") : null;
        var vm = await WithDrive();
        _dialogs.OnNameFixes = _ => true;

        await vm.FixNamesCommand.ExecuteAsync(null);

        Assert.Equal("SLUS_210.59.TEKKEN 5.iso", _backend.Renames.Single().FinalName);
        Assert.True(vm.StatusIsError);
        Assert.Equal(string.Format(Format.Culture, Strings.Names_Done, 1), vm.StatusMessage);
        var error = _dialogs.Errors.Single();
        Assert.Equal(Strings.Names_SomeFailed, error.What);
        Assert.Equal("GOD HAND.iso: Já existe um arquivo com esse nome.", error.Details);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Ps1_games_never_reach_the_exam()
    {
        _backend.OnDrive.Add(Ps1("Crash odd NAME_x"));
        _backend.Titles["SCUS_944.26"] = "Crash Bandicoot";
        var vm = await WithDrive();

        await vm.FixNamesCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.NameFixWindows);
        Assert.Equal(Strings.Names_NothingToFix, vm.StatusMessage);
    }
}
