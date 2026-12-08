using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>"Conferir cópia…" (MD5 against the library) and "Limpar sobras…" of the Games screen.</summary>
public sealed class GamesToolsTests
{
    // Never created: the fakes answer for the drive, so no real drive is touched.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-tools-tests-" + Guid.NewGuid().ToString("N"));
    private const long Free = 50L * 1024 * 1024 * 1024;

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private async Task<GamesViewModel> WithDrive()
    {
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    private static InstalledGame Ps2(string title, string code = "SLUS_203.12") =>
        new(new GameCode(code), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", title + ".iso"), 1_000, []);

    private static InstalledGame Ps1(string stem) =>
        new(new GameCode("SCUS_944.26"), stem, GameStorage.Ps1, Path.Combine(Root, "POPS", stem + ".VCD"), 500, []);

    private static Leftover Item(LeftoverKind kind, string name, bool isChecked, long size = 2048) =>
        new(kind, Path.Combine(Root, kind.ToString(), name), size, isChecked);

    private async Task<GamesViewModel> WithSelectedGame()
    {
        _backend.OnDrive.Add(Ps2("God Hand", "SLUS_215.03"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        return vm;
    }

    // ---- Conferir cópia

    [Fact]
    public async Task Hash_compares_with_the_library_identical()
    {
        var vm = await WithSelectedGame();
        _backend.OnHash = (_, _) => Task.FromResult("abc123");
        _backend.LibraryMatch = @"C:\acervo\God Hand.iso";
        _backend.OnHashFile = (_, _) => Task.FromResult("ABC123");

        await vm.HashCommand.ExecuteAsync(null);

        var window = _dialogs.HashWindows.Single();
        Assert.Equal("A cópia no pendrive é idêntica à do acervo.", window.ResultText);
        Assert.Equal("abc123", window.Md5);
        Assert.False(window.IsRunning);
        Assert.Equal((new GameCode("SLUS_215.03"), 1_000L), _backend.LibraryLookups.Single());
        Assert.Equal(@"C:\acervo\God Hand.iso", _backend.HashedFiles.Single());
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Hash_compares_with_the_library_different()
    {
        var vm = await WithSelectedGame();
        _backend.OnHash = (_, _) => Task.FromResult("abc123");
        _backend.LibraryMatch = @"C:\acervo\God Hand.iso";
        _backend.OnHashFile = (_, _) => Task.FromResult("fff000");

        await vm.HashCommand.ExecuteAsync(null);

        var window = _dialogs.HashWindows.Single();
        Assert.Equal("A cópia no pendrive é diferente da do acervo. Apague o jogo do pendrive e copie de novo.", window.ResultText);
        Assert.Equal("abc123", window.Md5);
    }

    [Fact]
    public async Task Hash_without_library_match_says_so()
    {
        var vm = await WithSelectedGame();
        _backend.LibraryMatch = null;

        await vm.HashCommand.ExecuteAsync(null);

        var window = _dialogs.HashWindows.Single();
        Assert.Equal("Não achei este jogo no acervo para comparar.", window.ResultText);
        Assert.Equal("aaaa", window.Md5); // the stick hash is still worth showing
        Assert.Empty(_backend.HashedFiles);
        Assert.False(window.IsRunning);
    }

    [Fact]
    public async Task Hash_cancel_says_cancelled()
    {
        var vm = await WithSelectedGame();
        _backend.OnHash = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ""; };
        _dialogs.OnShowHash = w => w.CancelCommand.Execute(null);

        await vm.HashCommand.ExecuteAsync(null);

        var window = _dialogs.HashWindows.Single();
        Assert.Equal("Conferência cancelada.", window.ResultText);
        Assert.False(window.IsRunning);
        Assert.Empty(_backend.LibraryLookups);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Hash_of_an_incomplete_game_shows_the_refusal_and_no_md5()
    {
        var vm = await WithSelectedGame();
        _backend.OnHash = (_, _) => Task.FromException<string>(new StickEditException("Faltam partes deste jogo."));

        await vm.HashCommand.ExecuteAsync(null);

        var window = _dialogs.HashWindows.Single();
        Assert.Equal("Faltam partes deste jogo.", window.ResultText);
        Assert.Equal("", window.Md5);
        Assert.False(window.IsRunning);
        Assert.Empty(_backend.LibraryLookups); // the comparison only runs when the stick hash finished
    }

    [Fact]
    public async Task Hash_copy_puts_the_md5_on_the_clipboard()
    {
        var vm = await WithSelectedGame();
        _backend.OnHash = (_, _) => Task.FromResult("abc123");
        await vm.HashCommand.ExecuteAsync(null);
        var window = _dialogs.HashWindows.Single();
        var copied = new List<string>();
        window.CopyAction = copied.Add;

        Assert.True(window.CopyCommand.CanExecute(null));
        window.CopyCommand.Execute(null);

        Assert.Equal(["abc123"], copied);
    }

    [Fact]
    public async Task Hash_is_off_for_ps1()
    {
        _backend.OnDrive.Add(Ps1("Crash"));
        _backend.OnDrive.Add(Ps2("God Hand", "SLUS_215.03"));
        var vm = await WithDrive();

        Assert.False(vm.HashCommand.CanExecute(null)); // nothing selected
        vm.Selected = vm.Shown.Single(g => g.IsPs1);
        Assert.False(vm.HashCommand.CanExecute(null));
        vm.Selected = vm.Shown.Single(g => !g.IsPs1);
        Assert.True(vm.HashCommand.CanExecute(null));
        vm.IsPanelBusy = true;
        Assert.False(vm.HashCommand.CanExecute(null));
    }

    // ---- Limpar sobras

    [Fact]
    public async Task Leftovers_none_found_says_so()
    {
        var vm = await WithSelectedGame();

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Equal("Não achei sobras no pendrive.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
        Assert.Empty(_dialogs.LeftoverWindows);
    }

    [Fact]
    public async Task Leftovers_deletes_only_checked_after_danger_confirm()
    {
        var vm = await WithSelectedGame();
        var art = Item(LeftoverKind.Art, "SLUS_999.99_COV.jpg", true);
        var cfg = Item(LeftoverKind.Cfg, "SLUS_999.99.cfg", true);
        var vmc = Item(LeftoverKind.Vmc, "card.bin", false);
        _backend.LeftoversFound.AddRange([art, cfg, vmc]);
        _dialogs.OnLeftovers = _ => true;
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Equal([art, cfg], _backend.LeftoverDeletes.Single());
        Assert.Equal("Apagar 2 itens do pendrive? Isto não pode ser desfeito.", _dialogs.DangerQuestions.Single());
        Assert.Equal("Apagar", _dialogs.DangerConfirmTexts.Single());
        Assert.Equal("Sobras apagadas: 2.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Leftovers_use_a_fresh_scan_not_the_cached_list()
    {
        var vm = await WithSelectedGame();
        _backend.OnDrive.Add(Ps2("Tekken 5", "SLUS_210.59")); // appeared after the list was read
        _backend.LeftoversFound.Add(Item(LeftoverKind.Art, "x.jpg", true));

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Equal(["God Hand", "Tekken 5"], _backend.LeftoverSearches.Single().Select(g => g.Title).Order());
    }

    [Fact]
    public async Task Leftovers_with_a_failed_scan_shows_the_error_and_stops()
    {
        var vm = await WithSelectedGame();
        _backend.LeftoversFound.Add(Item(LeftoverKind.Art, "x.jpg", true));
        _backend.OnScan = () => throw new IOException("gone");

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Games_ScanFailed, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.Empty(_backend.LeftoverSearches);
        Assert.Empty(_dialogs.LeftoverWindows);
    }

    [Fact]
    public async Task Leftovers_warns_about_memory_cards()
    {
        var vm = await WithSelectedGame();
        _backend.LeftoversFound.AddRange([Item(LeftoverKind.Art, "a.jpg", true), Item(LeftoverKind.Ps1Card, "CARD", false)]);
        _dialogs.OnLeftovers = w => { w.Rows.Single(r => r.KindText == "Cartão de PS1").Checked = true; return true; };
        _dialogs.DangerAnswers.Enqueue(false);

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Equal(
            "Apagar 2 itens do pendrive? Isto não pode ser desfeito. Entre eles há cartões de memória, que podem ter jogos salvos.",
            _dialogs.DangerQuestions.Single());
    }

    [Fact]
    public async Task Leftovers_cancel_at_confirm_deletes_nothing()
    {
        var vm = await WithSelectedGame();
        _backend.LeftoversFound.Add(Item(LeftoverKind.Art, "a.jpg", true));
        _dialogs.OnLeftovers = _ => true;
        _dialogs.DangerAnswers.Enqueue(false);

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Empty(_backend.LeftoverDeletes);
        Assert.Single(_dialogs.DangerQuestions);
    }

    [Fact]
    public async Task Leftovers_cancel_in_the_window_asks_and_deletes_nothing()
    {
        var vm = await WithSelectedGame();
        _backend.LeftoversFound.Add(Item(LeftoverKind.Art, "a.jpg", true));

        await vm.LeftoversCommand.ExecuteAsync(null); // the fake window answers Cancelar

        Assert.Empty(_dialogs.DangerQuestions);
        Assert.Empty(_backend.LeftoverDeletes);
    }

    [Fact]
    public async Task Leftovers_with_stick_gone_deletes_nothing()
    {
        var vm = await WithSelectedGame();
        _backend.LeftoversFound.Add(Item(LeftoverKind.Art, "a.jpg", true));
        _dialogs.OnLeftovers = _ => { vm.SetDriveAsync(null).GetAwaiter().GetResult(); return true; };
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Empty(_backend.LeftoverDeletes);
        Assert.Equal(StickGameEdits.StickMissingText, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Leftovers_failures_go_to_a_report()
    {
        var vm = await WithSelectedGame();
        _backend.LeftoversFound.AddRange([Item(LeftoverKind.Art, "a.jpg", true), Item(LeftoverKind.Art, "b.jpg", true)]);
        _backend.LeftoverFailures.Add("b.jpg: não consegui apagar.");
        _dialogs.OnLeftovers = _ => true;
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.LeftoversCommand.ExecuteAsync(null);

        var error = _dialogs.Errors.Single();
        Assert.Equal("Sobras apagadas: 1.", error.Safe);
        Assert.Contains("b.jpg: não consegui apagar.", error.Details);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Hash_library_refusal_shows_its_message()
    {
        var vm = await WithSelectedGame();
        _backend.LibraryError = new StickEditException("A pasta do acervo sumiu.");

        await vm.HashCommand.ExecuteAsync(null);

        Assert.Equal("A pasta do acervo sumiu.", _dialogs.HashWindows.Single().ResultText);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Hash_unexpected_failure_never_escapes()
    {
        var vm = await WithSelectedGame();
        _backend.LibraryError = new InvalidOperationException("boom");

        await vm.HashCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Hash_LibraryReadFailed, _dialogs.HashWindows.Single().ResultText);
    }

    [Fact]
    public async Task Hash_copy_failure_says_so_in_the_window()
    {
        var vm = await WithSelectedGame();
        _backend.OnHash = (_, _) => Task.FromResult("abc123");
        await vm.HashCommand.ExecuteAsync(null);
        var window = _dialogs.HashWindows.Single();
        window.CopyAction = _ => throw new System.Runtime.InteropServices.ExternalException("clipboard busy");

        window.CopyCommand.Execute(null);

        Assert.Equal("Não consegui copiar. Tente de novo.", window.CopyMessage);
        window.CopyAction = _ => { };
        window.CopyCommand.Execute(null);
        Assert.Equal("", window.CopyMessage);
    }

    [Fact]
    public void Filter_choices_expose_Value_and_Text_properties()
    {
        var type = typeof(GamesViewModel).GetProperty(nameof(GamesViewModel.FilterChoices))!.PropertyType.GetGenericArguments()[0];
        Assert.NotNull(type.GetProperty("Value"));
        Assert.NotNull(type.GetProperty("Text"));
    }

    [Fact]
    public async Task Leftovers_refused_search_shows_the_message_and_no_window()
    {
        var vm = await WithSelectedGame();
        _backend.FindLeftoversError = new StickEditException("Não consegui ler o ul.cfg do pendrive.");

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Equal("Não consegui ler o ul.cfg do pendrive.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.Empty(_dialogs.LeftoverWindows);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Leftovers_hold_the_panel_busy_from_the_scan_to_the_end()
    {
        var vm = await WithSelectedGame();
        var busyAtSearch = new List<bool>();
        var busyAtWindow = new List<bool>();
        _backend.OnFindLeftovers = _ => { busyAtSearch.Add(vm.IsPanelBusy); return [Item(LeftoverKind.Art, "a.jpg", true)]; };
        _dialogs.OnLeftovers = _ => { busyAtWindow.Add(vm.IsPanelBusy); return true; };
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Equal([true, true], busyAtSearch); // the first search and the one right before deleting
        Assert.Equal([true], busyAtWindow);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Leftovers_delete_only_what_is_still_a_leftover_right_before_deleting()
    {
        var vm = await WithSelectedGame();
        var a = Item(LeftoverKind.Art, "a.jpg", true);
        var b = Item(LeftoverKind.Art, "b.jpg", true);
        _backend.OnFindLeftovers = n => n == 0 ? [a, b] : [a]; // b became a game's art in the meantime
        _dialogs.OnLeftovers = _ => true;
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Equal([a], _backend.LeftoverDeletes.Single());
        Assert.Contains("Sobras apagadas: 1.", vm.StatusMessage);
        Assert.Contains("já não eram sobra", vm.StatusMessage);
    }

    [Fact]
    public async Task Leftovers_nothing_left_to_delete_says_so()
    {
        var vm = await WithSelectedGame();
        _backend.OnFindLeftovers = n => n == 0 ? [Item(LeftoverKind.Art, "a.jpg", true)] : [];
        _dialogs.OnLeftovers = _ => true;
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Empty(_backend.LeftoverDeletes);
        Assert.Equal(Strings.Leftovers_AllSkipped, vm.StatusMessage);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public void Leftovers_window_delete_is_off_when_nothing_is_checked()
    {
        var vm = new LeftoversViewModel([Item(LeftoverKind.Art, "a.jpg", true)]);
        Assert.True(vm.HasChosen);
        vm.Rows[0].Checked = false;
        Assert.False(vm.HasChosen);
        vm.Rows[0].Checked = true;
        Assert.True(vm.HasChosen);
    }

    [Fact]
    public async Task Leftovers_some_failed_status_says_what_to_do()
    {
        var vm = await WithSelectedGame();
        _backend.LeftoversFound.Add(Item(LeftoverKind.Art, "a.jpg", true));
        _backend.LeftoverFailures.Add("a.jpg: não consegui apagar.");
        _dialogs.OnLeftovers = _ => true;
        _dialogs.DangerAnswers.Enqueue(true);

        await vm.LeftoversCommand.ExecuteAsync(null);

        Assert.Contains("Veja o relatório", vm.StatusMessage);
        Assert.Contains("tente de novo", vm.StatusMessage);
    }

    [Fact]
    public void Leftovers_window_rows_and_total()
    {
        var vm = new LeftoversViewModel(
        [
            Item(LeftoverKind.Art, "a.jpg", true, 3 * 1024 * 1024),
            Item(LeftoverKind.Vmc, "card.bin", false, 8 * 1024 * 1024),
            Item(LeftoverKind.Cht, "b.cht", true, 1024 * 1024),
        ]);

        Assert.Equal(["Arte", "Cartão de memória", "Cheats"], vm.Rows.Select(r => r.KindText));
        Assert.Equal([true, false, true], vm.Rows.Select(r => r.Checked));
        Assert.Equal("2 itens marcados · 4 MB", vm.TotalText);
        Assert.Equal("pode ter jogos salvos", vm.Rows[1].Note);
        Assert.Equal("", vm.Rows[0].Note);
        Assert.Equal("a.jpg", vm.Rows[0].Name);

        vm.Rows[1].Checked = true;
        Assert.Equal("3 itens marcados · 12 MB", vm.TotalText);
        Assert.Equal(3, vm.Chosen.Count);
    }

    // ---- Follow-ups of the list tools

    [Fact]
    public async Task Export_is_off_while_the_panel_is_busy_and_without_games()
    {
        var vm = await WithDrive();
        Assert.False(vm.ExportListCommand.CanExecute(null)); // no games

        _backend.OnDrive.Add(Ps2("God Hand", "SLUS_215.03"));
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.ExportListCommand.CanExecute(null));
        vm.IsPanelBusy = true;
        Assert.False(vm.ExportListCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(NotSupportedException))]
    public async Task Export_with_a_bad_path_says_what_to_do(Type error)
    {
        var vm = await WithSelectedGame();
        _backend.SaveListError = (Exception)Activator.CreateInstance(error, "bad")!;
        _dialogs.SaveFiles.Enqueue(Path.Combine(Root, "lista.csv"));

        vm.ExportListCommand.Execute(null);

        Assert.Equal(Strings.Export_Failed, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public void Rename_ps1_warning_uses_the_cleaned_title()
    {
        var vm = RenameViewModel.ForPs1(Ps1("Crash"));

        vm.Text = "  Crash  ";
        Assert.Null(vm.LimitWarning);
        Assert.False(vm.CanAccept); // the same title once cleaned

        vm.Text = "  " + new string('a', 60) + "\r\n   ";
        Assert.Null(vm.LimitWarning);
        Assert.True(vm.CanAccept);
        Assert.Equal(new string('a', 60), vm.FinalName);

        vm.Text = "  " + new string('a', 70) + "  ";
        Assert.NotNull(vm.LimitWarning);
        Assert.False(vm.CanAccept);
    }

    // ---- Converter ISO <-> ZSO

    private static InstalledGame Zso(string title, string code = "SLUS_203.12") =>
        new(new GameCode(code), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", title + ".zso"), 600, []);

    private static InstalledGame Ul(string title) =>
        new(new GameCode("SLUS_999.99"), title, GameStorage.Ul, Path.Combine(Root, "ul.cfg"), 1_000, []);

    private async Task<GamesViewModel> WithGames(params InstalledGame[] games)
    {
        _backend.OnDrive.AddRange(games);
        return await WithDrive();
    }

    private static InstalledGameViewModel Row(GamesViewModel vm, string title) => vm.Installed.Single(g => g.Title == title);

    [Fact]
    public async Task Convert_enabled_only_for_cd_dvd_games()
    {
        var cd = new InstalledGame(new GameCode("SCES_500.01"), "Cd Game", GameStorage.IsoCd, Path.Combine(Root, "CD", "Cd Game.iso"), 500, []);
        var vm = await WithGames(Ps2("Dvd Game"), cd, Ul("Ul Game"), Ps1("Ps One"));
        Assert.False(vm.ConvertCommand.CanExecute(null)); // nothing selected
        vm.Selected = Row(vm, "Dvd Game");
        Assert.True(vm.ConvertCommand.CanExecute(null));
        vm.Selected = Row(vm, "Cd Game");
        Assert.True(vm.ConvertCommand.CanExecute(null));
        vm.Selected = Row(vm, "Ul Game");
        Assert.False(vm.ConvertCommand.CanExecute(null));
        vm.Selected = Row(vm, "Ps One");
        Assert.False(vm.ConvertCommand.CanExecute(null));
    }

    [Fact]
    public async Task Convert_is_off_while_the_panel_is_busy()
    {
        var vm = await WithSelectedGame();
        Assert.True(vm.ConvertCommand.CanExecute(null));
        vm.IsPanelBusy = true;
        Assert.False(vm.ConvertCommand.CanExecute(null));
    }

    [Fact]
    public async Task Convert_asks_then_converts_each_and_refreshes()
    {
        var vm = await WithGames(Ps2("Alpha", "SLUS_100.01"), Zso("Beta", "SLUS_100.02"));
        _dialogs.Answers.Enqueue(true);

        await vm.ConvertGamesAsync([Row(vm, "Alpha"), Row(vm, "Beta")]);

        var q = Assert.Single(_dialogs.Questions);
        Assert.Contains("Alpha: ISO → ZSO", q);
        Assert.Contains("Beta: ZSO → ISO", q);
        Assert.Contains("O ZSO só abre no OPL 1.2", q); // one goes to ZSO
        Assert.Equal(2, _backend.Converted.Count);
        // refreshed: the rows now have the new extensions
        Assert.EndsWith(".zso", vm.Installed.Single(g => g.Title == "Alpha").Model.Path);
        Assert.EndsWith(".iso", vm.Installed.Single(g => g.Title == "Beta").Model.Path);
        Assert.False(vm.IsPanelBusy);
        Assert.False(vm.StatusIsError);
        Assert.Contains("2", vm.StatusMessage);
    }

    [Fact]
    public async Task Convert_question_has_no_opl_note_when_only_going_back_to_iso()
    {
        var vm = await WithGames(Zso("Beta"));
        _dialogs.Answers.Enqueue(true);
        await vm.ConvertGamesAsync([Row(vm, "Beta")]);
        Assert.DoesNotContain("OPL 1.2", Assert.Single(_dialogs.Questions));
    }

    // E-20: the window's cancellation source is let go when it closes, and nothing breaks if it is asked again.
    [Fact]
    public void Hash_window_releases_its_cancellation_once()
    {
        var vm = new HashViewModel("Jogo") { IsRunning = true };
        var token = vm.Token;
        vm.Release();
        Assert.True(token.IsCancellationRequested);
        vm.Release();
        vm.CancelCommand.Execute(null);
        Assert.True(vm.Token.IsCancellationRequested);
    }

    // E-17: the check before the question reads the stick; pulled out at that moment, it is a line of Jogos, not an exception.
    [Fact]
    public async Task Convert_check_that_cannot_read_the_stick_says_so_on_the_screen()
    {
        var vm = await WithGames(Ps2("Alpha"));
        _backend.WhyCannotConvertFor = _ => throw new IOException("marca-conferir-converter");

        await vm.ConvertGamesAsync([Row(vm, "Alpha")]);

        Assert.Equal(Strings.Games_ScanFailed, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_backend.Converted);
        Assert.False(vm.IsPanelBusy);
        Assert.Contains("marca-conferir-converter", TestErrorLog.Read());
    }

    [Fact]
    public async Task Convert_no_answer_changes_nothing()
    {
        var vm = await WithGames(Ps2("Alpha"));
        _dialogs.Answers.Enqueue(false);

        await vm.ConvertGamesAsync([Row(vm, "Alpha")]);

        Assert.Single(_dialogs.Questions);
        Assert.Empty(_backend.Converted);
        Assert.False(vm.IsPanelBusy);
        Assert.EndsWith(".iso", Row(vm, "Alpha").Model.Path);
    }

    [Fact]
    public async Task Convert_lists_refused_games_with_reason()
    {
        var vm = await WithGames(Ps2("Alpha", "SLUS_100.01"), Ps2("Bravo", "SLUS_100.02"));
        _backend.WhyCannotConvertFor = g => g.Title == "Bravo" ? "Já existe um arquivo chamado Bravo.zso." : null;
        _dialogs.Answers.Enqueue(true);

        await vm.ConvertGamesAsync([Row(vm, "Alpha"), Row(vm, "Bravo")]);

        var q = Assert.Single(_dialogs.Questions);
        Assert.Contains("Alpha: ISO → ZSO", q);
        Assert.DoesNotContain("Bravo: ISO → ZSO", q);
        Assert.Contains("Bravo: Já existe um arquivo chamado Bravo.zso.", q);
        Assert.Equal("Alpha", Assert.Single(_backend.Converted).Title); // the refused one is never sent
    }

    [Fact]
    public async Task Convert_with_everything_refused_asks_nothing_and_says_why()
    {
        var vm = await WithGames(Ps2("Bravo"));
        _backend.WhyCannotConvertFor = _ => "Falta espaço: motivo.";

        await vm.ConvertGamesAsync([Row(vm, "Bravo")]);

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_backend.Converted);
        var error = Assert.Single(_dialogs.Errors);
        Assert.Contains("Bravo: Falta espaço: motivo.", error.Details);
        Assert.Empty(_dialogs.Reports);
    }

    [Fact]
    public async Task Convert_failure_of_one_does_not_stop_the_others()
    {
        var vm = await WithGames(Ps2("Alpha", "SLUS_100.01"), Ps2("Bravo", "SLUS_100.02"), Ps2("Charlie", "SLUS_100.03"));
        _backend.OnConvert = (g, ct) => g.Title == "Bravo"
            ? Task.FromException<ConvertResult>(new PS2Kit.Core.Zso.InvalidZsoException("A conversão não conferiu com o original; nada mudou no pendrive."))
            : Task.FromResult(new ConvertResult(Path.ChangeExtension(g.Path, ".zso"), null));
        _dialogs.Answers.Enqueue(true);

        await vm.ConvertGamesAsync([Row(vm, "Alpha"), Row(vm, "Bravo"), Row(vm, "Charlie")]);

        Assert.Equal(["Alpha", "Bravo", "Charlie"], _backend.Converted.Select(g => g.Title));
        var error = Assert.Single(_dialogs.Errors);
        Assert.Contains("2", error.Safe);
        Assert.Contains("Bravo: A conversão não conferiu com o original; nada mudou no pendrive.", error.Details);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Convert_zso_too_large_uses_the_convert_message_not_the_record_one()
    {
        var vm = await WithGames(Zso("Beta"));
        _backend.OnConvert = (_, _) => Task.FromException<ConvertResult>(new PS2Kit.Core.Zso.ZsoTooLargeException());
        _dialogs.Answers.Enqueue(true);

        await vm.ConvertGamesAsync([Row(vm, "Beta")]);

        var line = Assert.Single(Assert.Single(_dialogs.Errors).Details.Split(Environment.NewLine), l => l.StartsWith("Beta:"));
        Assert.Equal("Beta: Este jogo comprimido ainda passa de 4 GB e o pendrive é FAT32, então não dá para convertê-lo. Deixe-o como ISO ou use um pendrive exFAT.", line);
        Assert.DoesNotContain("OPL antigo", line);
    }

    [Fact]
    public async Task Convert_io_failure_is_reported_in_portuguese_and_goes_on()
    {
        var vm = await WithGames(Ps2("Alpha", "SLUS_100.01"), Ps2("Bravo", "SLUS_100.02"));
        _backend.OnConvert = (g, ct) => g.Title == "Alpha"
            ? Task.FromException<ConvertResult>(new IOException("disk"))
            : Task.FromResult(new ConvertResult(Path.ChangeExtension(g.Path, ".zso"), null));
        _dialogs.Answers.Enqueue(true);

        await vm.ConvertGamesAsync([Row(vm, "Alpha"), Row(vm, "Bravo")]);

        Assert.Equal(2, _backend.Converted.Count);
        var error = Assert.Single(_dialogs.Errors);
        var line = Assert.Single(error.Details.Split(Environment.NewLine), l => l.StartsWith("Alpha:"));
        Assert.DoesNotContain("disk", line);
        Assert.Contains("pendrive", line);
    }

    [Fact]
    public async Task Convert_warning_of_a_game_goes_to_the_summary()
    {
        var vm = await WithGames(Ps2("Alpha"));
        _backend.OnConvert = (g, _) => Task.FromResult(new ConvertResult(Path.ChangeExtension(g.Path, ".zso"), "Apague o arquivo antigo à mão."));
        _dialogs.Answers.Enqueue(true);

        await vm.ConvertGamesAsync([Row(vm, "Alpha")]);

        Assert.Contains("Alpha: Apague o arquivo antigo à mão.", Assert.Single(_dialogs.Reports).Lines);
    }

    [Fact]
    public async Task Convert_cancel_stops_the_current_and_the_rest_and_keeps_originals()
    {
        var vm = await WithGames(Ps2("Alpha", "SLUS_100.01"), Ps2("Bravo", "SLUS_100.02"));
        var started = new TaskCompletionSource();
        _backend.OnConvert = async (g, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return null!;
        };
        _dialogs.Answers.Enqueue(true);

        var run = vm.ConvertGamesAsync([Row(vm, "Alpha"), Row(vm, "Bravo")]);
        await started.Task;
        Assert.True(vm.IsConverting);
        vm.ConvertCancelCommand.Execute(null);
        await run;

        Assert.Single(_backend.Converted); // Bravo never started
        Assert.False(vm.IsConverting);
        Assert.False(vm.IsPanelBusy);
        Assert.EndsWith(".iso", Row(vm, "Alpha").Model.Path);
        Assert.Contains("cancelada", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }
}
