using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>The "Cheats…" button of the Games tab, the "Editar cheats…" hand-over and the old-configuration line.</summary>
public sealed class CheatsPanelTests
{
    // Never created: the fakes answer for the drive, so no real drive is touched.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-cheats-tests-" + Guid.NewGuid().ToString("N"));
    private const long Free = 50L * 1024 * 1024 * 1024;
    private static readonly GameCode Code = new("SLUS_215.03");

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private async Task<GamesViewModel> WithDrive()
    {
        var target = new DriveTarget(Root, TargetFileSystem.Fat32, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    private static InstalledGame Ps2(string title, string code = "SLUS_215.03", bool config = false, bool cheats = false) =>
        new(new GameCode(code), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", title + ".iso"), 1_000, [], config, cheats);

    private async Task<GamesViewModel> WithSelectedGame(bool cheats = false)
    {
        _backend.OnDrive.Add(Ps2("God Hand", cheats: cheats));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        return vm;
    }

    /// <summary>The editor answers Salvar with one new cheat.</summary>
    private static bool AddOneCheat(CheatEditorViewModel w)
    {
        w.AddCommand.Execute(null);
        w.Selected!.Name = "Vida infinita";
        w.Selected.CodesText = "201F9A54 000003E7";
        return true;
    }

    [Fact]
    public async Task Cheats_save_offers_to_enable()
    {
        _backend.Configs[Code.Value] = new GameSettings { CompatModes = 1, Genre = "Ação" };
        var vm = await WithSelectedGame();
        _dialogs.OnCheatEditor = AddOneCheat;
        _dialogs.Answers.Enqueue(true);

        await vm.CheatsCommand.ExecuteAsync(null);

        var save = Assert.Single(_backend.CheatSaves);
        Assert.Equal(Code, save.Code);
        Assert.Equal("God Hand", save.Title);
        Assert.Equal("Vida infinita", Assert.Single(save.Cheats).Name);
        Assert.Equal("Ligar as cheats deste jogo no OPL?", Assert.Single(_dialogs.Questions));
        var cfg = Assert.Single(_backend.ConfigSaves);
        Assert.Equal(Choice3.On, cfg.Settings.Cheats);
        Assert.True(cfg.Settings.CheatsChoose);
        Assert.Equal(1, cfg.Settings.CompatModes); // the rest is kept
        Assert.Equal("Ação", cfg.Settings.Genre);
        Assert.Equal("Cheats gravadas e ligadas para este jogo.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Cheats_save_answered_no_leaves_the_config_alone()
    {
        var vm = await WithSelectedGame();
        _dialogs.OnCheatEditor = AddOneCheat;
        _dialogs.Answers.Enqueue(false);

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Single(_backend.CheatSaves);
        Assert.Empty(_backend.ConfigSaves);
        Assert.Equal("Cheats gravadas.", vm.StatusMessage);
    }

    [Fact]
    public async Task Cheats_save_does_not_ask_when_cheats_are_already_on()
    {
        _backend.Configs[Code.Value] = new GameSettings { Cheats = Choice3.On };
        var vm = await WithSelectedGame();
        _dialogs.OnCheatEditor = AddOneCheat;

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Single(_backend.CheatSaves);
        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_backend.ConfigSaves);
        Assert.Equal("Cheats gravadas.", vm.StatusMessage);
    }

    [Fact]
    public async Task Cheats_cancel_writes_nothing()
    {
        var vm = await WithSelectedGame();
        await vm.CheatsCommand.ExecuteAsync(null);
        Assert.Single(_dialogs.CheatEditorWindows);
        Assert.Empty(_backend.CheatSaves);
        Assert.Empty(_backend.ConfigSaves);
    }

    [Fact]
    public async Task Cheats_editor_opens_with_the_cheats_on_the_stick()
    {
        _backend.CheatsOnStick = new CheatParse([new Cheat("Mastercode", ["901F0A18 0C0516F9"])], 0);
        var vm = await WithSelectedGame(cheats: true);
        string? first = null;
        _dialogs.OnCheatEditor = w => { first = w.Items.FirstOrDefault()?.Name; return false; };

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Equal("Mastercode", first);
    }

    [Fact]
    public async Task Empty_list_asks_before_delete()
    {
        _backend.CheatsOnStick = new CheatParse([new Cheat("Vida", ["201F9A54 000003E7"])], 0);
        var vm = await WithSelectedGame(cheats: true);
        _dialogs.OnCheatEditor = w => { w.DeleteCommand.Execute(null); return true; };

        _dialogs.Answers.Enqueue(false);
        await vm.CheatsCommand.ExecuteAsync(null);
        Assert.Equal("A lista está vazia. Apagar o arquivo de cheats deste jogo do pendrive?", Assert.Single(_dialogs.Questions));
        Assert.Empty(_backend.CheatSaves);

        _dialogs.Answers.Enqueue(true);
        await vm.CheatsCommand.ExecuteAsync(null);
        var save = Assert.Single(_backend.CheatSaves);
        Assert.Empty(save.Cheats);
        Assert.Equal("Arquivo de cheats apagado.", vm.StatusMessage);
        Assert.Empty(_backend.ConfigSaves); // nothing to enable
    }

    [Fact]
    public async Task Empty_list_without_a_file_does_nothing()
    {
        var vm = await WithSelectedGame(cheats: false);
        _dialogs.OnCheatEditor = _ => true;

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_backend.CheatSaves);
    }

    [Fact]
    public async Task Cheats_disabled_for_ps1()
    {
        _backend.OnDrive.Add(new InstalledGame(new GameCode("SCUS_944.26"), "Crash", GameStorage.Ps1, Path.Combine(Root, "POPS", "c.VCD"), 500, []));
        _backend.OnDrive.Add(new InstalledGame(null, "Sem codigo", GameStorage.IsoDvd, Path.Combine(Root, "DVD", "s.iso"), 500, []));
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();

        vm.Selected = vm.Shown.Single(g => g.IsPs1);
        Assert.False(vm.CheatsCommand.CanExecute(null));
        vm.Selected = vm.Shown.Single(g => g.Title == "Sem codigo");
        Assert.False(vm.CheatsCommand.CanExecute(null));
        Assert.Equal("Este jogo não tem código; o OPL não guarda cheats para ele.", vm.CheatsHint);
        vm.Selected = vm.Shown.Single(g => g.Title == "God Hand");
        Assert.True(vm.CheatsCommand.CanExecute(null));
        Assert.Null(vm.CheatsHint);

        vm.IsPanelBusy = true;
        Assert.False(vm.CheatsCommand.CanExecute(null));
    }

    [Fact]
    public async Task Cheats_load_error_shows_status()
    {
        var vm = await WithSelectedGame();
        _backend.LoadConfigError = new StickEditException("Não consegui ler.");

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.CheatEditorWindows);
        Assert.Equal("Não consegui ler.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Cheats_drive_changed_while_open_writes_nothing()
    {
        var vm = await WithSelectedGame();
        _dialogs.OnCheatEditor = w =>
        {
            AddOneCheat(w);
            vm.SetDriveAsync(null).GetAwaiter().GetResult();
            return true;
        };

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Empty(_backend.CheatSaves);
        Assert.Empty(_backend.ConfigSaves);
    }

    [Fact]
    public async Task Cheats_save_error_shows_the_message()
    {
        var vm = await WithSelectedGame();
        _dialogs.OnCheatEditor = AddOneCheat;
        _backend.SaveCheatsError = new StickEditException("Não deu para gravar.");

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Equal("Não deu para gravar.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Enable_failing_after_the_cheats_were_saved_says_so()
    {
        var vm = await WithSelectedGame();
        _dialogs.OnCheatEditor = AddOneCheat;
        _dialogs.Answers.Enqueue(true);
        _backend.SaveConfigError = new StickEditException("Sem espaço.");

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Single(_backend.CheatSaves);
        Assert.Equal("As cheats foram gravadas, mas não consegui ligá-las no OPL: Sem espaço.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task Configure_window_can_hand_over_to_the_cheat_editor()
    {
        var vm = await WithSelectedGame();
        _dialogs.OnGameConfig = w => { w.Genre = "Ação"; w.EditCheatsCommand.Execute(null); return false; };

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Empty(_backend.ConfigSaves); // like Cancelar: what changed in that window is dropped
        Assert.Single(_dialogs.CheatEditorWindows);
    }

    [Fact]
    public async Task Old_configs_line_and_upgrade()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        _backend.OnDrive.Add(Ps2("Okami", "SLUS_216.01"));
        _backend.OldConfigs.Add(Code);
        _backend.OldConfigs.Add(new GameCode("SLUS_216.01"));
        var vm = await WithDrive();

        Assert.Equal("2 jogos têm configuração de OPL antigo.", vm.OldConfigsLine);
        Assert.True(vm.UpgradeConfigsCommand.CanExecute(null));

        // No: nothing is written.
        _dialogs.Answers.Enqueue(false);
        await vm.UpgradeConfigsCommand.ExecuteAsync(null);
        var ask = Assert.Single(_dialogs.Questions);
        Assert.Contains("God Hand", ask);
        Assert.Contains("Okami", ask);
        Assert.Empty(_backend.Upgrades);

        // Yes: it upgrades them all, says how many and rereads (the line goes away).
        _dialogs.Answers.Enqueue(true);
        await vm.UpgradeConfigsCommand.ExecuteAsync(null);
        Assert.Equal([Code, new GameCode("SLUS_216.01")], Assert.Single(_backend.Upgrades));
        Assert.Equal("2 configurações atualizadas.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
        Assert.Null(vm.OldConfigsLine);
        Assert.False(vm.UpgradeConfigsCommand.CanExecute(null));
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Old_configs_line_for_one_game_and_no_line_without_any()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        var clean = await WithDrive();
        Assert.Null(clean.OldConfigsLine);

        _backend.OldConfigs.Add(Code);
        await clean.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("1 jogo tem configuração de OPL antigo.", clean.OldConfigsLine);
    }

    [Fact]
    public async Task Old_configs_read_error_is_ignored_silently()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        _backend.FindOldConfigsError = new StickEditException("Não consegui ler.");
        var vm = await WithDrive();

        Assert.Null(vm.OldConfigsLine);
        Assert.Null(vm.StatusMessage);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public async Task Old_configs_line_clears_when_the_drive_is_removed()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        _backend.OldConfigs.Add(Code);
        var vm = await WithDrive();
        Assert.NotNull(vm.OldConfigsLine);

        await vm.SetDriveAsync(null);

        Assert.Null(vm.OldConfigsLine);
    }
}
