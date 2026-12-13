using System.Windows;
using System.Windows.Controls;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>"Converter vários…" of Jogos: the choice window and the conversion of the checked games.</summary>
public sealed class ConvertManyTests
{
    private const long Mb = 1024L * 1024;
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-many-" + Guid.NewGuid().ToString("N"));

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private static InstalledGame Game(string title, string ext, long mb, GameStorage storage = GameStorage.IsoDvd) =>
        new(new GameCode("SLUS_203.12"), title, storage, Path.Combine(Root, "DVD", title + ext), mb * Mb, []);

    private async Task<GamesViewModel> WithGames(params InstalledGame[] games)
    {
        _backend.OnDrive.AddRange(games);
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, 50_000 * Mb);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, new FakeArtService(), _drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    private static ConvertManyViewModel Window(long freeMb, params (InstalledGame Game, long IsoMb, string? Problem)[] games) =>
        new(games.Select(g => (new InstalledGameViewModel(g.Game),
            new StickConversion(g.Game, g.Game.Path.EndsWith(".iso"), g.IsoMb * Mb, g.Problem,
                freeMb * Mb < g.IsoMb * Mb + CopyPlanner.SpareBytes ? "Falta espaço" : null))).ToList(), freeMb * Mb);

    [Fact]
    public void Starts_with_nothing_checked_and_the_buttons_check_one_direction_at_a_time()
    {
        var vm = Window(9_000, (Game("A", ".iso", 700), 700, null), (Game("B", ".zso", 300), 700, null), (Game("C", ".iso", 700), 700, "Já existe"));
        Assert.Empty(vm.Chosen);
        Assert.False(vm.CanConfirm);

        vm.CheckIsosCommand.Execute(null);
        Assert.Equal(["A"], vm.Chosen.Select(r => r.Name)); // C cannot be converted
        Assert.Equal(Strings.Games_ZsoNote, vm.ZsoNote);
        Assert.True(vm.CanConfirm);

        vm.CheckZsosCommand.Execute(null);
        Assert.Equal(["B"], vm.Chosen.Select(r => r.Name));
        Assert.Null(vm.ZsoNote);

        vm.CheckNoneCommand.Execute(null);
        Assert.False(vm.CanConfirm);
        Assert.Equal("", vm.SpaceText);
    }

    [Fact]
    public void The_ones_that_shrink_go_first_smallest_first()
    {
        var vm = Window(50_000, (Game("Grande", ".iso", 4_000), 4_000, null), (Game("Volta", ".zso", 10), 20, null), (Game("Pequeno", ".iso", 700), 700, null));
        foreach (var r in vm.Rows) r.Checked = true;
        Assert.Equal(["Pequeno", "Grande", "Volta"], vm.Chosen.Select(r => r.Name));
    }

    [Fact]
    public void Compressing_needs_room_for_the_largest_game_only()
    {
        var vm = Window(1_100, (Game("A", ".iso", 1_000), 1_000, null), (Game("B", ".iso", 1_000), 1_000, null));
        vm.CheckIsosCommand.Execute(null);
        Assert.True(vm.CanConfirm);
        Assert.DoesNotContain(Strings.ConvertMany_SpaceTight, vm.SpaceText);
    }

    [Fact]
    public void A_full_stick_may_start_by_the_small_ones_but_not_when_not_even_the_first_fits()
    {
        var games = new[] { (Game("Pequeno", ".iso", 500), 500L, (string?)null), (Game("Grande", ".iso", 4_000), 4_000L, null) };
        var tight = Window(600, games);
        tight.CheckIsosCommand.Execute(null);
        Assert.True(tight.CanConfirm);
        Assert.Contains(Strings.ConvertMany_SpaceTight, tight.SpaceText);
        Assert.Contains("Agora não cabe", tight.Rows[1].Note);
        Assert.True(tight.Rows[1].CanConvert);

        var full = Window(100, games);
        full.CheckIsosCommand.Execute(null);
        Assert.False(full.CanConfirm);
        Assert.Contains(Strings.ConvertMany_SpaceShort, full.SpaceText);
    }

    [Fact]
    public void Going_back_to_iso_adds_up_what_each_game_grows()
    {
        (InstalledGame, long, string?)[] games = [(Game("A", ".zso", 300), 1_000, null), (Game("B", ".zso", 300), 1_000, null)];
        // 700 (growth of the first) + 1000 + the margin of 16.
        var fits = Window(1_716, games);
        fits.CheckZsosCommand.Execute(null);
        Assert.True(fits.CanConfirm);
        var short1 = Window(1_715, games);
        short1.CheckZsosCommand.Execute(null);
        Assert.False(short1.CanConfirm);
    }

    [Fact]
    public async Task Offers_only_whole_ps2_games_and_is_off_without_any()
    {
        var vm = await WithGames(Game("Partes", "", 10, GameStorage.Ul));
        Assert.False(vm.ConvertManyCommand.CanExecute(null));
        Assert.Equal(Strings.ConvertMany_Nothing, vm.ConvertManyDisabledReason);

        _backend.OnDrive.Add(Game("Inteiro", ".iso", 10));
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.ConvertManyCommand.CanExecute(null));
        Assert.Equal("", vm.ConvertManyDisabledReason);

