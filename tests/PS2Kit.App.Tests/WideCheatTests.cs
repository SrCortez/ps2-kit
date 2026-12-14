using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

/// <summary>"Procurar cheat de tela larga" in the cheat window, and the window inside the Games tab.</summary>
public sealed class WideCheatTests
{
    private static readonly GameCode Code = new("SLUS_215.03");
    private const string Glued = "Mastercode\n90100000 0C040000\n//[Widescreen 16:9]\n// by Fulano\n20100010 00000001\n20100014 00000002\n";

    private static Cheat C(string name, params string[] codes) => new(name, codes);

    private static WideCheatAnswer Found(DiscMatch match = DiscMatch.Same, bool hookMissing = false, DateTimeOffset? old = null, string extra = "") =>
        new(WideCheatStatus.Found, WideCheatFile.Read(Glued + extra), match, hookMissing, old);

    private static CheatEditorViewModel Make(Func<CancellationToken, Task<WideCheatAnswer>>? find, bool alone = false, params Cheat[] current) =>
        new("God Hand", Code, new CheatParse(current, 0), () => null, _ => null, null, find, "github.com/teste/cheats", alone);

    private static async Task<CheatEditorViewModel> Search(WideCheatAnswer answer, bool alone = false, params Cheat[] current)
    {
        var vm = Make(_ => Task.FromResult(answer), alone, current);
        await vm.FindWideCommand.ExecuteAsync(null);
        Assert.False(vm.IsFindingWide);
        return vm;
    }

    [Fact]
    public void Without_a_source_there_is_no_button()
    {
        Assert.False(Make(null).CanFindWide);
        Assert.True(Make(_ => Task.FromResult(Found())).CanFindWide);
    }

    [Fact]
    public async Task Found_shows_a_preview_and_changes_nothing()
    {
        var vm = await Search(Found(), current: C("Vida", "20000000 00000001"));
        Assert.Equal("Vida", Assert.Single(vm.Items).Name);
        Assert.Null(vm.Notice);
        Assert.Contains("Tela larga (16:9), com 2 códigos", vm.WidePreview);
        Assert.Contains(Strings.Wide_WillAddMasterToo, vm.WidePreview);
        Assert.Contains(Strings.Wide_ListStays, vm.WidePreview);
        Assert.Contains(Strings.Wide_SameDisc, vm.WidePreview);
        Assert.Contains(Strings.Wide_Risk, vm.WidePreview);
        Assert.Contains("by Fulano", vm.WidePreview);
        Assert.Contains("github.com/teste/cheats", vm.WidePreview);
    }

    [Fact]
    public async Task Use_appends_selects_and_keeps_the_author()
    {
        var vm = await Search(Found(), current: C("Vida", "20000000 00000001"));
        vm.UseWideCommand.Execute(null);
        Assert.Equal(["Vida", "Mastercode", "Tela larga (16:9)"], vm.Items.Select(i => i.Name));
        Assert.Equal("Tela larga (16:9)", vm.Selected!.Name);
        Assert.Equal(Strings.Wide_Added, vm.Notice);
        Assert.Null(vm.WidePreview);
        Assert.Contains("// by Fulano", System.Text.Encoding.UTF8.GetString(CheatFile.ToBytes("x", Code.Value, vm.Result)));
    }

    [Fact]
    public async Task Drop_closes_the_preview()
    {
        var vm = await Search(Found());
        vm.DropWideCommand.Execute(null);
        Assert.Null(vm.WidePreview);
        vm.UseWideCommand.Execute(null); // nothing to use anymore
        Assert.Empty(vm.Items);
    }

    [Fact]
    public async Task The_plan_is_made_again_on_use()
    {
        var vm = await Search(Found());
        vm.AddCommand.Execute(null);
        vm.Selected!.Name = "Minha";
        vm.Selected.CodesText = "90200000 0C050000";
        vm.UseWideCommand.Execute(null);
        Assert.Equal(["Minha", "Tela larga (16:9)"], vm.Items.Select(i => i.Name)); // now the hook of the user is the one that counts
    }

