using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.Tests;

/// <summary>"Configurar…" for a PS1 game in the Games tab, and the "Cheats…" button that stays for PS2 only.</summary>
public sealed class Ps1ConfigPanelTests
{
    // Never created: the fakes answer for the drive, so no real drive is touched.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-ps1cfg-tests-" + Guid.NewGuid().ToString("N"));
    private const long Free = 50L * 1024 * 1024 * 1024;

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private static InstalledGame Crash(string? code = "SCUS_944.26") =>
        new(code is null ? null : new GameCode(code), "Crash", GameStorage.Ps1, Path.Combine(Root, "POPS", "Crash.VCD"), 500, []);

    private static InstalledGame Ps2(string title, string code = "SLUS_215.03") =>
        new(new GameCode(code), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", title + ".iso"), 1_000, []);

    private async Task<GamesViewModel> WithDrive()
    {
        var target = new DriveTarget(Root, TargetFileSystem.Fat32, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    private async Task<GamesViewModel> WithCrash(string? code = "SCUS_944.26")
    {
        _backend.OnDrive.Add(Crash(code));
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single(g => g.IsPs1);
        return vm;
    }

    [Fact]
    public async Task Configure_of_a_ps1_game_opens_its_own_window()
    {
        var vm = await WithCrash();
        _backend.Ps1Configs["Crash"] = new Ps1Config(Ps1Settings.Empty with { HdTvFix = true }, false, false, true);

        Assert.True(vm.ConfigureCommand.CanExecute(null));
        Assert.Equal("", vm.ConfigureDisabledReason);
        await vm.ConfigureCommand.ExecuteAsync(null);

        var w = Assert.Single(_dialogs.Ps1ConfigWindows);
        Assert.True(w.HdTvFix);
        Assert.NotNull(w.GlobalNote);
        Assert.Empty(_dialogs.GameConfigWindows);
        Assert.Empty(_backend.Ps1ConfigSaves);   // Cancelar
    }

    [Fact]
    public async Task Configure_of_a_ps2_game_is_unchanged()
    {
        var vm = await WithCrash();
        vm.Selected = vm.Shown.Single(g => g.Title == "God Hand");

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.GameConfigWindows);
        Assert.Empty(_dialogs.Ps1ConfigWindows);
    }

    [Fact]
    public async Task A_ps1_game_without_a_code_can_be_configured()
    {
        var vm = await WithCrash(code: null);
        Assert.True(vm.ConfigureCommand.CanExecute(null));
        Assert.Null(vm.ConfigureHint);
    }

    [Fact]
    public async Task Save_writes_and_says_so()
    {
        var vm = await WithCrash();
        _dialogs.OnPs1Config = w => { w.Smooth = true; return true; };

        await vm.ConfigureCommand.ExecuteAsync(null);

        var save = Assert.Single(_backend.Ps1ConfigSaves);
        Assert.Equal(Root, save.Root);
        Assert.Equal("Crash", save.Game.Title);
        Assert.True(save.Settings.Smooth);
        Assert.Equal("Configuração do jogo de PS1 gravada.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
        Assert.Equal("Sim", vm.Shown.Single(g => g.IsPs1).ConfigText);   // read again from the stick
    }

    [Fact]
    public async Task Everything_off_says_removed()
    {
        var vm = await WithCrash();
        _backend.Ps1Configs["Crash"] = new Ps1Config(Ps1Settings.Empty with { Smooth = true }, false, false, false);
        _dialogs.OnPs1Config = w => { w.Smooth = false; return true; };

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal(Ps1Settings.Empty, Assert.Single(_backend.Ps1ConfigSaves).Settings);
        Assert.Equal("Configuração do jogo de PS1 removida.", vm.StatusMessage);
    }

    [Fact]
    public async Task Nothing_changed_writes_nothing_even_when_the_discs_differ()
    {
        var vm = await WithCrash();
        _dialogs.OnPs1Config = _ => true;

        await vm.ConfigureCommand.ExecuteAsync(null);
        _backend.Ps1Configs["Crash"] = new Ps1Config(Ps1Settings.Empty with { Smooth = true }, true, true, false);
        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Empty(_backend.Ps1ConfigSaves);
    }

    [Fact]
    public async Task The_button_tip_speaks_of_the_popstarter_for_ps1()
    {
        var vm = await WithCrash();
        Assert.Equal("Muda como o POPStarter abre este jogo de PS1: som, imagem e outros comandos do CHEATS.TXT", vm.ConfigureTip);
        vm.Selected = vm.Shown.Single(g => g.Title == "God Hand");
        Assert.Equal(Strings.Config_ButtonTip, vm.ConfigureTip);
    }

    [Fact]
    public async Task Cancel_writes_nothing()
    {
        var vm = await WithCrash();
        _dialogs.OnPs1Config = w => { w.Smooth = true; return false; };

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Empty(_backend.Ps1ConfigSaves);
    }

    [Fact]
    public async Task Drive_changed_while_open_writes_nothing()
    {
        var vm = await WithCrash();
        _dialogs.OnPs1Config = w =>
        {
            w.Smooth = true;
            vm.SetDriveAsync(null).GetAwaiter().GetResult();
            return true;
        };

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Empty(_backend.Ps1ConfigSaves);
    }

    [Fact]
    public async Task Refusal_is_shown()
    {
        var vm = await WithCrash();
        _backend.LoadPs1ConfigError = new StickEditException("O CHEATS.TXT deste jogo é grande demais.");

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Ps1ConfigWindows);
        Assert.Equal("O CHEATS.TXT deste jogo é grande demais.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);

        _backend.LoadPs1ConfigError = null;
        _backend.SavePs1ConfigError = new StickEditException("Gravei a configuração, menos no disco 2. Confira o pendrive e salve de novo.");
        _dialogs.OnPs1Config = w => { w.Smooth = true; return true; };

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal("Gravei a configuração, menos no disco 2. Confira o pendrive e salve de novo.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Cheats_stays_off_for_ps1_and_says_where_to_go()
    {
        var vm = await WithCrash();

        Assert.True(vm.ConfigureCommand.CanExecute(null));
        Assert.False(vm.CheatsCommand.CanExecute(null));
        Assert.Equal("Para jogos de PS1, use Configurar… e o campo Outros comandos.", vm.CheatsDisabledReason);
        Assert.Equal("Para jogos de PS1, use Configurar… e o campo Outros comandos.", vm.CheatsHint);

        vm.Selected = vm.Shown.Single(g => g.Title == "God Hand");
        Assert.True(vm.CheatsCommand.CanExecute(null));
    }
}
