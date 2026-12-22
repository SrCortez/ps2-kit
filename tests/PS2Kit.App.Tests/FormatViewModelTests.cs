using PS2Kit.App.Elevation;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Capacity;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;
using static PS2Kit.App.Tests.Fakes.FakeFormat;

namespace PS2Kit.App.Tests;

/// <summary>Only fakes: no disk of this PC is listed, opened or formatted, and no window is shown.</summary>
public sealed class FormatViewModelTests
{
    private static readonly DiskInfo Stick = Disk(volumes: Volume(@"G:\"));
    private static readonly DiskFailure Failure = new("O que houve.", "O que está a salvo.", "O que fazer.", "0x80070005");

    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDiskCatalog _catalog = new(Internal(), Stick);
    private readonly FakeFormatClient _client = new();
    private readonly FakeCapacity _capacity = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeGamesBackend _games = new();
    private Func<string, DriveType> _type = _ => DriveType.Removable;
    private ProtectedPaths _paths = new([@"C:\"]);

    private FormatViewModel Screen() => FakeFormat.Screen(_dialogs, _catalog, _client, _capacity, r => _type(r), () => _paths);

    private readonly FakeClientBackend _clientBackend = new();

    private MainViewModel Main(FormatViewModel format) =>
        new(new DriveViewModel(_drives, _dialogs), new GamesViewModel(_games, new FakeArtService(), _drives, _dialogs), format,
            new ClientViewModel(_clientBackend, new FakeArtService(), _dialogs), new SettingsViewModel(_clientBackend, _dialogs), Ui.Apps(), Ui.Themes());

    /// <summary>List read, the stick and exFAT chosen, nothing typed.</summary>
    private async Task<FormatViewModel> ChosenAsync(FormatViewModel? screen = null)
    {
        var vm = screen ?? Screen();
        await vm.RefreshAsync();
        vm.Selected = vm.Disks[0];
        vm.Objective = vm.Objectives.Single(o => o.Profile.Id == ProfileId.Ps2ExFat);
        return vm;
    }

    /// <summary>Everything filled in: only the click is missing.</summary>
    private async Task<FormatViewModel> ArmedAsync(FormatViewModel? screen = null)
    {
        var vm = await ChosenAsync(screen);
        vm.Typed = "G";
        Assert.True(vm.FormatCommand.CanExecute(null));
        return vm;
    }

    /// <summary>The same disk after our formatting: new table, one volume.</summary>
    private static DiskInfo Formatted(string layout = "MBR:AAAABBBB", string root = @"G:\") =>
        Stick with { LayoutId = layout, Volumes = [Volume(root, "PS2", "exFAT")] };

    private async Task<FormatViewModel> FormattedAsync(FormatViewModel? screen = null)
    {
        var vm = await ArmedAsync(screen);
        _client.OnDone = () => _catalog.Disks = [Internal(), Formatted()];
        await vm.FormatCommand.ExecuteAsync(null);
        await ListedAsync(vm);
        return vm;
    }

    /// <summary>The list is read again after the formatting command ended, not inside it.</summary>
    private static Task ListedAsync(FormatViewModel vm) => vm.RefreshCommand.ExecutionTask ?? Task.CompletedTask;

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    // ---- The list

    [Fact]
    public async Task Only_disks_approved_by_the_policy_can_be_chosen()
    {
        _catalog.Disks = [Internal(), Disk(1, "SATA", bus: 11, volumes: Volume(@"D:\")), Stick];
        var vm = Screen();
        await vm.RefreshAsync();
        Assert.Equal([4], vm.Disks.Select(d => d.Disk.Number));
        Assert.Equal(2, vm.Refused.Count);
        Assert.Contains("SSD Interno", vm.Refused[0].Name);
        Assert.Contains("nunca formata discos internos", vm.Refused[0].Reason);
        Assert.Null(vm.Selected); // never chosen for the user
    }

    [Fact]
    public async Task Disk_that_holds_the_program_is_refused_with_the_reason()
    {
        _paths = new ProtectedPaths([@"C:\", @"G:\"]);
        var vm = Screen();
        await vm.RefreshAsync();
        Assert.Empty(vm.Disks);
        Assert.Contains(vm.Refused, r => r.Reason.Contains("guarda o próprio PS2 Kit"));
        Assert.NotNull(vm.ListMessage);
    }

    [Fact]
    public async Task Disk_that_holds_the_games_folder_or_a_backup_is_refused_with_its_own_reason()
    {
        _paths = new ProtectedPaths([@"C:\"]) { UserRoots = [@"G:\"] };
        var vm = Screen();
        await vm.RefreshAsync();
        Assert.Empty(vm.Disks);
        Assert.Contains(vm.Refused, r => r.Reason == DiskPolicy.UserData);
        Assert.Contains("troque a pasta nas Configurações", DiskPolicy.UserData);
    }

    [Fact]
    public async Task Games_folder_on_another_disk_does_not_hide_the_stick()
    {
        _paths = new ProtectedPaths([@"C:\"]) { UserRoots = [@"E:\"] };
        var vm = Screen();
        await vm.RefreshAsync();
        Assert.Equal([4], vm.Disks.Select(d => d.Disk.Number));
    }

    [Fact]
    public void Internal_disk_put_in_the_selection_by_mistake_is_not_taken()
    {
        var vm = Screen();
        vm.Selected = new DiskChoice(Internal(), _ => DriveType.Fixed);
        Assert.Null(vm.Selected);
    }

    [Fact]
    public async Task Disks_are_read_off_the_ui_thread_with_a_loading_state()
    {
        var gate = new ManualResetEventSlim();
        _catalog.OnList = () => { gate.Wait(); return [Stick]; };
        var vm = Screen();
        var reading = vm.RefreshAsync(); // returns while the reading waits: it is not on this thread
        Assert.True(vm.IsLoading);
        Assert.False(vm.FormatCommand.CanExecute(null));
        gate.Set();
        await reading;
        Assert.False(vm.IsLoading);
        Assert.Single(vm.Disks);
    }

    [Fact]
    public async Task Slow_reading_that_ends_after_a_newer_one_is_discarded()
    {
        var gate = new ManualResetEventSlim();
        var calls = 0;
        _catalog.OnList = () =>
        {
            if (Interlocked.Increment(ref calls) > 1) return [Stick];
            gate.Wait();
            return [Disk(9, "Antigo", volumes: Volume(@"Z:\"))];
        };
        var vm = Screen();
        var slow = vm.RefreshAsync();
        await Until(() => calls == 1);
        await vm.RefreshAsync();
        gate.Set();
        await slow;
        Assert.Equal([4], vm.Disks.Select(d => d.Disk.Number));
    }

    [Fact]
    public async Task Failure_to_list_clears_everything_and_says_what_to_do()
    {
        var vm = await ArmedAsync();
        _catalog.OnList = () => throw new IOException("english");
        await vm.RefreshAsync();
        Assert.Empty(vm.Disks);
        Assert.Null(vm.Selected);
        Assert.Equal("", vm.Typed);
        Assert.False(vm.IsLoading);
        Assert.Contains("Atualizar", vm.ListMessage);
        Assert.DoesNotContain("english", vm.ListMessage);
        Assert.False(vm.FormatCommand.CanExecute(null));
    }

    // ---- What will be erased

    [Fact]
    public async Task Summary_shows_model_size_and_every_volume()
    {
        _catalog.Disks = [Disk(volumes: [Volume(@"G:\", "JOGOS", "FAT32", 10 * Gib, 7 * Gib), Volume(@"H:\", "", "exFAT", 4 * Gib, 4 * Gib)])];
        var vm = await ChosenAsync();
        Assert.Contains("Cruzer Blade", vm.Selected!.Name);
        Assert.Contains("15,0 GB", vm.Selected.Name);
        Assert.Equal("G: e H:", vm.Selected.LettersText);
        Assert.Equal(2, vm.Selected.Volumes.Count);
        Assert.Contains("G: · JOGOS", vm.Selected.Volumes[0]);
        Assert.Contains("3,0 GB", vm.Selected.Volumes[0]);
        Assert.Contains("H: · (sem nome)", vm.Selected.Volumes[1]);
        Assert.Contains("menos de 1 MB", vm.Selected.Volumes[1]);
        Assert.Contains("G:", vm.Instruction);
        Assert.DoesNotContain("H:", vm.Instruction);
        vm.Typed = "H";
        Assert.False(vm.FormatCommand.CanExecute(null));
        vm.Typed = "g:";
        Assert.True(vm.FormatCommand.CanExecute(null));
    }

    public static TheoryData<VolumeInfo> Unreadable =>
    [
        Volume(@"G:\", "", "", 0, 0), // locked BitLocker
        Volume(@"G:\", "", "FAT32", 0, 0),
        Volume(@"G:\", "", "", 8 * Gib, 0),
        Volume(@"G:\", "", "FAT32", 8 * Gib, 9 * Gib),
        Volume(@"G:\", "", "FAT32", 8 * Gib, -1),
        Volume(@"G:\", "", "RAW", 8 * Gib, 8 * Gib),
    ];

    [Theory]
    [MemberData(nameof(Unreadable))]
    public async Task Unknown_space_is_never_empty_and_asks_for_the_extra_mark(VolumeInfo volume)
    {
        _catalog.Disks = [Disk(volumes: volume)];
        var vm = await ChosenAsync();
        Assert.Contains("não foi possível ler", vm.Selected!.Volumes[0]);
        Assert.DoesNotContain("vazio", vm.Selected.Volumes[0]);
        vm.Typed = "G";
        Assert.True(vm.NeedsKnowsAll);
        Assert.False(vm.FormatCommand.CanExecute(null));
        vm.KnowsAll = true;
        Assert.True(vm.FormatCommand.CanExecute(null));
    }

    [Fact]
    public async Task Disk_without_partitions_is_not_called_empty()
    {
        _catalog.Disks = [Disk()];
        var vm = await ChosenAsync();
        Assert.DoesNotContain("vazio", Assert.Single(vm.Selected!.Volumes));
        Assert.True(vm.NeedsKnowsAll);
    }

    // ---- The confirmation

    [Theory]
    [InlineData("G", true)]
    [InlineData("g", true)]
    [InlineData(" g: ", true)]
    [InlineData("", false)]
    [InlineData(":", false)]
    [InlineData("H", false)]
    [InlineData("GG", false)]
    [InlineData("G:x", false)]
    [InlineData("APAGAR", false)]
    public async Task Button_is_released_only_by_the_right_letter(string typed, bool released)
    {
        var vm = await ChosenAsync();
        Assert.False(vm.FormatCommand.CanExecute(null));
        vm.Typed = typed;
        Assert.Equal(released, vm.FormatCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("APAGAR", true)]
    [InlineData("apagar", true)]
    [InlineData("G", false)]
    [InlineData("", false)]
    public async Task Disk_without_letter_asks_for_the_word(string typed, bool released)
    {
        _catalog.Disks = [Disk(volumes: Volume(null))];
        var vm = await ChosenAsync();
        Assert.Contains("APAGAR", vm.Instruction);
        vm.KnowsAll = true;
        vm.Typed = typed;
        Assert.Equal(released, vm.FormatCommand.CanExecute(null));
    }

    [Fact]
    public async Task External_hard_drive_asks_for_the_second_mark()
    {
        _type = _ => DriveType.Fixed;
        var vm = await ChosenAsync();
        vm.Typed = "G";
        Assert.True(vm.NeedsKnowsAll);
        Assert.False(vm.FormatCommand.CanExecute(null));
        await vm.FormatCommand.ExecuteAsync(null); // even if something calls it
        Assert.Empty(_client.Requests);
        vm.KnowsAll = true;
        Assert.True(vm.FormatCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(29, 30, false)] // 59 GiB = 63,4 decimal GB
    [InlineData(40, 40, true)]
    public async Task More_than_64_gb_used_in_all_volumes_asks_for_the_second_mark(int first, int second, bool asks)
    {
        _catalog.Disks = [Disk(size: 250 * Gib, volumes:
            [Volume(@"G:\", size: 100 * Gib, free: (100 - first) * Gib), Volume(@"H:\", size: 100 * Gib, free: (100 - second) * Gib)])];
        var vm = await ChosenAsync();
        Assert.Equal(asks, vm.NeedsKnowsAll);
    }

    [Fact]
    public async Task Changing_the_disk_or_the_objective_clears_what_was_typed()
    {
        _type = _ => DriveType.Fixed;
        _catalog.Disks = [Stick, Disk(5, "Outro", serial: "S-5", volumes: Volume(@"H:\"))];
        var vm = await ChosenAsync();
        (vm.Typed, vm.KnowsAll) = ("G", true);
        vm.Objective = vm.Objectives[1];
        Assert.Equal(("", false), (vm.Typed, vm.KnowsAll));

        (vm.Typed, vm.KnowsAll) = ("G", true);
        vm.Selected = vm.Disks[1];
        Assert.Equal(("", false), (vm.Typed, vm.KnowsAll));
    }

    [Fact]
    public async Task Refresh_with_the_same_disk_keeps_what_was_typed()
    {
        var vm = await ArmedAsync();
        _catalog.Disks = [Disk(volumes: Volume(@"G:\"))];
        await vm.RefreshAsync();
        Assert.Equal("G", vm.Typed);
        Assert.Same(vm.Disks[0], vm.Selected);
        Assert.True(vm.FormatCommand.CanExecute(null));
    }

    public static TheoryData<string> Changes => ["serial", "layout", "size", "number", "letter", "used"];

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Refresh_with_something_else_there_clears_what_was_typed(string what)
    {
        var vm = await ArmedAsync();
        _catalog.Disks =
        [
            what switch
            {
                "serial" => Stick with { Serial = "X" },
                "layout" => Stick with { LayoutId = "MBR:99999999" },
                "size" => Stick with { SizeBytes = 14 * Gib },
                "number" => Stick with { Number = 5 },
                "letter" => Stick with { Volumes = [Volume(@"H:\")] },
                _ => Stick with { Volumes = [Volume(@"G:\", free: 2 * Gib)] },
            },
        ];
        await vm.RefreshAsync();
        Assert.Equal("", vm.Typed);
        Assert.False(vm.FormatCommand.CanExecute(null));
        if (what is not ("letter" or "used")) Assert.Null(vm.Selected);
    }

    [Fact]
    public async Task Impossible_size_is_explained_before_asking_windows()
    {
        _catalog.Disks = [Disk(size: 200 * 1024 * 1024, volumes: Volume(@"G:\", size: 190 << 20, free: 100 << 20))];
        var vm = await ChosenAsync();
        vm.Typed = "G";
        Assert.Contains("pequeno demais", vm.PlanProblem);
        Assert.False(vm.FormatCommand.CanExecute(null));
    }

    [Fact]
    public void Objectives_promise_nothing_about_consoles()
    {
        var vm = Screen();
        Assert.Equal(FormatProfile.All.Where(p => p.Id != ProfileId.Ps2HddExFat), vm.Objectives.Select(o => o.Profile));
        Assert.Null(vm.Objective);
        Assert.All(vm.Objectives, o =>
        {
            Assert.Contains("ainda não foi conferido num console", o.Phrase);
            Assert.DoesNotContain("pronto", o.Phrase, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("compatível", o.Profile.Name);
        });
        Assert.Equal("PS2 com FAT32 (para OPL antigo)", vm.Objectives.Single(o => o.Profile.Id == ProfileId.Ps2Fat32).Profile.Name);
    }

    // ---- Formatting

    [Fact]
    public async Task Request_carries_the_identity_that_was_shown()
    {
        var vm = await ArmedAsync();
        _catalog.Disks = [Disk(4, "Outro no mesmo número", serial: "OUTRO", volumes: Volume(@"G:\"))]; // swapped after the list
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Equal((Stick.Identity, ProfileId.Ps2ExFat), Assert.Single(_client.Requests));
    }

    [Fact]
    public async Task Success_text_comes_from_the_result()
    {
        _client.Outcome = FakeFormatClient.Ready(@"K:\", "FAT32", 8192);
        var vm = await FormattedAsync();
        Assert.Contains("✅ Conferido: MBR, FAT32, cluster 8 KB", vm.SuccessText);
        Assert.Contains("K:", vm.SuccessText);
        Assert.Contains("ainda não foi conferido num console", vm.SuccessText);
        Assert.DoesNotContain("pronto", vm.SuccessText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("", vm.Typed);
        Assert.Null(vm.Selected);
        Assert.Equal("MBR:AAAABBBB", vm.Disks[0].Disk.LayoutId); // the list was read again
        Assert.Empty(_dialogs.Failures);
    }

    [Fact]
    public async Task Declined_goes_back_without_an_error_box_and_clears_the_confirmation()
    {
        _client.Outcome = new FormatOutcome.Declined();
        var vm = await ArmedAsync();
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.Failures);
        Assert.False(vm.IsFormatting);
        Assert.Contains("não começou", vm.Note);
        Assert.Null(vm.SuccessText);
        Assert.NotNull(vm.Selected);
        Assert.Equal("", vm.Typed);
    }

    [Fact]
    public async Task Failure_is_shown_word_for_word()
    {
        _client.Outcome = new FormatOutcome.Failed(Failure);
        var vm = await ArmedAsync();
        var busyWhenShown = true;
        _dialogs.OnFailure = () => busyWhenShown = vm.IsFormatting;
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Same(Failure, Assert.Single(_dialogs.Failures));
        Assert.False(busyWhenShown);
        Assert.Null(vm.SuccessText);
        Assert.Null(vm.TestOffer);
        Assert.Empty(vm.Disks); // what was listed may not exist any more
        Assert.Contains("Atualizar", vm.ListMessage);
    }

    [Fact]
    public async Task Unexpected_error_never_claims_that_nothing_was_erased()
    {
        _client.Error = new InvalidOperationException("english");
        var vm = await ArmedAsync();
        await vm.FormatCommand.ExecuteAsync(null);
        var failure = Assert.Single(_dialogs.Failures);
        Assert.DoesNotContain("Nada foi apagado", failure.What + failure.Safe + failure.Do);
        Assert.DoesNotContain("english", failure.What + failure.Safe + failure.Do);
        Assert.Contains("english", failure.Details);
        Assert.False(vm.IsFormatting);
        // Two sentences joined: the second one does not start with a capital letter in the middle of the line.
        Assert.Contains("Depois disso: atualize a lista", failure.Do);
    }

    [Fact]
    public async Task Cancel_is_offered_only_until_the_table_is_written()
    {
        _client.Gate = new TaskCompletionSource();
        var vm = await ArmedAsync();
        var run = vm.FormatCommand.ExecuteAsync(null);
        Assert.True(vm.IsFormatting);
        Assert.True(vm.CancelFormatCommand.CanExecute(null));
        Assert.False(vm.FormatCommand.CanExecute(null));
        Assert.False(vm.RefreshCommand.CanExecute(null));

        _client.Progress!.Report(new(FormatStage.Locking, 3, "Reservando o pendrive"));
        await Until(() => vm.StageText == "Reservando o pendrive");
        Assert.True(vm.CancelFormatCommand.CanExecute(null));

        _client.Progress.Report(new(FormatStage.Partitioning, 6, "Gravando a nova tabela de partições"));
        await Until(() => vm.Percent == 6);
        Assert.False(vm.CancelFormatCommand.CanExecute(null));

        // A late report of an earlier stage must not bring it back. The report after it is the sentinel: once the
        // screen shows that one, the late one (queued before it) had its turn. No waiting "to see if nothing happens".
        _client.Progress.Report(new(FormatStage.Locking, 3, "Reservando o pendrive"));
        _client.Progress.Report(new(FormatStage.Partitioning, 7, "Gravando a nova tabela de partições"));
        await Until(() => vm.Percent == 7);
        Assert.False(vm.CancelFormatCommand.CanExecute(null));
        Assert.Equal("Gravando a nova tabela de partições", vm.StageText);
        vm.CancelFormatCommand.Execute(null);
        Assert.False(_client.Token.IsCancellationRequested);

        _client.Gate.SetResult();
        await run;
        Assert.False(vm.IsFormatting);
    }

    [Fact]
    public async Task Cancel_waits_for_the_answer_and_shows_the_true_result()
    {
        _client.Gate = new TaskCompletionSource();
        var vm = await ArmedAsync();
        var run = vm.FormatCommand.ExecuteAsync(null);
        vm.CancelFormatCommand.Execute(null);
        Assert.True(_client.Token.IsCancellationRequested);
        Assert.True(vm.IsFormatting);
        Assert.False(vm.CancelFormatCommand.CanExecute(null));
        _client.Gate.SetResult(); // too late: it was formatted
        await run;
        Assert.NotNull(vm.SuccessText);
    }

    [Fact]
    public async Task Cancelled_in_time_goes_back_without_an_error_box()
    {
        _client.Error = new OperationCanceledException();
        var vm = await ArmedAsync();
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.Failures);
        Assert.Contains("cancelada", vm.Note);
        Assert.Equal("", vm.Typed);
    }

    [Fact]
    public async Task List_that_hangs_after_a_formatting_does_not_keep_the_button_disabled()
    {
        using var gate = new ManualResetEventSlim();
        var vm = await ArmedAsync();
        _client.OnDone = () => _catalog.OnList = () => { gate.Wait(); return []; };
        try
        {
            await vm.FormatCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5)); // ends although the reading hangs
            Assert.True(vm.IsLoading);
            Assert.Null(vm.ListMessage); // "Procurando discos…" is already said by the loading line
            _catalog.OnList = null;
            _catalog.Disks = [Formatted()];
            await ArmedAsync(vm); // a new reading works, and so does the button
        }
        finally { gate.Set(); }
    }

    public static TheoryData<string> Outcomes => ["ready", "failed", "untouched"];

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task Error_while_handling_the_result_never_leaves_the_screen_formatting(string what)
    {
        _client.Outcome = what == "ready" ? FakeFormatClient.Ready(@"G:\") : new FormatOutcome.Failed(Failure with { Untouched = what == "untouched" });
        var vm = await ArmedAsync();
        vm.DiskChanged = (_, _) => throw new InvalidOperationException("outra tela");
        _dialogs.OnFailure = () => { Assert.False(vm.IsBusy); if (what == "untouched") throw new InvalidOperationException("caixa"); };
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.FormatCommand.ExecuteAsync(null));
        Assert.False(vm.IsBusy);
        Assert.Equal("", vm.Typed);
        Assert.Null(vm.StageText);
        Assert.Equal(what == "ready" ? 0 : 1, _dialogs.Failures.Count); // the reason is shown all the same
        Assert.Equal(what == "ready", vm.SuccessText is not null);
        await ListedAsync(vm);
        _catalog.Disks = [Stick];
        await ArmedAsync(vm);
    }

    // ---- The other screens

    private async Task<MainViewModel> MainWithDriveAsync(FormatViewModel format, string root = @"G:\")
    {
        _drives.Drives.Add(new DriveChoice(root, "PS2", "FAT32", 10 * Gib, 16 * Gib, false));
        _drives.Targets[root] = new DriveTarget(root, TargetFileSystem.Fat32, 10 * Gib);
        _games.ToPrepare.Add(Sample.Pending());
        var main = Main(format);
        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        await main.Games.AddPathsAsync([@"C:\isos"]);
        return main;
    }

    [Fact]
    public async Task Formatting_blocks_the_drive_and_games_screens()
    {
        var vm = Screen();
        var main = await MainWithDriveAsync(vm);
        Assert.True(main.Games.AddToDriveCommand.CanExecute(null));
        await ArmedAsync(vm);
        _client.Gate = new TaskCompletionSource();
        var run = vm.FormatCommand.ExecuteAsync(null);

        Assert.True(main.Drive.IsLocked);
        Assert.False(main.Drive.Refresh.CanExecute(null));
        Assert.False(main.Games.AddToDriveCommand.CanExecute(null));
        Assert.False(main.Games.RefreshCommand.CanExecute(null));
        Assert.False(main.Games.ImportArtFolderCommand.CanExecute(null));
        await main.Games.AddToDriveCommand.ExecuteAsync(null);
        Assert.Empty(_games.Added);
        await main.Games.AddPathsAsync([@"C:\isos"]); // dropped on the window
        Assert.Single(_games.PrepareOldOpl);
        Assert.Contains("formatação", main.Games.StatusMessage);
        Assert.NotNull(main.BusyNotice);

        _client.Gate.SetResult();
        await run;
        Assert.False(main.Drive.IsLocked);
        Assert.False(main.Games.IsLocked);
        Assert.Null(main.BusyNotice);
    }

    [Fact]
    public async Task Copying_or_reading_games_blocks_formatting()
    {
        var vm = Screen();
        var main = await MainWithDriveAsync(vm);
        await ArmedAsync(vm);
        _games.AddGate = new TaskCompletionSource();
        var copy = main.Games.AddToDriveCommand.ExecuteAsync(null);
        Assert.False(vm.FormatCommand.CanExecute(null));
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Empty(_client.Requests);
        _games.AddGate.SetResult();
        await copy;
        Assert.True(vm.FormatCommand.CanExecute(null));

        _games.PrepareGate = new TaskCompletionSource();
        var reading = main.Games.AddPathsAsync([@"C:\isos"]);
        Assert.False(vm.FormatCommand.CanExecute(null));
        _games.PrepareGate.SetResult();
        await reading;
        Assert.True(vm.FormatCommand.CanExecute(null));
    }

    [Fact]
    public async Task Reading_the_games_of_a_drive_blocks_formatting()
    {
        var vm = Screen();
        var main = await MainWithDriveAsync(vm);
        await ArmedAsync(vm);
        using var gate = new ManualResetEventSlim();
        _games.OnScan = gate.Wait; // it also deletes .part files
        var reading = main.Games.RefreshCommand.ExecuteAsync(null);
        Assert.False(vm.FormatCommand.CanExecute(null));
        gate.Set();
        await reading;
        Assert.True(vm.FormatCommand.CanExecute(null));
    }

    [Fact]
    public async Task Formatted_drive_stops_being_the_chosen_one()
    {
        var vm = Screen();
        var main = await MainWithDriveAsync(vm);
        await FormattedAsync(vm);
        Assert.Null(main.Drive.Selected);
        Assert.Null(main.Games.Target);
    }

    [Fact]
    public async Task Other_drive_keeps_its_games_when_a_stick_is_formatted()
    {
        var vm = Screen();
        var main = await MainWithDriveAsync(vm, @"H:\");
        await FormattedAsync(vm);
        await Until(() => !main.Drive.IsLoading);
        Assert.Equal(@"H:\", main.Games.Target?.Root);
        Assert.Single(main.Games.Pending);
    }

    [Fact]
    public async Task Declined_keeps_the_chosen_drive()
    {
        _client.Outcome = new FormatOutcome.Declined();
        var vm = Screen();
        var main = await MainWithDriveAsync(vm);
        await ArmedAsync(vm);
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Equal(@"G:\", main.Games.Target?.Root);
        Assert.Single(main.Games.Pending);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // uncertain: what was read before may not exist any more
    public async Task Failure_keeps_the_chosen_drive_and_the_games_only_if_nothing_was_touched(bool untouched)
    {
        _client.Outcome = new FormatOutcome.Failed(Failure with { Untouched = untouched });
        var vm = Screen();
        var main = await MainWithDriveAsync(vm);
        await ArmedAsync(vm);
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Equal(untouched ? @"G:\" : null, main.Games.Target?.Root);
        Assert.Equal(untouched ? 1 : 0, main.Games.Pending.Count);
        Assert.Equal(untouched ? @"G:\" : null, main.Drive.Selected?.Root);
        Assert.Empty(vm.Disks);
    }

    [Fact]
    public async Task Unexpected_error_forgets_the_chosen_drive()
    {
        _client.Error = new InvalidOperationException("english");
        var vm = Screen();
        var main = await MainWithDriveAsync(vm);
        await ArmedAsync(vm);
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Null(main.Games.Target);
    }

    [Fact]
    public async Task Drive_list_that_arrives_during_a_formatting_is_not_used()
    {
        var vm = Screen();
        var main = await MainWithDriveAsync(vm);
        await ArmedAsync(vm);
        using var gate = new ManualResetEventSlim();
        _drives.OnGetDrives = () => { gate.Wait(); return []; };
        var reading = main.Drive.RefreshAsync();
        Assert.True(main.Drive.IsLoading);
        _client.Gate = new TaskCompletionSource();
        var run = vm.FormatCommand.ExecuteAsync(null);
        gate.Set();
        await reading;
        Assert.Equal(@"G:\", main.Drive.Selected?.Root);
        _client.Gate.SetResult();
        await run;
        await Until(() => !main.Drive.IsLoading);
        Assert.Null(main.Drive.Selected);
    }

    [Fact]
    public async Task Closing_the_window_is_refused_while_formatting_or_testing()
    {
        var vm = Screen();
        var main = Main(vm);
        Assert.Null(main.CloseRefusal);
        await ArmedAsync(vm);
        _client.Gate = new TaskCompletionSource();
        _client.OnDone = () => _catalog.Disks = [Formatted()];
        var run = vm.FormatCommand.ExecuteAsync(null);
        Assert.Contains("formatado", main.CloseRefusal);
        _client.Gate.SetResult();
        await run;
        Assert.Null(main.CloseRefusal);
        await ListedAsync(vm);

        _capacity.Gate = new TaskCompletionSource();
        var test = vm.TestCommand.ExecuteAsync(null);
        Assert.Contains("teste", main.CloseRefusal);
        _capacity.Gate.SetResult();
        await test;
        Assert.Null(main.CloseRefusal);
    }

    // ---- After a formatting that vanished

    public static TheoryData<string> LaterEndings => ["untouched", "declined", "cancelled"];

    private async Task<MainViewModel> AfterVanishedAsync(FormatViewModel vm, string ending, bool unexpected = false)
    {
        var main = await MainWithDriveAsync(vm);
        await ArmedAsync(vm);
        if (unexpected) _client.Error = new InvalidOperationException("english");
        else _client.Outcome = new FormatOutcome.Failed(Failure); // not "untouched": it may have vanished
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Null(main.Games.Target);

        // The user reads the drives again and chooses the same one, while the old process may still be writing on it.
        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Drives.Single(d => d.Root == @"G:\"));
        Assert.Equal(@"G:\", main.Games.Target?.Root);
        _client.Error = ending == "cancelled" ? new OperationCanceledException() : null;
        _client.Outcome = ending == "declined" ? new FormatOutcome.Declined() : new FormatOutcome.Failed(Failure with { Untouched = true });
        return main;
    }

    [Theory]
    [MemberData(nameof(LaterEndings))]
    public async Task Drive_that_a_vanished_formatting_may_have_touched_is_not_kept(string ending)
    {
        var vm = Screen();
        var main = await AfterVanishedAsync(vm, ending);
        _catalog.Disks = [Stick with { LayoutId = "MBR:99999999" }]; // the old process had already changed the table
        await ArmedAsync(vm);
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Null(main.Games.Target);
        Assert.Null(main.Drive.Selected);
    }

    [Fact]
    public async Task Unexpected_error_counts_as_vanished()
    {
        var vm = Screen();
        var main = await AfterVanishedAsync(vm, "untouched", unexpected: true);
        await ArmedAsync(vm);
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Null(main.Games.Target);
    }

    [Fact]
    public async Task Another_stick_is_kept_after_a_vanished_formatting()
    {
        var vm = Screen();
        var main = await AfterVanishedAsync(vm, "untouched");
        _catalog.Disks = [Stick with { Serial = "OUTRO" }];
        await ArmedAsync(vm);
        await vm.FormatCommand.ExecuteAsync(null);
        Assert.Equal(@"G:\", main.Games.Target?.Root);
    }

    // ---- A worker that says nothing

    private readonly SemaphoreSlim _minutes = new(0);

    /// <summary>How many times the screen asked for "one more minute". It asks again only after it dealt with the last one.</summary>
    private int _minutesAsked;

    private FormatViewModel Timed() => FakeFormat.Screen(_dialogs, _catalog, _client, _capacity, r => _type(r), () => _paths, stop =>
    {
        Interlocked.Increment(ref _minutesAsked);
        return _minutes.WaitAsync(stop);
    });

    /// <summary>
    /// Lets the minutes pass and the screen deal with them all. The signal is the screen asking for the next minute,
    /// which it does only after counting the last one: no sleeping. Only for a formatting that is still running.
    /// </summary>
    private async Task PassAsync(int minutes)
    {
        var asked = Volatile.Read(ref _minutesAsked) + minutes;
        _minutes.Release(minutes);
        await Until(() => Volatile.Read(ref _minutesAsked) >= asked);
    }

    [Fact]
    public async Task Long_silence_is_told_and_a_new_message_clears_it()
    {
        _client.Gate = new TaskCompletionSource();
        var vm = await ArmedAsync(Timed());
        var run = vm.FormatCommand.ExecuteAsync(null);
        _client.Progress!.Report(new(FormatStage.Formatting, 10, "Formatando"));
        await Until(() => vm.Percent == 10);
        await PassAsync(14);
        Assert.Null(vm.SilenceText);
        await PassAsync(1);
        await Until(() => vm.SilenceText is not null);
        Assert.Contains("Sem notícia há 15 min", vm.SilenceText);
        Assert.Contains("sem tirar o pendrive", vm.SilenceText);
        Assert.Contains("reinicie o computador", vm.SilenceText);
        Assert.True(vm.IsFormatting);
        await PassAsync(5);
        await Until(() => vm.SilenceText!.Contains("há 20 min"));

        _client.Progress.Report(new(FormatStage.Formatting, 10, "Formatando")); // the same stage and percent: still news
        await Until(() => vm.SilenceText is null);
        await PassAsync(14);
        Assert.Null(vm.SilenceText);
        await PassAsync(1);
        await Until(() => vm.SilenceText is not null);

        Assert.False(_client.Token.IsCancellationRequested); // silence is never a cancel
        _client.Gate.SetResult();
        await run;
        Assert.Null(vm.SilenceText);
        Assert.NotNull(vm.SuccessText); // the result is still heard
    }

    [Fact]
    public async Task Silence_during_the_windows_prompt_also_frees_the_window()
    {
        _client.Gate = new TaskCompletionSource();
        var vm = await ArmedAsync(Timed());
        var run = vm.FormatCommand.ExecuteAsync(null);
        await PassAsync(15);
        await Until(() => vm.SilenceText is not null);
        Assert.Contains("pedindo permissão", vm.SilenceText);
        _client.Gate.SetResult();
        await run;
    }

    [Fact]
    public async Task Window_closes_during_a_long_silence_only_after_a_yes()
    {
        _client.Gate = new TaskCompletionSource();
        var vm = Timed();
        var main = Main(vm);
        await ArmedAsync(vm);
        var run = vm.FormatCommand.ExecuteAsync(null);
        List<string> asked = [], told = [];
        bool Close(bool answer, Action? meanwhile = null) =>
            main.AllowsClosing(q => { asked.Add(q); meanwhile?.Invoke(); return answer; }, told.Add);

        Assert.False(Close(true));
        Assert.Empty(asked);
        Assert.Equal([Strings.Main_CloseWhileFormatting], told);

        told.Clear();
        await PassAsync(15);
        await Until(() => vm.SilenceText is not null);
        Assert.False(Close(false));
        Assert.Contains("sem formatação válida", asked[0]);
        Assert.Contains("não cancela", asked[0]);
        Assert.Empty(told);
        Assert.True(Close(true));
        Assert.False(_client.Token.IsCancellationRequested);
        Assert.True(vm.IsFormatting);

        // News while the question was open: the answer was for another situation.
        Assert.False(Close(true, () =>
        {
            _client.Progress!.Report(new(FormatStage.Folders, 88, "Criando as pastas"));
            SpinWait.SpinUntil(() => vm.SilenceText is null, 5000);
        }));
        Assert.Equal([Strings.Main_CloseWhileFormatting], told);

        // The end while the question was open: the window stays, or the result would not be seen.
        told.Clear();
        await PassAsync(15);
        await Until(() => vm.SilenceText is not null);
        Assert.False(Close(true, () => { _client.Gate.SetResult(); SpinWait.SpinUntil(() => !vm.IsFormatting, 5000); }));
        Assert.Empty(told);
        await run;
        Assert.True(Close(false)); // nothing running: not asked
        Assert.Equal(4, asked.Count);
    }

    [Fact]
    public async Task Opening_the_screen_reads_the_disks()
    {
        var vm = Screen();
        var main = Main(vm);
        main.IsFormatPage = true;
        Assert.Same(vm, main.CurrentPage);
        await Until(() => vm.Disks.Count == 1);
    }

    // ---- Counterfeit test

    [Fact]
    public async Task Test_is_offered_only_for_the_volume_just_formatted()
    {
        var vm = await ArmedAsync();
        Assert.Null(vm.TestOffer);
        Assert.False(vm.TestCommand.CanExecute(null));
        await vm.TestCommand.ExecuteAsync(null);
        Assert.Empty(_capacity.Roots);

        _client.OnDone = () => _catalog.Disks = [Formatted()];
        await vm.FormatCommand.ExecuteAsync(null);
        await ListedAsync(vm);
        Assert.Contains("G:", vm.TestOffer);
        Assert.Contains("horas", vm.TestOffer);
        await vm.TestCommand.ExecuteAsync(null);
        Assert.Equal([@"G:\"], _capacity.Roots);
    }

    [Fact]
    public async Task Equal_stick_swapped_before_the_first_reading_is_not_taken_for_the_formatted_one()
    {
        var vm = await ArmedAsync();
        _client.OnDone = () => _catalog.Disks = [Formatted("MBR:12341234")]; // same serial, size and number
        await vm.FormatCommand.ExecuteAsync(null);
        await ListedAsync(vm);
        Assert.NotNull(vm.SuccessText);
        Assert.Null(vm.TestOffer);
        Assert.False(vm.TestCommand.CanExecute(null));

        _catalog.Disks = [Formatted()]; // the right one is back
        await vm.RefreshAsync();
        Assert.NotNull(vm.TestOffer);
    }

    [Fact]
    public async Task Old_table_still_shown_by_windows_is_explained_until_the_offer_appears()
    {
        var vm = await ArmedAsync();
        await vm.FormatCommand.ExecuteAsync(null); // the catalog still has the table of before
        await ListedAsync(vm);
        Assert.NotNull(vm.SuccessText);
        Assert.Null(vm.TestOffer);
        Assert.Contains("Atualizar lista", vm.TestMissing);

        _catalog.Disks = [Formatted()];
        await vm.RefreshAsync();
        Assert.NotNull(vm.TestOffer);
        Assert.Null(vm.TestMissing);

        _catalog.Disks = []; // unplugged: nothing to explain
        await vm.RefreshAsync();
        Assert.Null(vm.TestOffer);
        Assert.Null(vm.TestMissing);
    }

    [Fact]
    public async Task Success_and_running_banner_say_to_cancel_the_windows_question()
    {
        const string cancel = "Se o Windows perguntar se deseja formatar o disco, clique em Cancelar.";
        Assert.Contains(cancel, Strings.Format_DontUnplug);
        var vm = await FormattedAsync();
        Assert.Contains("clique em Cancelar", vm.SuccessText);
    }

    [Fact]
    public async Task Clicking_again_while_windows_hangs_does_not_pile_up_readings()
    {
        using var gate = new ManualResetEventSlim();
        var readings = 0;
        _catalog.OnList = () => { Interlocked.Increment(ref readings); gate.Wait(); return [Stick]; };
        var vm = new FormatViewModel(new OneReadingCatalog(_catalog, TimeSpan.FromMilliseconds(100)), () => _paths, r => _type(r),
            _client, _capacity.RunAsync, _dialogs);
        try
        {
            await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => vm.RefreshAsync())).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, readings);
            Assert.False(vm.IsLoading);
            Assert.Equal(Strings.Format_ListFailed, vm.ListMessage);
        }
        finally { gate.Set(); }
        for (var i = 0; i < 50 && vm.Disks.Count == 0; i++) await vm.RefreshAsync();
        Assert.Single(vm.Disks);
    }

    [Fact]
    public async Task Without_the_table_id_the_formatting_stands_and_the_test_is_not_offered()
    {
        _client.Outcome = FakeFormatClient.Ready(@"G:\", id: null);
        var vm = await FormattedAsync();
        Assert.Contains("✅ Conferido", vm.SuccessText);
        Assert.Null(vm.TestOffer);
        Assert.False(vm.TestCommand.CanExecute(null));
        Assert.Contains("falsificado", vm.Note); // says why the test is missing
        Assert.Empty(_dialogs.Failures);
    }

    public static TheoryData<string> NoLonger => ["gone", "serial", "other layout", "refused", "other letter", "two volumes", "protected", "wmi"];

    [Theory]
    [MemberData(nameof(NoLonger))]
    public async Task Test_does_not_start_if_the_disk_changed_after_the_offer(string what)
    {
        var vm = await FormattedAsync();
        Assert.NotNull(vm.TestOffer);
        var now = Formatted();
        _catalog.Disks = what switch
        {
            "gone" => [],
            "serial" => [now with { Serial = "X" }],
            "other layout" => [Formatted("MBR:12341234")], // an equal stick without serial in the same port
            "refused" => [now with { IsReadOnly = true }],
            "other letter" => [Formatted(root: @"H:\")],
            "two volumes" => [now with { Volumes = [.. now.Volumes, Volume(@"H:\")] }],
            _ => [now],
        };
        if (what == "protected") _paths = new ProtectedPaths([@"G:\"]);
        if (what == "wmi") _catalog.OnList = () => throw new IOException("english");
        await vm.TestCommand.ExecuteAsync(null);
        Assert.Empty(_capacity.Roots);
        Assert.False(vm.IsTesting);
        Assert.Contains("não começou", vm.TestResult);
        Assert.DoesNotContain("english", vm.TestResult);
    }

    [Fact]
    public async Task Offer_disappears_when_the_list_no_longer_has_the_disk()
    {
        var vm = await FormattedAsync();
        _catalog.Disks = [Internal()];
        await vm.RefreshAsync();
        Assert.Null(vm.TestOffer);
        Assert.False(vm.TestCommand.CanExecute(null));
    }

    private async Task<FormatViewModel> TestedAsync(CapacityResult? result = null, Exception? error = null)
    {
        _capacity.Result = result ?? _capacity.Result;
        _capacity.Error = error;
        var vm = await FormattedAsync();
        await vm.TestCommand.ExecuteAsync(null);
        Assert.False(vm.IsTesting);
        return vm;
    }

    [Fact]
    public async Task Cancelled_test_says_nothing_about_the_drive()
    {
        var vm = await TestedAsync(new(false, 5, 5, true) { WriteStop = WriteStop.Cancelled, CleanupError = "Sobrou a pasta." });
        Assert.Contains("cancelado", vm.TestResult);
        Assert.DoesNotContain("falsificado", vm.TestResult);
        Assert.Contains("Sobrou a pasta.", vm.TestResult);
        Assert.False(vm.TestIsBad);
    }

    [Fact]
    public async Task Good_test_speaks_of_the_volume()
    {
        var vm = await TestedAsync(new(true, 14 * Gib, 14 * Gib, false));
        Assert.Contains("14,0 GB", vm.TestResult);
        Assert.Contains("volume", vm.TestResult);
        Assert.False(vm.TestIsBad);
    }

    [Fact]
    public async Task Bad_test_says_counterfeit_or_defective_and_not_the_tested_size()
    {
        var vm = await TestedAsync(new(false, 7 * Gib, 13 * Gib, false));
        Assert.Contains("falsificado ou com defeito", vm.TestResult);
        Assert.Contains("7,0 GB", vm.TestResult);
        Assert.Contains("15,0 GB", vm.TestResult); // what the disk announces
        Assert.DoesNotContain("13,0 GB", vm.TestResult);
        Assert.True(vm.TestIsBad);
    }

    [Fact]
    public async Task Write_error_is_not_presented_as_the_real_capacity()
    {
        var vm = await TestedAsync(new(false, 7 * Gib, 7 * Gib, false) { WriteStop = WriteStop.WriteError });
        Assert.Contains("falha ao gravar", vm.TestResult, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("outra porta", vm.TestResult);
        Assert.DoesNotContain("capacidade", vm.TestResult, StringComparison.OrdinalIgnoreCase);
        Assert.True(vm.TestIsBad);
    }

    [Fact]
    public async Task No_verdict_repeated_with_only_this_drive_is_called_suspicious()
    {
        var vm = await TestedAsync(error: new IOException("O teste terminou sem veredito: motivo."));
        Assert.Contains("O teste terminou sem veredito: motivo.", vm.TestResult);
        Assert.Contains("só este pendrive", vm.TestResult);
        Assert.Contains("desconfie", vm.TestResult);
    }

    [Fact]
    public async Task Refused_test_shows_the_reason()
    {
        var vm = await TestedAsync(error: new InvalidOperationException("Este pendrive tem arquivos."));
        Assert.Contains("Este pendrive tem arquivos.", vm.TestResult);
        Assert.DoesNotContain("desconfie", vm.TestResult);
    }

    [Fact]
    public async Task Test_has_progress_cancel_and_blocks_everything_else()
    {
        var vm = Screen();
        var main = await MainWithDriveAsync(vm, @"H:\");
        await FormattedAsync(vm);
        await Until(() => !main.Drive.IsLoading);
        vm.Selected = vm.Disks[0];
        vm.Typed = "G";
        Assert.True(vm.FormatCommand.CanExecute(null));

        _capacity.Gate = new TaskCompletionSource();
        var test = vm.TestCommand.ExecuteAsync(null);
        await Until(() => _capacity.Progress is not null);
        Assert.True(vm.IsTesting);
        Assert.False(vm.FormatCommand.CanExecute(null));
        Assert.False(vm.RefreshCommand.CanExecute(null));
        Assert.True(main.Drive.IsLocked);
        Assert.True(main.Games.IsLocked);

        _capacity.Progress!.Report(new(CapacityStage.Writing, 7 * Gib, 14 * Gib, 10 * 1024 * 1024));
        // The text is written a moment after the percentage, on another thread here: wait for the text.
        await Until(() => vm.StageText?.Contains("10,0 MB/s") == true);
        Assert.Equal(25, vm.Percent);
        _capacity.Progress.Report(new(CapacityStage.Reading, 7 * Gib, 14 * Gib, 0));
        await Until(() => vm.Percent == 75);

        vm.CancelTestCommand.Execute(null);
        Assert.True(_capacity.Token.IsCancellationRequested);
        Assert.False(vm.CancelTestCommand.CanExecute(null));
        _capacity.Gate.SetResult();
        await test;
        Assert.False(main.Drive.IsLocked);
        Assert.False(main.Games.IsLocked);
    }

    [Fact]
    public async Task Copying_games_blocks_the_test()
    {
        var vm = Screen();
        var main = await MainWithDriveAsync(vm, @"H:\");
        await FormattedAsync(vm);
        await Until(() => !main.Drive.IsLoading);
        Assert.True(vm.TestCommand.CanExecute(null));
        _games.AddGate = new TaskCompletionSource();
        var copy = main.Games.AddToDriveCommand.ExecuteAsync(null);
        Assert.False(vm.TestCommand.CanExecute(null));
        _games.AddGate.SetResult();
        await copy;
        Assert.True(vm.TestCommand.CanExecute(null));
    }
}