    [Fact]
    public async Task Each_answer_has_its_text()
    {
        foreach (var (status, text) in new[]
        {
            (WideCheatStatus.NotInBase, Strings.Wide_NotInBase), (WideCheatStatus.Offline, Strings.Wide_Offline),
            (WideCheatStatus.SiteRefused, Strings.Wide_Refused), (WideCheatStatus.NotACheatFile, Strings.Wide_NotACheat),
        })
        {
            var vm = await Search(new WideCheatAnswer(status));
            Assert.Equal(text, vm.Notice);
            Assert.Null(vm.WidePreview);
        }
    }

    [Fact]
    public async Task What_cannot_be_added_says_why()
    {
        string[] wide = ["20100010 00000001", "20100014 00000002"];
        Assert.Equal(Strings.Wide_AlreadyThere,
            (await Search(Found(), false, C("Mastercode", "90100000 0C040000"), C("16:9", wide))).Notice);
        Assert.Equal(Strings.Wide_AlreadyInMaster,
            (await Search(Found(), false, C("Mastercode", ["90100000 0C040000", .. wide]))).Notice);
        Assert.Equal(Strings.Wide_TooMany,
            (await Search(Found(), false, [.. Enumerable.Range(0, 250).Select(i => C("C" + i, "20000000 00000001"))])).Notice);
        Assert.Contains(Strings.Wide_WillAddMasterOnly, (await Search(Found(), false, C("16:9", wide))).WidePreview);
    }

    [Fact]
    public async Task Warnings_of_the_preview()
    {
        Assert.Contains(Strings.Wide_OtherDisc, (await Search(Found(DiscMatch.Different))).WidePreview);
        Assert.Contains(Strings.Wide_UnknownDisc, (await Search(Found(DiscMatch.Unknown))).WidePreview);
        Assert.Contains("02/12/2026", (await Search(Found(old: new DateTimeOffset(new DateTime(2026, 12, 2, 12, 0, 0))))).WidePreview);
        Assert.Contains("480p Mode", (await Search(Found(extra: "//[480p Mode]\n20100020 00000050\n"))).WidePreview);
        Assert.Contains(Strings.Wide_StartsAlone, (await Search(Found(), alone: true)).WidePreview);
        Assert.Contains(Strings.Wide_HookMissing, (await Search(Found(hookMissing: true))).WidePreview);
        // With a Mastercode of the user in use, the one of the collection does not matter.
        var own = await Search(Found(hookMissing: true), false, C("Mastercode", "90200000 0C050000"));
        Assert.DoesNotContain(Strings.Wide_HookMissing, own.WidePreview);
        Assert.Contains(Strings.Wide_KeepsMaster, own.WidePreview);
        Assert.Contains("ligue também a cheat \"Ligar tudo\"", (await Search(Found(), false, C("Ligar tudo", "90200000 0C050000"))).WidePreview);
    }

    [Fact]
    public async Task Stop_says_so()
    {
        var vm = Make(async ct => { await Task.Delay(Timeout.Infinite, ct); return Found(); });
        var run = vm.FindWideCommand.ExecuteAsync(null);
        Assert.True(vm.IsFindingWide);
        vm.StopWideCommand.Execute(null);
        await run;
        Assert.Equal(Strings.Wide_Stopped, vm.Notice);
        Assert.False(vm.IsFindingWide);
    }

    [Fact]
    public async Task Release_while_searching_changes_nothing()
    {
        var gate = new TaskCompletionSource<WideCheatAnswer>(); // deaf to the cancellation, like a read that cannot stop
        var vm = Make(_ => gate.Task);
        var run = vm.FindWideCommand.ExecuteAsync(null);
        vm.Release();
        vm.Release();
        gate.SetResult(Found());
        await run;
        Assert.Null(vm.WidePreview);
        Assert.Null(vm.Notice);
        Assert.Empty(vm.Items);
    }

