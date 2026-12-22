using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>The "Configurar jogo" window (its ViewModel) and its entry in the Games tab.</summary>
public sealed class GameConfigViewModelTests
{
    // Never created: the fakes answer for the drive, so no real drive is touched.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-config-tests-" + Guid.NewGuid().ToString("N"));
    private const long Free = 50L * 1024 * 1024 * 1024;
    private static readonly GameCode Code = new("SLUS_215.03");

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private static GameConfigViewModel Window(GameConfigData? data = null, bool exFat = false,
        Func<string, int, Task<VmcEntry>>? create = null) =>
        new("God Hand", Code, data ?? new GameConfigData(new GameSettings(), [], 0, false, false), exFat,
            create ?? ((n, s) => Task.FromResult(new VmcEntry(n, s, true, false))));

    private async Task<GamesViewModel> WithDrive(TargetFileSystem fs = TargetFileSystem.Fat32)
    {
        var target = new DriveTarget(Root, fs, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    private static InstalledGame Ps2(string title, string code = "SLUS_215.03", bool config = false, bool cheats = false) =>
        new(new GameCode(code), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", title + ".iso"), 1_000, [], config, cheats);

    private async Task<GamesViewModel> WithSelectedGame()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        return vm;
    }

    [Fact]
    public async Task Configure_disabled_for_no_code()
    {
        _backend.OnDrive.Add(new InstalledGame(new GameCode("SCUS_944.26"), "Crash", GameStorage.Ps1, Path.Combine(Root, "POPS", "c.VCD"), 500, []));
        _backend.OnDrive.Add(new InstalledGame(null, "Sem codigo", GameStorage.IsoDvd, Path.Combine(Root, "DVD", "s.iso"), 500, []));
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive();

        vm.Selected = vm.Shown.Single(g => g.IsPs1);
        Assert.True(vm.ConfigureCommand.CanExecute(null));   // its own window (stage 10)
        vm.Selected = vm.Shown.Single(g => g.Title == "Sem codigo");
        Assert.False(vm.ConfigureCommand.CanExecute(null));
        Assert.Equal("Este jogo não tem código; o OPL não guarda configuração para ele.", vm.ConfigureHint);
        vm.Selected = vm.Shown.Single(g => g.Title == "God Hand");
        Assert.True(vm.ConfigureCommand.CanExecute(null));
        Assert.Null(vm.ConfigureHint);
    }

    [Fact]
    public async Task Configure_saves_what_the_window_returns()
    {
        var vm = await WithSelectedGame();
        _dialogs.OnGameConfig = w => { w.Genre = "Ação"; w.Modes[0].IsOn = true; return true; };

        await vm.ConfigureCommand.ExecuteAsync(null);

        var save = Assert.Single(_backend.ConfigSaves);
        Assert.Equal(Root, save.Root);
        Assert.Equal(Code, save.Code);
        Assert.Equal("Ação", save.Settings.Genre);
        Assert.Equal(1, save.Settings.CompatModes);
        Assert.Equal("Configuração gravada.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
        Assert.Equal("Sim", vm.Shown.Single().ConfigText);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Configure_cancel_writes_nothing()
    {
        var vm = await WithSelectedGame();
        await vm.ConfigureCommand.ExecuteAsync(null);
        Assert.Empty(_backend.ConfigSaves);
        Assert.Empty(_backend.ConfigRemoves);
    }

    [Fact]
    public void Same_vmc_in_both_slots_blocks_save()
    {
        var data = new GameConfigData(new GameSettings(), [new VmcEntry("A", 8, true, false), new VmcEntry("B", 8, true, false)], 0, false, false);
        var w = Window(data);
        w.Vmc1Use = true; w.Vmc1Name = "A";
        w.Vmc2Use = true; w.Vmc2Name = "B";
        Assert.True(w.CanSave);
        Assert.Null(w.VmcWarning);

        w.Vmc2Name = "a";

        Assert.False(w.CanSave);
        Assert.Equal("Os dois slots estão com o mesmo memory card. Escolha cartões diferentes.", w.VmcWarning);
        w.Vmc2Use = false;
        Assert.True(w.CanSave);
    }

    [Fact]
    public async Task Create_vmc_adds_and_selects_it()
    {
        var created = new List<(string, int)>();
        var w = Window(create: (n, s) => { created.Add((n, s)); return Task.FromResult(new VmcEntry(n, s, true, false)); });
        Assert.Equal("SLUS_215.03_0", w.Vmc1NewName);
        Assert.Equal("SLUS_215.03_1", w.Vmc2NewName);
        Assert.Equal(8, w.Vmc1NewSize);
        Assert.Equal([8, 16, 32, 64], w.VmcSizes);

        w.Vmc2NewSize = 16;
        await w.CreateVmc2Command.ExecuteAsync(null);

        Assert.Equal(("SLUS_215.03_1", 16), Assert.Single(created));
        Assert.Contains(w.Vmcs, v => v.Name == "SLUS_215.03_1" && v.Label == "SLUS_215.03_1 – 16 MB" && v.Selectable);
        Assert.True(w.Vmc2Use);
        Assert.Equal("SLUS_215.03_1", w.Vmc2Name);
        Assert.False(w.Vmc1Use);
        Assert.Null(w.VmcError);
        Assert.Equal("SLUS_215.03_1", w.Result.Vmc2);
        Assert.Null(w.Result.Vmc1);
    }

    [Fact]
    public async Task Create_vmc_error_shows_message_and_keeps_window()
    {
        var w = Window(create: (_, _) => Task.FromException<VmcEntry>(new StickEditException(VmcStore.FragmentedText)));
        await w.CreateVmc1Command.ExecuteAsync(null);
        Assert.Equal(VmcStore.FragmentedText, w.VmcError);
        Assert.False(w.Vmc1Use);
        Assert.Empty(w.Vmcs);

        // A bad name is refused before the backend is asked.
        var asked = false;
        var w2 = Window(create: (n, s) => { asked = true; return Task.FromResult(new VmcEntry(n, s, true, false)); });
        w2.Vmc1NewName = "a:b";
        await w2.CreateVmc1Command.ExecuteAsync(null);
        Assert.False(asked);
        Assert.Equal(VmcStore.NameProblem("a:b"), w2.VmcError);

        // A card with that name already listed is not created again.
        var w3 = Window(new GameConfigData(new GameSettings(), [new VmcEntry("X", 8, true, false)], 0, false, false),
            create: (n, s) => { asked = true; return Task.FromResult(new VmcEntry(n, s, true, false)); });
        w3.Vmc1NewName = "x";
        await w3.CreateVmc1Command.ExecuteAsync(null);
        Assert.False(asked);
        Assert.Equal(VmcStore.ExistsText, w3.VmcError);
    }

    [Fact]
    public void ExFat_shows_note()
    {
        Assert.Equal(VmcStore.ExFatText, Window(exFat: true).ExFatNote);
        Assert.Null(Window(exFat: false).ExFatNote);
    }

    [Fact]
    public async Task ExFat_target_gives_the_window_the_note()
    {
        _backend.OnDrive.Add(Ps2("God Hand"));
        var vm = await WithDrive(TargetFileSystem.ExFat);
        vm.Selected = vm.Shown.Single();
        string? note = null;
        _dialogs.OnGameConfig = w => { note = w.ExFatNote; return false; };

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal(VmcStore.ExFatText, note);
    }

    [Fact]
    public async Task Remove_asks_and_removes()
    {
        _backend.Configs[Code.Value] = new GameSettings { CompatModes = 1 };
        _backend.OnDrive.Add(Ps2("God Hand", config: true));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnGameConfig = w => { Assert.True(w.CanRemove); w.RemoveCommand.Execute(null); return true; };
        _dialogs.Answers.Enqueue(true);

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.Questions);
        Assert.Equal(Code, Assert.Single(_backend.ConfigRemoves).Code);
        Assert.Empty(_backend.ConfigSaves);
        Assert.Equal("Configuração removida.", vm.StatusMessage);
        Assert.Equal("Não", vm.Shown.Single().ConfigText);
    }

    [Fact]
    public async Task Remove_answered_no_removes_nothing()
    {
        _backend.Configs[Code.Value] = new GameSettings { CompatModes = 1 };
        _backend.OnDrive.Add(Ps2("God Hand", config: true));
        var vm = await WithDrive();
        vm.Selected = vm.Shown.Single();
        _dialogs.OnGameConfig = w => { w.RemoveCommand.Execute(null); return true; };
        _dialogs.Answers.Enqueue(false);

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Empty(_backend.ConfigRemoves);
        Assert.Empty(_backend.ConfigSaves);
    }

    [Fact]
    public void Remove_is_not_offered_without_a_file()
    {
        Assert.False(Window().CanRemove);
        Assert.True(Window(new GameConfigData(new GameSettings(), [], 0, false, true)).CanRemove);
    }

    [Fact]
    public async Task Drive_changed_while_open_writes_nothing()
    {
        var vm = await WithSelectedGame();
        _dialogs.OnGameConfig = w =>
        {
            w.Genre = "Ação";
            vm.SetDriveAsync(null).GetAwaiter().GetResult();
            return true;
        };

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Empty(_backend.ConfigSaves);
        Assert.Empty(_backend.ConfigRemoves);
    }

    [Fact]
    public async Task Save_error_shows_the_message()
    {
        var vm = await WithSelectedGame();
        _backend.SaveConfigError = new StickEditException("Não deu para gravar.");
        _dialogs.OnGameConfig = _ => true;

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal("Não deu para gravar.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Columns_show_config_and_cheats()
    {
        _backend.OnDrive.Add(Ps2("God Hand", config: true, cheats: false));
        _backend.OnDrive.Add(Ps2("Okami", "SLUS_216.01", config: false, cheats: true));
        _backend.OnDrive.Add(new InstalledGame(new GameCode("SCUS_944.26"), "Crash", GameStorage.Ps1, Path.Combine(Root, "POPS", "c.VCD"), 500, []));
        var vm = await WithDrive();

        var god = vm.Shown.Single(g => g.Title == "God Hand");
        var okami = vm.Shown.Single(g => g.Title == "Okami");
        var crash = vm.Shown.Single(g => g.Title == "Crash");
        Assert.Equal(("Sim", "Não"), (god.ConfigText, god.CheatsText));
        Assert.Equal(("Não", "Sim"), (okami.ConfigText, okami.CheatsText));
        Assert.Equal(("Não", "—"), (crash.ConfigText, crash.CheatsText));   // a PS1 game has a CHEATS.TXT or not
    }

    [Fact]
    public async Task Load_error_shows_status()
    {
        var vm = await WithSelectedGame();
        _backend.LoadConfigError = new StickEditException("Não consegui ler.");

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.GameConfigWindows);
        Assert.Equal("Não consegui ler.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public void Window_reads_and_writes_every_field()
    {
        var s = new GameSettings
        {
            CompatModes = 0x05, Vmc1 = "A", Gsm = Choice3.On, GsmMode = 10, GsmX = -5, GsmY = 7, GsmFieldFix = true,
            Cheats = Choice3.On, CheatsChoose = false, Genre = "g", Release = "r", Developer = "d", Description = "x",
        };
        var w = Window(new GameConfigData(s, [new VmcEntry("A", 8, true, false)], 2, false, true));

        Assert.Equal(6, w.Modes.Count);
        Assert.True(w.Modes[0].IsOn);
        Assert.False(w.Modes[1].IsOn);
        Assert.True(w.Modes[2].IsOn);
        Assert.True(w.Vmc1Use);
        Assert.Equal("A", w.Vmc1Name);
        Assert.Equal("2 cheats no arquivo.", w.CheatCountText);
        Assert.Equal(s, w.Result);

        w.Modes[1].IsOn = true;
        w.Gsm = Choice3.Off;
        Assert.Equal(0x07, w.Result.CompatModes);
        Assert.Equal(Choice3.Off, w.Result.Gsm);
    }

    [Fact]
    public void Cheats_default_to_choose_on_screen_when_turned_on()
    {
        var w = Window();
        w.Cheats = Choice3.On;
        Assert.True(w.Result.CheatsChoose);
        Assert.Equal("Nenhum cheat no arquivo.", w.CheatCountText);
        Assert.Equal("1 cheat no arquivo.", Window(new GameConfigData(new GameSettings(), [], 1, false, false)).CheatCountText);
    }

    [Fact]
    public void The_window_loads_with_the_program_styles() => Ui.Run(async () =>
    {
        var w = Window(new GameConfigData(new GameSettings(), [new VmcEntry("A", 8, true, false)], 3, false, true), exFat: true);
        // Built, not shown: loading the XAML is what resolves every style and resource it names.
        var dialog = new GameConfigDialog { DataContext = w };
        await Ui.Settle();

        var buttons = Logical<System.Windows.Controls.Button>(dialog).ToList();
        Assert.Contains(buttons, b => Equals(b.Content, "Remover configuração"));
        Assert.Contains(buttons, b => Equals(b.Content, "Salvar"));
        Assert.Single(buttons, b => b.IsCancel);
        Assert.Equal(2, buttons.Count(b => Equals(b.Content, "Criar")));
        Assert.Contains(buttons, b => Equals(b.Content, "Editar cheats…"));
        // The six mode boxes live in a template (made when shown); the FIELD box is the only one written out.
        Assert.Single(Logical<System.Windows.Controls.CheckBox>(dialog));
    });

    private static IEnumerable<T> Logical<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is T hit) yield return hit;
            if (child is System.Windows.DependencyObject d)
                foreach (var deep in Logical<T>(d)) yield return deep;
        }
    }

    [Fact]
    public void List_shows_size_and_marks_invalid_and_fragmented_cards_as_not_choosable()
    {
        var w = Window(new GameConfigData(new GameSettings(),
        [
            new VmcEntry("Good", 8, true, false),
            new VmcEntry("Broken", 3, false, false),
            new VmcEntry("Split", 16, true, true),
        ], 0, false, false));

        var good = w.Vmcs.Single(v => v.Name == "Good");
        var broken = w.Vmcs.Single(v => v.Name == "Broken");
        var split = w.Vmcs.Single(v => v.Name == "Split");
        Assert.Equal(("Good – 8 MB", true), (good.Label, good.Selectable));
        Assert.Equal(("Broken – (não é um memory card)", false), (broken.Label, broken.Selectable));
        Assert.Equal(("Split – 16 MB (fragmentado: o OPL não usaria)", false), (split.Label, split.Selectable));
        Assert.Equal(VmcStore.FragmentedText, w.VmcFragmentedNote);
    }

    [Fact]
    public void No_fragmented_note_without_a_fragmented_card()
    {
        Assert.Null(Window(new GameConfigData(new GameSettings(), [new VmcEntry("A", 8, true, false)], 0, false, false)).VmcFragmentedNote);
    }

    [Fact]
    public async Task Window_cannot_be_left_while_a_card_is_being_created()
    {
        var gate = new TaskCompletionSource<VmcEntry>();
        var w = Window(new GameConfigData(new GameSettings(), [], 0, false, true), create: (_, _) => gate.Task);
        Assert.True(w.CanLeave);
        Assert.True(w.EditCheatsCommand.CanExecute(null));
        Assert.True(w.RemoveCommand.CanExecute(null));

        var creating = w.CreateVmc1Command.ExecuteAsync(null);
        Assert.True(w.IsCreating);
        Assert.False(w.CanLeave);
        Assert.False(w.CanRemoveNow);
        Assert.False(w.EditCheatsCommand.CanExecute(null));
        Assert.False(w.RemoveCommand.CanExecute(null));

        gate.SetException(new StickEditException("falhou"));
        await creating;
        Assert.Equal("falhou", w.VmcError);
        Assert.True(w.CanLeave);
        Assert.True(w.EditCheatsCommand.CanExecute(null));
        Assert.True(w.RemoveCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_card_that_exists_but_is_invalid_is_not_created_again()
    {
        var asked = false;
        var w = Window(new GameConfigData(new GameSettings(), [new VmcEntry("SLUS_215.03_0", 3, false, false)], 0, false, false),
            create: (n, s) => { asked = true; return Task.FromResult(new VmcEntry(n, s, true, false)); });
        await w.CreateVmc1Command.ExecuteAsync(null);
        Assert.False(asked);
        Assert.Equal(VmcStore.ExistsText, w.VmcError);
    }

    [Fact]
    public void A_vmc_missing_from_the_list_is_kept()
    {
        var w = Window(new GameConfigData(new GameSettings { Vmc1 = "Gone" }, [], 0, false, true));
        Assert.Contains(w.Vmcs, v => v.Name == "Gone" && v.Selectable && v.Label == "Gone – (não está no pendrive)");
        Assert.Equal("Gone", w.Result.Vmc1);
    }

    // E-19: "abc" or an empty box in X/Y used to keep the old number and save it without a word.
    [Fact]
    public void X_and_Y_of_the_video_refuse_what_is_not_a_number_and_say_so()
    {
        var vm = Window(new GameConfigData(new GameSettings { Gsm = Choice3.On, GsmX = -5, GsmY = 7 }, [], 0, false, false));
        Assert.Equal("-5", vm.GsmXText);
        Assert.Equal("7", vm.GsmYText);
        Assert.Null(vm.GsmOffsetError);
        Assert.True(vm.CanSave);

        vm.GsmXText = "abc";
        Assert.Equal(Strings.Config_GsmOffsetError, vm.GsmOffsetError);
        Assert.False(vm.CanSave);
        Assert.Equal(-5, vm.GsmX);   // the number is not changed by what is not one

        vm.GsmXText = " 12 ";
        Assert.Null(vm.GsmOffsetError);
        Assert.True(vm.CanSave);
        Assert.Equal(12, vm.Result.GsmX);

        foreach (var bad in new[] { "", "101", "-101", "1,5", "1.5" })
        {
            vm.GsmYText = bad;
            Assert.Equal(Strings.Config_GsmOffsetError, vm.GsmOffsetError);
        }
        vm.GsmYText = "\u2212100";   // the typographic minus sign
        Assert.Null(vm.GsmOffsetError);
        Assert.Equal(-100, vm.Result.GsmY);
    }

    [Fact]
    public void X_and_Y_only_count_while_the_video_mode_is_forced()
    {
        var vm = Window(new GameConfigData(new GameSettings { Gsm = Choice3.On }, [], 0, false, false));
        vm.GsmXText = "abc";
        Assert.False(vm.CanSave);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.GsmFollow = true;   // the boxes are off now: what is in them does not hold the window
        Assert.Null(vm.GsmOffsetError);
        Assert.True(vm.CanSave);
        Assert.Contains(nameof(GameConfigViewModel.GsmOffsetError), raised);
        Assert.Contains(nameof(GameConfigViewModel.CanSave), raised);
    }
}
