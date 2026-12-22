using System.Text;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.Tests;

/// <summary>
/// "Correções prontas…" (stage 16) in the Games tab: hidden behind its switch, only for one PS1 game, closed in the network library,
/// and the window over the real Core on a fake stick and a fake pack, both in a temp folder made by the test.
/// </summary>
public sealed class Ps1FixesTests : IDisposable
{
    private const long Free = 50L * 1024 * 1024 * 1024;
    private const string Code = "SCUS_944.26";

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "ps2kit-ps1fix-app-" + Guid.NewGuid().ToString("N"));
    private readonly FakeGamesBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private string Root => Path.Combine(_temp, "stick");
    private string Pack => Path.Combine(_temp, "pack");

    public Ps1FixesTests()
    {
        Directory.CreateDirectory(Path.Combine(Root, "POPS", "Crash"));
        File.WriteAllBytes(Path.Combine(Root, "POPS", "Crash.VCD"), new byte[64]);
        File.WriteAllText(Path.Combine(Root, "POPS", "Crash", "CHEATS.TXT"), "$SMOOTH\r\n");
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_temp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_temp, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private InstalledGame Crash() =>
        new(new GameCode(Code), "Crash", GameStorage.Ps1, Path.Combine(Root, "POPS", "Crash.VCD"), 64, []);

    private InstalledGame Ps2() =>
        new(new GameCode("SLUS_215.03"), "God Hand", GameStorage.IsoDvd, Path.Combine(Root, "DVD", "God Hand.iso"), 1_000, []);

    /// <summary>A fix file of the fake pack: starts with its own name, as the real ones do.</summary>
    private void PackFile(string folder, string name, int size = 64)
    {
        var dir = Path.Combine(Pack, folder);
        Directory.CreateDirectory(dir);
        var bytes = new byte[size];
        var head = Encoding.ASCII.GetBytes(Path.GetFileNameWithoutExtension(name));
        head.CopyTo(bytes, 0);
        for (var i = head.Length; i < size; i++) bytes[i] = (byte)(i * 7);
        File.WriteAllBytes(Path.Combine(dir, name), bytes);
    }

    private async Task<GamesViewModel> WithDrive(bool on = true, bool network = false)
    {
        _backend.OnDrive.Add(Crash());
        _backend.OnDrive.Add(Ps2());
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs, ps1Fixes: on) { IsNetworkLibraryRoot = _ => network };
        await vm.SetDriveAsync(target);
        return vm;
    }

    private static void Pick(GamesViewModel vm, bool ps1) => vm.Selected = vm.Shown.Single(g => g.IsPs1 == ps1);

    private Dictionary<string, string> Tree() =>
        Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(Root, f), f => Convert.ToHexString(File.ReadAllBytes(f)));

    // ---- the switch

    [Fact]
    public void The_switch_is_on_in_debug_off_in_release_and_has_its_own_option()
    {
#if DEBUG
        Assert.True(PendingFeatures.Current.Ps1Fixes);
#else
        Assert.False(PendingFeatures.Current.Ps1Fixes);
#endif
        var hidden = new PendingFeatures(false);
        Assert.Equal("--correcoes-ps1", PendingFeatures.Ps1FixesSwitch);
        Assert.False(PendingFeatures.For([], hidden).Ps1Fixes);
        Assert.False(PendingFeatures.For(["--super-nintendo", "--biblioteca-de-rede"], hidden).Ps1Fixes);
        Assert.True(PendingFeatures.For(["--CORRECOES-PS1"], hidden).Ps1Fixes);
        Assert.False(PendingFeatures.For(["--correcoes-ps1"], hidden).SuperNintendo);
    }

    [Fact]
    public async Task Hidden_nothing_reaches_the_window()
    {
        var vm = await WithDrive(on: false);
        Pick(vm, ps1: true);

        Assert.False(vm.ShowPs1Fixes);
        Assert.False(vm.Ps1FixesCommand.CanExecute(null));
        await vm.Ps1FixesCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.Ps1FixesWindows);
    }

    [Fact]
    public async Task The_button_is_only_for_one_ps1_game_of_a_drive_in_use()
    {
        var vm = await WithDrive();

        Assert.False(vm.ShowPs1Fixes);                     // nothing chosen
        Assert.False(vm.Ps1FixesCommand.CanExecute(null));
        Pick(vm, ps1: false);
        Assert.False(vm.ShowPs1Fixes);
        Assert.False(vm.Ps1FixesCommand.CanExecute(null));
        Assert.NotEmpty(vm.Ps1FixesDisabledReason);
        Pick(vm, ps1: true);
        Assert.True(vm.ShowPs1Fixes);
        Assert.True(vm.Ps1FixesCommand.CanExecute(null));
        Assert.Equal("", vm.Ps1FixesDisabledReason);
        vm.IsPanelBusy = true;
        Assert.False(vm.Ps1FixesCommand.CanExecute(null));
    }

    [Fact]
    public async Task In_the_network_library_it_stays_closed()
    {
        var vm = await WithDrive(network: true);
        Pick(vm, ps1: true);

        Assert.False(vm.Ps1FixesCommand.CanExecute(null));
        Assert.Equal(Strings.Net_NoPs1, vm.Ps1FixesDisabledReason);
        // The real backend refuses too: NetworkLibraryBackendTests.Closed_functions_refuse_in_the_library_and_change_nothing.
    }

    // ---- the window

    [Fact]
    public async Task Opening_with_a_saved_folder_reads_the_pack_and_marks_the_only_fix_found_by_the_code()
    {
        PackFile("Crash Bandicoot (SCUS-94426)", "PATCH_1.BIN");
        PackFile("Spyro (SCUS-94228)", "PATCH_1.BIN");
        _backend.Ps1FixesFolder = Pack;
        var vm = await WithDrive();
        Pick(vm, ps1: true);
        Ps1FixesViewModel? w = null;
        _dialogs.OnPs1Fixes = x => { w = x; x.WaitIdleAsync().GetAwaiter().GetResult(); };

        await vm.Ps1FixesCommand.ExecuteAsync(null);

        Assert.NotNull(w);
        Assert.Equal(Pack, w.PackFolder);
        var row = Assert.Single(w.Rows);
        Assert.Equal("Crash Bandicoot (SCUS-94426)", row.Name);
        Assert.Same(row, w.Selected);
        Assert.NotNull(w.Plan);
        Assert.Contains(w.PlanLines, l => l.Contains("PATCH_1.BIN", StringComparison.Ordinal));
        Assert.True(w.ApplyCommand.CanExecute(null));
        Assert.False(vm.IsPanelBusy);
    }

    [Fact]
    public async Task Apply_then_undo_leaves_the_game_folder_byte_for_byte_and_the_tab_reads_the_stick_again()
    {
        PackFile("Crash (SCUS-94426)", "PATCH_1.BIN");
        File.WriteAllText(Path.Combine(Pack, "Crash (SCUS-94426)", "CHEATS.TXT"), "$SAFEMODE\r\n$SMOOTH\r\n");
        File.WriteAllBytes(Path.Combine(Root, "POPS", "Crash", "PATCH_2.BIN"), Encoding.ASCII.GetBytes("PATCH_2 by hand, before the window"));
        _backend.Ps1FixesFolder = Pack;
        var before = Tree();
        var vm = await WithDrive();
        Pick(vm, ps1: true);
        var scans = 0;
        _backend.OnScan = () => Interlocked.Increment(ref scans);
        Ps1FixesViewModel? w = null;
        Dictionary<string, string>? applied = null;
        _dialogs.OnPs1Fixes = x =>
        {
            w = x;
            x.WaitIdleAsync().GetAwaiter().GetResult();
            Assert.Contains(Strings.Fix_StatusByHand, x.StatusText, StringComparison.Ordinal);
            x.ApplyCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            applied = Tree();
            Assert.True(x.HasApplied);
            Assert.False(x.MessageIsError);
            x.UndoCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        };

        await vm.Ps1FixesCommand.ExecuteAsync(null);

        Assert.NotNull(applied);
        Assert.Contains(@"POPS\Crash\PATCH_1.BIN", applied.Keys);
        Assert.Contains(@"POPS\Crash\PATCH_2.BIN.antes-da-correcao", applied.Keys);
        Assert.Contains(@"POPS\Crash\correcao-ps2kit.json", applied.Keys);
        Assert.Equal(before, Tree());
        Assert.False(w!.HasApplied);
        Assert.Equal(Strings.Fix_Undone, w.Message);
        Assert.True(w.ChangedStick);
        Assert.True(scans > 0);
        Assert.Single(_backend.Ps1FixApplies);
        Assert.Equal(1, _backend.Ps1FixUndos);
    }

    [Fact]
    public async Task Choosing_a_folder_keeps_it_and_nothing_found_points_to_configure()
    {
        PackFile("Spyro (SCUS-94228)", "PATCH_1.BIN");
        _dialogs.Folders.Enqueue(Pack);
        var vm = await WithDrive();
        Pick(vm, ps1: true);
        Ps1FixesViewModel? w = null;
        _dialogs.OnPs1Fixes = x =>
        {
            w = x;
            x.WaitIdleAsync().GetAwaiter().GetResult();
            Assert.Null(x.PackFolder);
            x.ChooseFolderCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            x.WaitIdleAsync().GetAwaiter().GetResult();
        };

        await vm.Ps1FixesCommand.ExecuteAsync(null);

        Assert.Equal([Pack], _backend.SavedPs1FixesFolders);
        Assert.Empty(w!.Rows);
        Assert.Equal(Strings.Fix_NoneFound, w.NoneFoundText);
        Assert.False(w.ApplyCommand.CanExecute(null));
        Assert.Empty(_backend.Ps1FixApplies);
    }

    [Fact]
    public async Task Show_all_lists_every_folder_with_a_search_and_nothing_is_marked_by_itself()
    {
        PackFile("Spyro (SCUS-94228)", "PATCH_1.BIN");
        PackFile("Tekken 3 (SCUS-94300)", "TROJAN_1.BIN");
        _backend.Ps1FixesFolder = Pack;
        var vm = await WithDrive();
        Pick(vm, ps1: true);
        Ps1FixesViewModel? w = null;
        _dialogs.OnPs1Fixes = x => { w = x; x.WaitIdleAsync().GetAwaiter().GetResult(); };

        await vm.Ps1FixesCommand.ExecuteAsync(null);

        Assert.Empty(w!.Rows);
        w.ShowAll = true;
        Assert.Equal(2, w.Rows.Count);
        Assert.Null(w.Selected);
        w.Search = "tekk";
        Assert.Equal("Tekken 3 (SCUS-94300)", Assert.Single(w.Rows).Name);
    }

    [Fact]
    public async Task A_pack_that_cannot_be_read_says_what_to_do_and_writes_nothing()
    {
        _backend.Ps1FixesFolder = Path.Combine(_temp, "nao-existe");
        var before = Tree();
        var vm = await WithDrive();
        Pick(vm, ps1: true);
        Ps1FixesViewModel? w = null;
        _dialogs.OnPs1Fixes = x => { w = x; x.WaitIdleAsync().GetAwaiter().GetResult(); };

        await vm.Ps1FixesCommand.ExecuteAsync(null);

        Assert.False(string.IsNullOrWhiteSpace(w!.PackError));
        Assert.Empty(w.Rows);
        Assert.False(w.ChangedStick);
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task A_refused_fix_shows_why_and_cannot_be_applied()
    {
        PackFile("Crash (SCUS-94426)", "PATCH_1.BIN", size: 8); // too small to be a real fix
        _backend.Ps1FixesFolder = Pack;
        var vm = await WithDrive();
        Pick(vm, ps1: true);
        Ps1FixesViewModel? w = null;
        _dialogs.OnPs1Fixes = x => { w = x; x.WaitIdleAsync().GetAwaiter().GetResult(); };

        await vm.Ps1FixesCommand.ExecuteAsync(null);

        w!.ShowAll = true;
        var row = Assert.Single(w.Rows);
        Assert.False(row.CanApply);
        Assert.False(string.IsNullOrWhiteSpace(row.Reason));
        w.Selected = row;
        await w.WaitIdleAsync();
        Assert.False(w.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_drive_that_changed_while_the_window_was_open_is_not_written()
    {
        PackFile("Crash (SCUS-94426)", "PATCH_1.BIN");
        _backend.Ps1FixesFolder = Pack;
        var before = Tree();
        var vm = await WithDrive();
        Pick(vm, ps1: true);
        Ps1FixesViewModel? w = null;
        _dialogs.OnPs1Fixes = x =>
        {
            w = x;
            x.WaitIdleAsync().GetAwaiter().GetResult();
            vm.SetDriveAsync(null).GetAwaiter().GetResult();
            x.ApplyCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        };

        await vm.Ps1FixesCommand.ExecuteAsync(null);

        Assert.True(w!.MessageIsError);
        Assert.Empty(_backend.Ps1FixApplies);
        Assert.Equal(before, Tree());
    }
}