        await vm.ConvertManyCommand.ExecuteAsync(null);
        Assert.Equal(["Inteiro"], Assert.Single(_dialogs.ConvertManyWindows).Rows.Select(r => r.Name));
        Assert.Empty(_backend.Converted); // "Cancelar"
    }

    [Fact]
    public async Task Converts_the_checked_ones_without_a_second_question_and_reports()
    {
        var vm = await WithGames(Game("Alpha", ".iso", 900), Game("Beta", ".iso", 800), Game("Gama", ".iso", 700));
        _dialogs.OnConvertMany = w => { w.CheckIsosCommand.Execute(null); w.Rows.Single(r => r.Name == "Gama").Checked = false; return true; };
        _backend.OnConvert = (g, _) =>
        {
            // The stick shows more free space after each game, as a real one would.
            _drives.Targets[Root] = _drives.Targets[Root]! with { FreeBytes = _drives.Targets[Root]!.FreeBytes + 100 * Mb };
            return Task.FromResult(new ConvertResult(g.Path, null));
        };

        await vm.ConvertManyCommand.ExecuteAsync(null);

        Assert.Equal(["Beta", "Alpha"], _backend.Converted.Select(g => g.Title));
        Assert.Empty(_dialogs.Questions);
        Assert.Equal("Convertidos: 2. O pendrive ganhou 200 MB livres.", Assert.Single(_dialogs.Reports).Lines[0]);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task A_full_stick_says_so_and_the_others_go_on()
    {
        var vm = await WithGames(Game("Alpha", ".iso", 700), Game("Beta", ".iso", 800), Game("Gama", ".iso", 900));
        _dialogs.OnConvertMany = w => { w.CheckIsosCommand.Execute(null); return true; };
        _backend.OnConvert = (g, _) => g.Title == "Beta"
            ? Task.FromException<ConvertResult>(new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)))
            : Task.FromResult(new ConvertResult(g.Path, null));

        await vm.ConvertManyCommand.ExecuteAsync(null);

        Assert.Equal(3, _backend.Converted.Count);
        var error = Assert.Single(_dialogs.Errors);
        Assert.Contains("Convertidos: 2.", error.Safe);
        Assert.Equal("Beta: " + Strings.Convert_DiskFull, error.Details);
        Assert.DoesNotContain("conectado", error.Details);
    }

    [Fact]
    public async Task Stick_pulled_out_talks_about_the_stick_and_not_about_space()
    {
        var vm = await WithGames(Game("Alpha", ".iso", 700));
        _dialogs.OnConvertMany = w => { w.CheckIsosCommand.Execute(null); return true; };
        _backend.OnConvert = (_, _) => Task.FromException<ConvertResult>(new IOException("The device is not ready.", unchecked((int)0x80070015)));

        await vm.ConvertManyCommand.ExecuteAsync(null);

        var details = Assert.Single(_dialogs.Errors).Details;
        Assert.Contains("conectado", details);
        Assert.DoesNotContain("sem espaço", details);
    }

    [Fact]
    public async Task Cancelling_says_how_many_were_left()
    {
        var vm = await WithGames(Game("Alpha", ".iso", 700), Game("Beta", ".iso", 800), Game("Gama", ".iso", 900));
        _dialogs.OnConvertMany = w => { w.CheckIsosCommand.Execute(null); return true; };
        var second = new TaskCompletionSource();
        _backend.OnConvert = async (g, ct) =>
        {
            if (g.Title == "Alpha") return new ConvertResult(g.Path, null);
            second.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return null!;
        };

        var run = vm.ConvertManyCommand.ExecuteAsync(null);
        await second.Task;
        vm.ConvertCancelCommand.Execute(null);
        await run;

        Assert.Equal(2, _backend.Converted.Count); // Gama never started
        Assert.StartsWith("Convertidos: 1. Não chegaram a ser convertidos: 2.", Assert.Single(_dialogs.Reports).Lines[0]);
    }

    [Fact]
    public void The_window_shows_the_games_and_unlocks_the_button() => Ui.Run(async () =>
    {
        var vm = Window(9_000, (Game("Alpha", ".iso", 700), 700, null), (Game("Beta", ".zso", 300), 700, "Motivo de teste"));
        var window = new ConvertManyDialog { DataContext = vm };
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        content.DataContext = vm;
        Ui.Host(content, 860, 520);
        await Ui.Settle();

        var apply = Ui.All<Button>(content).Single(b => Equals(b.Content, Strings.Zso_Apply));
        Assert.False(apply.IsEnabled);
        Assert.Contains(Ui.All<TextBlock>(content), t => t.Text == "Motivo de teste");
        Assert.Contains(Ui.All<TextBlock>(content), t => t.Text == "ISO → ZSO");

        vm.CheckIsosCommand.Execute(null);
        await Ui.Settle();
        Assert.True(apply.IsEnabled);
        Assert.Equal([true, false], Ui.All<CheckBox>(content).Select(c => c.IsChecked == true));
        window.Close();
    });
}
