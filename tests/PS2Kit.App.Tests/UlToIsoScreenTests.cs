using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Check;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>"Voltar para ISO…": the button of the screen and the "Corrigir" of the check. The backend and the windows are fakes.</summary>
public sealed class UlToIsoScreenTests
{
    private const long Mb = 1024L * 1024;
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-ultoiso-" + Guid.NewGuid().ToString("N"));
    private static readonly GameCode PesCode = new("SLES_545.55");

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private static readonly InstalledGame Pes = new(PesCode, "PES 6", GameStorage.Ul, Path.Combine(Root, "ul.cfg"), 1_500 * Mb, []);
    private static readonly InstalledGame Gt = new(new GameCode("SCUS_973.28"), "Gran Turismo 4", GameStorage.Ul, Path.Combine(Root, "ul.cfg"), 2_000 * Mb, []);
    private static readonly InstalledGame Ffx = new(new GameCode("SLUS_203.12"), "Final Fantasy X", GameStorage.IsoDvd, Path.Combine(Root, "DVD", "SLUS_203.12.Final Fantasy X.iso"), 3_000 * Mb, []);

    private async Task<GamesViewModel> WithGames(params InstalledGame[] games)
    {
        _backend.OnDrive.AddRange(games);
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, 50_000 * Mb);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, new FakeArtService(), _drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    private static InstalledGameViewModel Row(GamesViewModel vm, string title) => vm.Installed.Single(g => g.Title == title);

    [Fact]
    public async Task Button_follows_the_selected_game()
    {
        var vm = await WithGames(Ffx, Pes);

        vm.Selected = Row(vm, "Final Fantasy X");
        Assert.Equal("Converter ISO ↔ ZSO…", vm.ConvertButtonText);
        Assert.Equal(Strings.Games_ConvertTip, vm.ConvertButtonTip);
        Assert.True(vm.ConvertCommand.CanExecute(null));

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Selected = Row(vm, "PES 6");
        Assert.Equal("Voltar para ISO…", vm.ConvertButtonText);
        Assert.Equal(Strings.Games_ConvertUlTip, vm.ConvertButtonTip);
        Assert.Contains(nameof(vm.ConvertButtonText), changed);
        Assert.True(vm.ConvertCommand.CanExecute(null));
        Assert.Equal("", vm.ConvertDisabledReason);
    }

    [Fact]
    public async Task Question_says_from_parts_to_iso_without_the_zso_note()
    {
        var vm = await WithGames(Pes);
        vm.Selected = Row(vm, "PES 6");
        _dialogs.Answers.Enqueue(false);

        await vm.ConvertCommand.ExecuteAsync(null);

        var q = Assert.Single(_dialogs.Questions);
        Assert.Contains("PES 6: em partes → ISO", q);
        Assert.Contains(Strings.Convert_UlNote, q);
        Assert.DoesNotContain(Strings.Games_ZsoNote, q);
        Assert.DoesNotContain("ZSO", q);
        Assert.Empty(_backend.Converted);
    }

    [Fact]
    public async Task Accepting_converts_and_rereads()
    {
        var vm = await WithGames(Pes, Gt);
        vm.Selected = Row(vm, "PES 6");
        _dialogs.Answers.Enqueue(true);

        await vm.ConvertCommand.ExecuteAsync(null);

        Assert.Equal([Pes], _backend.Converted);
        var pes = Row(vm, "PES 6");
        Assert.Equal(GameStorage.IsoDvd, pes.Model.Storage);
        Assert.Equal(GameStorage.Ul, Row(vm, "Gran Turismo 4").Model.Storage);   // the other split game is untouched
        Assert.False(vm.StatusIsError);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Refused_game_shows_the_reason()
    {
        var vm = await WithGames(Pes);
        _backend.WhyCannotConvertFor = g => g.Storage == GameStorage.Ul
            ? "Este jogo tem 4,5 GB e o pendrive é FAT32, que não aceita arquivo de 4 GB ou mais." : null;
        vm.Selected = Row(vm, "PES 6");

        await vm.ConvertCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Questions);
        var error = Assert.Single(_dialogs.Errors);
        Assert.Contains("FAT32", $"{error.What} {error.Safe} {error.Do} {error.Details}");
        Assert.Empty(_backend.Converted);
    }

    [Fact]
    public async Task Failed_split_game_is_retried_alone()
    {
        var vm = await WithGames(Pes, Gt);
        var tries = 0;
        _backend.OnConvert = (g, _) => ++tries == 1
            ? Task.FromException<ConvertResult>(new IOException("falhou"))
            : Task.FromResult(new ConvertResult(Path.Combine(Root, "DVD", "x.iso"), null));
        vm.Selected = Row(vm, "PES 6");
        _dialogs.Answers.Enqueue(true);   // convert
        _dialogs.Answers.Enqueue(true);   // try again the one that failed

        await vm.ConvertCommand.ExecuteAsync(null);

        // Both split games share ul.cfg as their path: the second try must take only the one that failed.
        Assert.Equal([Pes, Pes], _backend.Converted);
    }

    [Fact]
    public async Task Convert_many_still_leaves_split_games_out()
    {
        var vm = await WithGames(Ffx, Pes);
        ConvertManyViewModel? window = null;
        _dialogs.OnConvertMany = w => { window = w; return false; };

        await vm.ConvertManyCommand.ExecuteAsync(null);

        Assert.NotNull(window);
        Assert.Equal(["Final Fantasy X"], window!.Rows.Select(r => r.Name));
    }

    [Fact]
    public async Task Fix_from_the_check_closes_it_and_asks_to_convert()
    {
        var vm = await WithGames(Pes, Gt);
        var fix = new CheckFix(FixKind.UlToIso, null, Path.Combine(Root, "ul.cfg"), "Juntar as partes numa ISO", Code: PesCode);
        vm.DriveCheck = r => new CheckReport(r, [new CheckIssue(CheckSeverity.Tip, CheckArea.Ul, "\"PES 6\" está em partes sem precisar.", "", null, fix)], 2);
        var closed = 0;
        _dialogs.OnDriveCheck = w =>
        {
            w.CloseRequested += (_, _) => closed++;
            w.RecheckAsync().ContinueWith(_ => w.FixAsync(w.Rows[0])).Unwrap().GetAwaiter().GetResult();
        };
        _dialogs.Answers.Enqueue(true);

        await vm.CheckDriveCommand.ExecuteAsync(null);

        Assert.Equal(1, closed);
        var q = Assert.Single(_dialogs.Questions);   // the question of the conversion, not "Corrigir?"
        Assert.Contains("PES 6: em partes → ISO", q);
        Assert.Equal([Pes], _backend.Converted);
        Assert.Equal(PesCode, Assert.Single(_dialogs.DriveChecks).ConvertToIso);
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Fix_whose_game_is_gone_says_so()
    {
        var vm = await WithGames(Gt);
        var fix = new CheckFix(FixKind.UlToIso, null, Path.Combine(Root, "ul.cfg"), "Juntar as partes numa ISO", Code: PesCode);
        vm.DriveCheck = r => new CheckReport(r, [new CheckIssue(CheckSeverity.Tip, CheckArea.Ul, "\"PES 6\" está em partes sem precisar.", "", null, fix)], 1);
        _dialogs.OnDriveCheck = w => w.RecheckAsync().ContinueWith(_ => w.FixAsync(w.Rows[0])).Unwrap().GetAwaiter().GetResult();

        await vm.CheckDriveCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_backend.Converted);
        Assert.Equal(StickGameEdits.MissingGameText, vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }
}