    [Fact]
    public async Task Unexpected_failure_becomes_a_message()
    {
        var vm = Make(_ => throw new IOException("raw text"));
        await vm.FindWideCommand.ExecuteAsync(null);
        Assert.StartsWith(Strings.Wide_Failed, vm.Notice);
        Assert.DoesNotContain("raw text", vm.Notice);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Import_offers_to_split_a_glued_mastercode(bool yes)
    {
        var asked = new List<string>();
        var vm = new CheatEditorViewModel("x", Code, new CheatParse([C("Vida", "20000000 00000001")], 0), () => "a.cht", _ => Glued,
            q => { asked.Add(q); return yes && q == Strings.Wide_AskSplit; });
        vm.ImportFileCommand.Execute(null);
        Assert.Equal([Strings.Wide_AskSplit, Strings.Cheats_AskReplace], asked);
        Assert.Equal(yes ? ["Vida", "Mastercode", "Tela larga (16:9)"] : new[] { "Vida", "Mastercode" }, vm.Items.Select(i => i.Name));
    }

    // ---- Inside the Games tab

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-wide-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeGamesBackend _backend = new() { HasWideCheats = true };
    private readonly FakeDialogs _dialogs = new();

    private async Task<GamesViewModel> WithGame()
    {
        var drives = new FakeDriveService();
        var target = new DriveTarget(Root, TargetFileSystem.Fat32, 50L << 30);
        drives.Targets[Root] = target;
        _backend.OnDrive.Add(new InstalledGame(Code, "God Hand", GameStorage.IsoDvd, Path.Combine(Root, "DVD", "g.iso"), 1_000, []));
        var vm = new GamesViewModel(_backend, new FakeArtService(), drives, _dialogs);
        await vm.SetDriveAsync(target);
        vm.Selected = vm.Shown.Single();
        return vm;
    }

    [Fact]
    public async Task Widescreen_cheat_is_saved_and_enabled_in_choose_mode()
    {
        _backend.OnFindWide = _ => Task.FromResult(Found());
        var vm = await WithGame();
        _dialogs.OnCheatEditor = w =>
        {
            Assert.True(w.CanFindWide);
            // The search runs off this thread; the window would be pumping messages meanwhile.
            Task.Run(() => w.FindWideCommand.ExecuteAsync(null)).GetAwaiter().GetResult();
            w.UseWideCommand.Execute(null);
            return true;
        };
        _dialogs.Answers.Enqueue(true);

        await vm.CheatsCommand.ExecuteAsync(null);

        Assert.Equal(["Mastercode", "Tela larga (16:9)"], Assert.Single(_backend.CheatSaves).Cheats.Select(c => c.Name));
        Assert.True(Assert.Single(_backend.ConfigSaves).Settings.CheatsChoose);
    }

    [Fact]
    public async Task Closing_the_editor_stops_the_search_and_still_saves()
    {
        CancellationToken seen = default;
        _backend.OnFindWide = async ct => { seen = ct; await Task.Delay(Timeout.Infinite, ct); return Found(); };
        var vm = await WithGame();
        Task? run = null;
        _dialogs.OnCheatEditor = w =>
        {
            w.AddCommand.Execute(null);
            w.Selected!.Name = "Vida";
            w.Selected.CodesText = "20000000 00000001";
            run = w.FindWideCommand.ExecuteAsync(null);
            return true;
        };
        await vm.CheatsCommand.ExecuteAsync(null);
        await run!;
        Assert.True(seen.IsCancellationRequested);
        Assert.Equal("Vida", Assert.Single(Assert.Single(_backend.CheatSaves).Cheats).Name); // Salvar was not refused as "busy"
        Assert.False(vm.IsUsingDrive);
    }

    [Fact]
    public async Task Source_switched_off_hides_the_button()
    {
        _backend.HasWideCheats = false;
        var vm = await WithGame();
        await vm.CheatsCommand.ExecuteAsync(null);
        Assert.False(Assert.Single(_dialogs.CheatEditorWindows).CanFindWide);
    }
}
