using PS2Kit.App.Elevation;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;
using static PS2Kit.App.Tests.Fakes.FakeFormat;

namespace PS2Kit.App.Tests;

/// <summary>
/// The goal "HD interno do PS2 (exFAT)" on the Formatar screen (stage 11), hidden in the distributed program. Only fakes: no
/// disk of this PC is listed, opened or formatted, and no window is shown.
/// </summary>
public sealed class FormatHddScreenTests
{
    private const long TiB = 1024L * 1024 * 1024 * 1024;
    private static readonly PendingFeatures Shown = new(MemoryCardWrites: true, InternalHdd: true);
    private static readonly PendingFeatures Hidden = new(MemoryCardWrites: false, InternalHdd: false);

    private static readonly DiskInfo Stick = Disk(volumes: Volume(@"G:\"));
    /// <summary>A 3 TB hard disk in a USB adapter, with an old NTFS volume.</summary>
    private static readonly DiskInfo Big = Disk(5, "WD30EZRZ", size: 3 * TiB, serial: "S-5", volumes: Volume(@"H:\", "Velho", "NTFS", 3 * TiB - Gib, 2 * TiB));

    private static readonly DiskFailure Apa = new(
        "Este HD está no formato clássico do PS2 e pode ter jogos e saves. O PS2 Kit parou sem apagar nada.",
        "Nada foi apagado: o HD continua como estava. O seu PC não foi afetado.",
        "Se quer mesmo começar do zero, marque a caixa Apagar também o formato clássico do PS2 e tente de novo.",
        "Bloco 0 com a marca APA.") { Untouched = true, Kind = FailureKind.ApaFound, ApaMark = MarkA };

    private const string MarkA = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string MarkB = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDiskCatalog _catalog = new(Internal(), Stick);
    private readonly FakeFormatClient _client = new();
    private readonly List<string> _opened = [];

    private FormatViewModel Screen(PendingFeatures? pending = null)
    {
        var vm = FakeFormat.Screen(_dialogs, _catalog, _client, pending: pending ?? Shown);
        vm.OpenPage = _opened.Add;
        return vm;
    }

    private static ObjectiveChoice Goal(FormatViewModel vm, ProfileId id) => vm.Objectives.Single(o => o.Profile.Id == id);

    private static async Task Choose(FormatViewModel vm, ProfileId id)
    {
        vm.Objective = Goal(vm, id);
        await (vm.RefreshCommand.ExecutionTask ?? Task.CompletedTask);
    }

    // ---- Hidden or shown

    [Fact]
    public void Hdd_goal_is_hidden_unless_allowed()
    {
        var hidden = Screen(Hidden);
        Assert.False(hidden.ShowInternalHdd);
        Assert.Equal(FormatProfile.All.Where(p => p.Id != ProfileId.Ps2HddExFat), hidden.Objectives.Select(o => o.Profile));
        // Not even by hand: a goal that is not on the screen is never taken.
        hidden.Objective = new ObjectiveChoice(FormatProfile.Of(ProfileId.Ps2HddExFat), _ => { });
        Assert.Null(hidden.Objective);
        Assert.False(hidden.IsHddGoal);

        var shown = Screen();
        Assert.True(shown.ShowInternalHdd);
        Assert.Equal(FormatProfile.All, shown.Objectives.Select(o => o.Profile));
        Assert.Equal(ProfileId.Ps2HddExFat, shown.Objectives[^1].Profile.Id);
    }

    [Fact]
    public void Build_and_command_line_decide_the_hidden_goal()
    {
#if DEBUG
        Assert.True(PendingFeatures.Current.InternalHdd);
#else
        Assert.False(PendingFeatures.Current.InternalHdd);
#endif
        Assert.Equal("--hd-interno", PendingFeatures.InternalHddSwitch);
        Assert.False(PendingFeatures.For([], Hidden).InternalHdd);
        Assert.False(PendingFeatures.For(["--pasta-teste", "--hd"], Hidden).InternalHdd);
        Assert.True(PendingFeatures.For(["--hd-interno"], Hidden).InternalHdd);
        Assert.True(PendingFeatures.For(["--HD-INTERNO"], Hidden).InternalHdd);
        Assert.True(PendingFeatures.For([], Shown).InternalHdd);
        // The option shows only this goal: what else is hidden stays as the build says.
        Assert.False(PendingFeatures.For(["--hd-interno"], Hidden).MemoryCardWrites);
        Assert.True(PendingFeatures.For(["--hd-interno"], Shown).MemoryCardWrites);
    }

    /// <summary>A launcher that fails the test if anything asks Windows for the administrator prompt.</summary>
    private sealed class NoPromptLauncher : IWorkerLauncher
    {
        public int Starts { get; private set; }

        public LaunchedWorker Start(string exe, IReadOnlyList<string> args)
        {
            Starts++;
            throw new Xunit.Sdk.XunitException("Pediu a pergunta do Windows para um objetivo escondido.");
        }
    }

    /// <summary>
    /// Every way the goal could reach the administrator prompt in a Release build without <c>--hd-interno</c>: the
    /// screen, the real <see cref="FormatClient"/> (with or without a mark of block 0) and the stick update with the real
    /// client behind it. The launcher fails the test if it is ever called, and no disk is even listed.
    /// </summary>
    [Fact]
    public async Task Release_without_the_option_never_reaches_windows_by_any_path()
    {
        var release = PendingFeatures.For([], Hidden);
        Assert.False(release.InternalHdd);

        // The screen: not offered, and a choice made elsewhere is not taken.
        var vm = Screen(release);
        await vm.RefreshAsync();
        Assert.DoesNotContain(vm.Objectives, o => o.Profile.Id == ProfileId.Ps2HddExFat);
        vm.Objective = Goal(Screen(Shown), ProfileId.Ps2HddExFat);
        Assert.NotEqual(ProfileId.Ps2HddExFat, vm.Objective?.Profile.Id);

        // The real client, as App builds it for this start of the program.
        var launcher = new NoPromptLauncher();
        var catalog = new FakeDiskCatalog(Internal(), Stick);
        var client = new FormatClient(catalog, () => new ProtectedPaths([@"C:\"]), launcher, @"C:\PS2Kit\PS2Kit.exe", pending: release);
        foreach (var mark in (string?[])[null, MarkA])
        {
            var outcome = Assert.IsType<FormatOutcome.Failed>(
                await client.RunAsync(Stick.Identity, ProfileId.Ps2HddExFat, new Progress<FormatProgress>(), default, mark));
            Assert.True(outcome.Failure.Untouched);
        }

        // A saved job or the update screen, with the real client behind the step.
        var step = new ClientFormatStep(client, Stick.Identity, ProfileId.Ps2HddExFat);
        var failed = Assert.IsType<FormatStepOutcome.Failed>(await step.RunAsync(new Progress<FormatProgress>(), default));
        Assert.True(failed.Failure.Untouched);

        Assert.Equal(0, launcher.Starts);
        Assert.Equal(0, catalog.Reads);
        Assert.Empty(_client.Requests);
    }

    // ---- What the goal shows

    [Fact]
    public void Hdd_goal_has_its_own_phrase_and_the_not_confirmed_line()
    {
        var goal = Goal(Screen(), ProfileId.Ps2HddExFat);
        Assert.Equal("HD interno do PS2 (exFAT)", goal.Profile.Name);
        Assert.Equal(Strings.Format_PhrasePs2Hdd + " " + Strings.Format_NotConfirmed, goal.Phrase);
        Assert.Contains("OPL 1.2", goal.Phrase);
        Assert.Contains("formato clássico", goal.Phrase);
        Assert.DoesNotContain("pronto", goal.Phrase, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("funciona", goal.Phrase, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Strings.Format_PhrasePs3Fat32 + " " + Strings.Format_NotConfirmed, Goal(Screen(), ProfileId.Ps3Fat32).Phrase);
    }

    [Fact]
    public async Task Hdd_goal_shows_the_warning_and_the_help_link()
    {
        var vm = Screen();
        await vm.RefreshAsync();
        vm.Selected = vm.Disks[^1];
        await Choose(vm, ProfileId.Ps2ExFat);
        Assert.False(vm.IsHddGoal);
        Assert.False(vm.OpenHddHelpCommand.CanExecute(null));

        await Choose(vm, ProfileId.Ps2HddExFat);
        Assert.True(vm.IsHddGoal);
        Assert.Contains("vazio ou sem partição", Strings.Format_HddWarning);
        vm.OpenHddHelpCommand.Execute(null);
        var url = Assert.Single(_opened);
        Assert.True(ShellService.IsWebPage(url));
        Assert.EndsWith("/docs/ajuda/hd-interno.md", url);
        Assert.StartsWith(PS2Kit.Core.ProductInfo.SourceUrl + "/", url);
    }

    [Fact]
    public void Help_page_of_the_link_is_in_the_repository_and_names_third_parties_only()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        var relative = FormatViewModel.HddHelpUrl[(PS2Kit.Core.ProductInfo.SourceUrl + "/blob/main/").Length..];
        var path = Path.Combine(dir!.FullName, relative);
        if (!File.Exists(path)) return;   // the page stays out of the public copy of the repository while the option is hidden
        var page = File.ReadAllText(path);
        Assert.Contains("https://github.com/israpps/HDL-Batch-installer", page);
        Assert.Contains("PFS2 HDD Manager", page);
        Assert.Contains("não baixa nem inclui", page);
        Assert.Contains("Ainda não conferido num console", page);
    }

    // ---- The list follows the size limit of the goal

    [Fact]
    public async Task Over_2_tb_without_the_hdd_goal_is_refused_with_a_hint_only_when_the_goal_is_shown()
    {
        _catalog.Disks = [Internal(), Big];

        var shown = Screen();
        await shown.RefreshAsync();
        Assert.Equal(DiskPolicy.Over2Tb + " " + Strings.Format_Over2TbHint, Assert.Single(shown.Refused, r => r.Name.Contains("WD30EZRZ")).Reason);
        Assert.Contains("HD interno do PS2 (exFAT)", Strings.Format_Over2TbHint);

        var hidden = Screen(Hidden);
        await hidden.RefreshAsync();
        Assert.Equal(DiskPolicy.Over2Tb, Assert.Single(hidden.Refused, r => r.Name.Contains("WD30EZRZ")).Reason);
    }

    [Fact]
    public async Task Choosing_the_hdd_goal_reads_the_list_again_with_its_limit()
    {
        _catalog.Disks = [Internal(), Big];
        var vm = Screen();
        await vm.RefreshAsync();
        await Choose(vm, ProfileId.Ps2ExFat);
        var reads = _catalog.Reads;
        Assert.Empty(vm.Disks);

        await Choose(vm, ProfileId.Ps2Fat32); // same limit: nothing to read again
        Assert.Equal(reads, _catalog.Reads);

        await Choose(vm, ProfileId.Ps2HddExFat);
        Assert.Equal(reads + 1, _catalog.Reads);
        Assert.Equal([5], vm.Disks.Select(d => d.Disk.Number));
        Assert.DoesNotContain(vm.Refused, r => r.Name.Contains("WD30EZRZ"));
        vm.Selected = vm.Disks[0];
        Assert.Null(vm.PlanProblem);
        Assert.True(vm.CanConfirm);
    }

    [Fact]
    public async Task Leaving_the_hdd_goal_drops_a_selected_disk_over_2_tb_and_the_typed_text()
    {
        _catalog.Disks = [Internal(), Big];
        var vm = Screen();
        await vm.RefreshAsync();
        await Choose(vm, ProfileId.Ps2HddExFat);
        vm.Selected = vm.Disks[0];
        vm.Typed = "H";
        vm.KnowsAll = true;
        Assert.True(vm.FormatCommand.CanExecute(null));

        // The reading that the change starts waits here, so the moment before it ends can be looked at.
        using var gate = new ManualResetEventSlim();
        _catalog.OnList = () => { gate.Wait(); return _catalog.Disks; };
        vm.Objective = Goal(vm, ProfileId.Ps2ExFat);
        // At once, before the list is read again: nothing typed, and the plan itself refuses.
        Assert.Equal("", vm.Typed);
        Assert.False(vm.KnowsAll);
        Assert.Same(vm.Disks[0], vm.Selected);
        Assert.NotNull(vm.PlanProblem);
        Assert.False(vm.FormatCommand.CanExecute(null));

        gate.Set();
        await (vm.RefreshCommand.ExecutionTask ?? Task.CompletedTask);
        Assert.Null(vm.Selected);
        Assert.Empty(vm.Disks);
        Assert.StartsWith(DiskPolicy.Over2Tb, Assert.Single(vm.Refused, r => r.Name.Contains("WD30EZRZ")).Reason);
    }

    [Fact]
    public async Task Not_usb_disk_gets_the_sentence_of_the_hdd_goal_only_with_it()
    {
        _catalog.Disks = [Internal(), Disk(1, "HD SATA", bus: 11, size: 3 * TiB, serial: "S-1")];
        var vm = Screen();
        await vm.RefreshAsync();
        Assert.DoesNotContain(vm.Refused, r => r.Reason.Contains("adaptador"));
        await Choose(vm, ProfileId.Ps2HddExFat);
        Assert.Contains(vm.Refused, r => r.Name.Contains("HD SATA") && r.Reason.Contains("Tire o HD do PC e ligue por um adaptador USB"));
        Assert.Empty(vm.Disks);
    }

    // ---- Confirmation

    [Fact]
    public async Task Hdd_goal_always_asks_the_second_box()
    {
        _catalog.Disks = [Disk(volumes: Volume(@"G:\", free: 14 * Gib - 1024))]; // removable and empty: the box is not asked today
        var vm = Screen();
        await vm.RefreshAsync();
        vm.Selected = vm.Disks[0];
        await Choose(vm, ProfileId.Ps2ExFat);
        Assert.False(vm.NeedsKnowsAll);

        await Choose(vm, ProfileId.Ps2HddExFat);
        vm.Selected = vm.Disks[0];
        Assert.True(vm.NeedsKnowsAll);
        vm.Typed = "G";
        Assert.False(vm.FormatCommand.CanExecute(null));
        vm.KnowsAll = true;
        Assert.True(vm.FormatCommand.CanExecute(null));
    }

    // ---- The classic PS2 format: the box is offered in any goal of this screen, tied to the block 0 that was refused

    private async Task<FormatViewModel> RefusedForApaAsync(ProfileId goal = ProfileId.Ps2HddExFat, string mark = MarkA)
    {
        var vm = Screen();
        await vm.RefreshAsync();
        await Choose(vm, goal);
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
        Assert.False(vm.OffersEraseApa);
        vm.Typed = "G";
        vm.KnowsAll = true;
        var failure = Apa with { ApaMark = mark };
        _client.Outcome = new FormatOutcome.Failed(failure);
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Same(failure, _dialogs.Failures[^1]);
        await vm.RefreshAsync();
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
        return vm;
    }

    [Theory]
    [InlineData(ProfileId.Ps2ExFat)]
    [InlineData(ProfileId.Ps2Fat32)]
    [InlineData(ProfileId.Ps3Fat32)]
    [InlineData(ProfileId.Ps2HddExFat)]
    public async Task Apa_refusal_offers_the_box_in_any_goal(ProfileId goal)
    {
        var vm = await RefusedForApaAsync(goal);
        Assert.True(vm.OffersEraseApa);
        Assert.False(vm.EraseApa);
        Assert.Equal("Apagar também o formato clássico do PS2", Strings.Format_EraseApa);
    }

    [Fact]
    public async Task Apa_box_is_unchecked_by_changing_disk_goal_or_list()
    {
        _catalog.Disks = [Internal(), Stick, Disk(6, "Outro", serial: "S-6", volumes: Volume(@"J:\"))];
        var vm = await RefusedForApaAsync();

        vm.EraseApa = true;
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 6); // another disk
        Assert.False(vm.OffersEraseApa);
        Assert.False(vm.EraseApa);
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
        Assert.True(vm.OffersEraseApa);
        Assert.False(vm.EraseApa);

        vm.EraseApa = true;
        await Choose(vm, ProfileId.Ps2ExFat); // another goal: still offered, unchecked
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
        Assert.True(vm.OffersEraseApa);
        Assert.False(vm.EraseApa);

        vm.EraseApa = true;
        await vm.RefreshAsync(); // the list read again
        Assert.False(vm.EraseApa);
    }

    [Fact]
    public async Task Apa_refusal_is_forgotten_when_the_disk_leaves_a_reading_of_the_list()
    {
        var vm = await RefusedForApaAsync(ProfileId.Ps2ExFat);
        _catalog.Disks = [Internal()];
        await vm.RefreshAsync();
        _catalog.Disks = [Internal(), Stick]; // the same identity, back: it may be another disk
        await vm.RefreshAsync();
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
        Assert.False(vm.OffersEraseApa);
    }

    [Fact]
    public async Task Apa_refusal_is_forgotten_when_a_reading_fails()
    {
        var vm = await RefusedForApaAsync(ProfileId.Ps2ExFat);
        _catalog.OnList = () => throw new IOException("english");
        await vm.RefreshAsync();
        _catalog.OnList = null;
        await vm.RefreshAsync();
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
        Assert.False(vm.OffersEraseApa);
    }

    [Fact]
    public async Task Apa_refusal_is_forgotten_when_the_name_of_the_disk_changes()
    {
        var vm = await RefusedForApaAsync(ProfileId.Ps2ExFat);
        _catalog.Disks = [Internal(), Stick with { Model = "Outro modelo" }]; // same identity, another name
        await vm.RefreshAsync();
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
        Assert.False(vm.OffersEraseApa);
    }

    [Fact]
    public async Task Erase_apa_cannot_be_checked_when_not_offered()
    {
        var vm = Screen();
        await vm.RefreshAsync();
        await Choose(vm, ProfileId.Ps2HddExFat);
        vm.Selected = vm.Disks[0];
        vm.EraseApa = true;
        Assert.False(vm.EraseApa);
    }

    [Fact]
    public async Task Mark_is_sent_only_when_checked()
    {
        var vm = await RefusedForApaAsync(ProfileId.Ps2ExFat);
        Assert.Equal([null], _client.EraseApaMarks);

        _client.Outcome = FakeFormatClient.Ready(@"G:\");
        vm.Typed = "G";
        await vm.FormatCommand.ExecuteAsync(null); // offered, not checked
        Assert.Equal([null, null], _client.EraseApaMarks);
    }

    [Fact]
    public async Task Checked_box_sends_the_mark_of_the_refused_block()
    {
        var vm = await RefusedForApaAsync(ProfileId.Ps2ExFat);
        vm.Typed = "G";
        vm.EraseApa = true;
        _client.Outcome = FakeFormatClient.Ready(@"G:\");
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Equal([null, MarkA], _client.EraseApaMarks);
        Assert.Equal(ProfileId.Ps2ExFat, _client.Requests[^1].Profile);
        Assert.False(vm.EraseApa);
    }

    [Fact]
    public async Task A_new_refusal_with_another_mark_replaces_the_old_one()
    {
        var vm = await RefusedForApaAsync(ProfileId.Ps2ExFat, MarkA);
        vm.Typed = "G";
        vm.EraseApa = true;
        // The disk in the adapter now is another, with the same identity: the worker stops again with its own mark.
        _client.Outcome = new FormatOutcome.Failed(Apa with { ApaMark = MarkB });
        await vm.FormatCommand.ExecuteAsync(null);
        await vm.RefreshAsync();
        vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
        Assert.True(vm.OffersEraseApa);
        Assert.False(vm.EraseApa);
        vm.Typed = "G";
        vm.EraseApa = true;
        _client.Outcome = FakeFormatClient.Ready(@"G:\");
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Equal([null, MarkA, MarkB], _client.EraseApaMarks);
    }

    [Fact]
    public async Task Update_stick_apa_refusal_says_nothing_was_erased_and_points_to_the_formatar_screen()
    {
        _client.Outcome = new FormatOutcome.Failed(Apa);
        var step = new ClientFormatStep(_client, Stick.Identity, ProfileId.Ps2ExFat);
        var failed = Assert.IsType<FormatStepOutcome.Failed>(await step.RunAsync(new Progress<FormatProgress>(), default));
        Assert.Equal(FailureKind.ApaFound, failed.Failure.Kind);
        Assert.True(failed.Failure.Untouched);
        Assert.Equal(Apa.What, failed.Failure.What);
        Assert.Contains("Nada foi apagado", failed.Failure.Safe);
        Assert.Equal(Strings.Client_ApaUseFormatar, failed.Failure.Do);
        Assert.Contains("tela Formatar", Strings.Client_ApaUseFormatar);
        Assert.DoesNotContain("marque a caixa", failed.Failure.Do);
        Assert.Equal([null], _client.EraseApaMarks); // this screen never sends a mark
    }

    // ---- After the formatting

    [Fact]
    public async Task After_success_the_next_step_line_shows_only_for_the_hdd()
    {
        foreach (var id in (ProfileId[])[ProfileId.Ps2ExFat, ProfileId.Ps2HddExFat])
        {
            var vm = Screen();
            await vm.RefreshAsync();
            await Choose(vm, id);
            vm.Selected = vm.Disks.Single(d => d.Disk.Number == 4);
            vm.Typed = "G";
            vm.KnowsAll = true;
            await vm.FormatCommand.ExecuteAsync(null);
            Assert.Equal(id == ProfileId.Ps2HddExFat, vm.SuccessText!.Contains(Strings.Format_HddNext));
            Assert.Contains("ainda não foi conferido num console", vm.SuccessText);
        }
        Assert.Contains("Ejetar", Strings.Format_HddNext);
    }

    [Fact]
    public async Task Test_of_a_formatted_disk_over_2_tb_is_offered_with_the_limit_of_its_goal()
    {
        _catalog.Disks = [Internal(), Big];
        var vm = Screen();
        await vm.RefreshAsync();
        await Choose(vm, ProfileId.Ps2HddExFat);
        vm.Selected = vm.Disks[0];
        vm.Typed = "H";
        vm.KnowsAll = true;
        var gpt = "GPT:{0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0}";
        _client.Outcome = new FormatOutcome.Ready(
            new ActualLayout(false, 1, 0, false, 1_048_576, "exFAT", 131072, "PS2", @"H:\", new Guid("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7")), gpt);
        _client.OnDone = () => _catalog.Disks = [Internal(), Big with { LayoutId = gpt, Volumes = [Volume(@"H:\", "PS2", "exFAT", 3 * TiB - 2 * 1048576, 3 * TiB - Gib)] }];
        await vm.FormatCommand.ExecuteAsync(null);
        await (vm.RefreshCommand.ExecutionTask ?? Task.CompletedTask);
        Assert.Contains("GPT", vm.SuccessText);
        Assert.NotNull(vm.TestOffer);
    }

    // ---- The update screen

    [Fact]
    public async Task Update_stick_screen_never_offers_the_hdd_goal()
    {
        var screen = new ClientViewModel(new FakeClientBackend(), new FakeArtService(), _dialogs);
        Assert.Equal([ProfileId.Ps2ExFat, ProfileId.Ps2Fat32], screen.Profiles);
        screen.SelectedProfile = ProfileId.Ps2HddExFat;
        Assert.NotEqual(ProfileId.Ps2HddExFat, screen.SelectedProfile);

        // A saved job with any other goal is refused by the step itself, without asking Windows anything.
        foreach (var id in (ProfileId[])[ProfileId.Ps2HddExFat, ProfileId.Ps3Fat32, (ProfileId)99])
        {
            var step = new ClientFormatStep(_client, Stick.Identity, id);
            var failed = Assert.IsType<FormatStepOutcome.Failed>(await step.RunAsync(new Progress<FormatProgress>(), default));
            Assert.True(failed.Failure.Untouched);
            Assert.Equal(Strings.Elevation_NotTouched, failed.Failure.Safe);
        }
        Assert.Empty(_client.Requests);

        foreach (var id in (ProfileId[])[ProfileId.Ps2ExFat, ProfileId.Ps2Fat32])
            await new ClientFormatStep(_client, Stick.Identity, id).RunAsync(new Progress<FormatProgress>(), default);
        Assert.Equal([ProfileId.Ps2ExFat, ProfileId.Ps2Fat32], _client.Requests.Select(r => r.Profile));
        Assert.Equal([null, null], _client.EraseApaMarks);
    }
}
