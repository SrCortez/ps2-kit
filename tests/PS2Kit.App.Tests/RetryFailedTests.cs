using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Zso;

namespace PS2Kit.App.Tests;

/// <summary>"Tentar de novo só o que falhou" (plan, stage 2, objective 6): after a copy or a conversion with failures.</summary>
public sealed class RetryFailedTests
{
    private const long Mb = 1024L * 1024;
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-retry-" + Guid.NewGuid().ToString("N"));

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private static InstalledGame Game(string title) =>
        new(new GameCode("SLUS_203.12"), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", title + ".iso"), 700 * Mb, []);

    private async Task<GamesViewModel> WithGames(params InstalledGame[] games)
    {
        _backend.OnDrive.AddRange(games);
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, 50_000 * Mb);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, new FakeArtService(), _drives, _dialogs);
        await vm.SetDriveAsync(target);
        return vm;
    }

    private static Task<ConvertResult> Busy() =>
        Task.FromException<ConvertResult>(new IOException("The process cannot access the file because it is being used by another process.",
            unchecked((int)0x80070020)));

    [Fact]
    public async Task After_a_conversion_with_failures_it_offers_to_try_again_only_the_ones_that_failed()
    {
        var vm = await WithGames(Game("Alpha"), Game("Beta"), Game("Gama"));
        _dialogs.OnConvertMany = w => { w.CheckIsosCommand.Execute(null); return true; };
        var tries = 0;
        _backend.OnConvert = (g, _) => g.Title == "Beta" && tries++ == 0 ? Busy() : Task.FromResult(new ConvertResult(g.Path, null));
        _dialogs.Answers.Enqueue(true);

        await vm.ConvertManyCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains("Beta", question);
        Assert.DoesNotContain("Alpha", question);
        Assert.Equal(["Alpha", "Beta", "Gama", "Beta"], _backend.Converted.Select(g => g.Title));
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Saying_no_converts_nothing_else()
    {
        var vm = await WithGames(Game("Alpha"), Game("Beta"));
        _dialogs.OnConvertMany = w => { w.CheckIsosCommand.Execute(null); return true; };
        _backend.OnConvert = (g, _) => g.Title == "Beta" ? Busy() : Task.FromResult(new ConvertResult(g.Path, null));
        _dialogs.Answers.Enqueue(false);

        await vm.ConvertManyCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.Questions);
        Assert.Equal(2, _backend.Converted.Count);
    }

    [Fact]
    public async Task A_game_too_big_for_zso_is_not_offered_again_because_trying_again_cannot_help()
    {
        var vm = await WithGames(Game("Alpha"));
        _dialogs.OnConvertMany = w => { w.CheckIsosCommand.Execute(null); return true; };
        _backend.OnConvert = (_, _) => Task.FromException<ConvertResult>(new ZsoTooLargeException());

        await vm.ConvertManyCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.Errors);
        Assert.Empty(_dialogs.Questions);
    }

    [Fact]
    public async Task After_a_copy_with_failures_the_screen_says_the_button_tries_again_only_those()
    {
        _backend.ToPrepare.Add(Sample.Pending("Jogo A", "SLUS_200.01"));
        _backend.ToPrepare.Add(Sample.Pending("Jogo B", "SLUS_200.02"));
        _backend.FailWith = g => g.Title == "Jogo A" ? new IOException("in use", unchecked((int)0x80070020)) : null;
        var vm = await WithGames();
        await vm.AddPathsAsync([@"C:\isos"]);

        await vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.Equal(string.Format(Strings.Games_QueueSomeFailed, 1), vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.True(vm.AddToDriveCommand.CanExecute(null));

        _backend.FailWith = _ => null;
        await vm.AddToDriveCommand.ExecuteAsync(null);
        Assert.True(vm.Pending.All(p => p.IsDone));
        // The fake records only copies that went through: B on the first try, then A alone on the second.
        Assert.Equal(["Jogo B", "Jogo A"], _backend.Added.Select(a => a.Game.Title));
    }
}
